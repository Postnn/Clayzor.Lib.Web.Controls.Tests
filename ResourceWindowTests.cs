using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Resources;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.Equipment;
using Kesco.App.Web.Resources.Services;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки независимых входов Resource.aspx и границ вложенного выбора.</summary>
public class ResourceWindowTests
{
    /// <summary>Посторонние параметры не влияют на карточку, одиночные ограничения остаются строгими.</summary>
    [Fact]
    public void UnknownPageParameters()
    {
        var card = Open("ID=220&extra=1&EXTRA=2&ResourceRoot=2&tag=");
        Assert.Equal(220,card.Source);
        Assert.Equal(2,Assert.Single(card.Window.Scope.Roots).Id);
        Assert.Throws<FormatException>(() => Open("id=220&ID=221&tag=1"));
        Assert.Throws<FormatException>(() => Open("id=220&extra=1&resourceRoot=2&ResourceRoot=3"));
    }

    /// <summary>Множественный вызов не снимает ограничение корней.</summary>
    [Fact]
    public void MultipleScope()
    {
        var entry = ResourceEntry.Parse(new Uri("http://localhost:5023/Search.aspx?return=2&returnFormat=items&selectedids=10,100&ResourceRoot=2&requestId=12345678123456781234567812345678&returnOrigin=http://localhost:5020"), new ConfigurationBuilder().Build());
        Assert.True(entry.Multiple && entry.Items);
        Assert.Equal(2, Assert.Single(entry.Scope.Roots).Id);
        Assert.Equal([10,100], entry.Selected);
    }

    private static ResourceCardEntry Open(string query) => ResourceCardEntry.Parse(
        new Uri("http://localhost:5023/Resource.aspx?" + query),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Resources:ReturnOrigins:0"] = "http://localhost:5020"
        }).Build());

    /// <summary>Входы V3, явная дочерняя запись и копирование не подменяют друг друга.</summary>
    [Theory]
    [InlineData("new=1&&id=", ResourceAction.New, 0, "")]
    [InlineData("new=1&parentId=7&text=Труба", ResourceAction.Child, 7, "Труба")]
    [InlineData("text=%D0%81%2B%26&parent=7,2", ResourceAction.New, 0, "Ё+&")]
    [InlineData("text=%2520", ResourceAction.New, 0, "%20")]
    [InlineData("copyID=17,21&new=1", ResourceAction.Copy, 17, "")]
    [InlineData("id=220&text=Иное", ResourceAction.Open, 220, "")]
    public void CardRoutes(string query, ResourceAction action, int source, string text)
    {
        var entry = Open(query);
        Assert.Equal(action,entry.Action);
        Assert.Equal(source,entry.Source);
        Assert.Equal(text,entry.Text);
    }

    /// <summary>Ошибочный адрес не разрешает создание вместо редактирования.</summary>
    [Theory]
    [InlineData("id=bad")]
    [InlineData("id=")]
    [InlineData("id=0&parentID=-1")]
    [InlineData("id=2147483648")]
    [InlineData("id=220&id=1")]
    [InlineData("id=220&new=1")]
    [InlineData("id=220&copyID=3")]
    [InlineData("copyID=17,bad")]
    [InlineData("parentId=17&copyID=2")]
    [InlineData("id=220&return=3&buh1s=7")]
    [InlineData("id=220&callbackUrl=http://localhost&control=x&return=3")]
    [InlineData("id=220&requestId=bad")]
    [InlineData("text=А&search=Б")]
    [InlineData("id=12&resourceRoot=100,")]
    [InlineData("id=12&resourceRoot=100&_resourceRoot=110")]
    [InlineData("id=12&_resourceRoot=100,110")]
    [InlineData("id=12&root=100:16;3")]
    public void RejectsInvalidEntry(string query) => Assert.Throws<FormatException>(() => Open(query));

    /// <summary>Оба корня и введённое имя сохраняются при вызове из Inventory.</summary>
    [Fact]
    public void InventoryCreateCarriesBothRoots()
    {
        var entry = Open("search=Тест%2B1&resourceRoot=100,200&CLID=32&return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost:5020");
        Assert.Equal(ResourceAction.New,entry.Action);
        Assert.Equal(ResourceReturn.Clay,entry.Return);
        Assert.Equal(32,entry.Clid);
        Assert.Equal("Тест+1",entry.Text);
        Assert.Equal([100,200],entry.Window.Scope.Roots.Select(r => r.Id).ToArray());
        Assert.Equal(100,Assert.Single(Open("id=110&_resourceRoot=100").Window.Scope.Roots).Id);
        Assert.Equal(100,Assert.Single(Open("id=110&ResourceRoot=100").Window.Scope.Roots).Id);
    }

    /// <summary>Одинаковая область при поиске родителя и восстановлении его кода.</summary>
    [Fact]
    public async Task ParentScopeDoesNotWiden()
    {
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("Id", 100), ("Name", "Группа"))),
            Script.Rows(), Script.Rows(Script.Row(("Id",-1)))]),false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        using var lookup = new ResourceSelectDataSource(db);
        var scope = ResourceScope.Search("100,200",null);
        var parent = lookup.ForParents(scope,110);
        Assert.Equal(100,Assert.Single((await parent.SearchAsync(new ClaySelectSearchRequest { Limit=8 })).Items).Id);
        Assert.Null(await parent.GetByIdAsync(300));
        Assert.Null(await ResourceNode.ReadCardAsync(db,300,scope));
        Assert.All(remote.ParameterLog,args => Assert.Equal(2,args["RootCount"]));
        Assert.All(remote.CommandLog.Take(2),sql => Assert.Contains("r.L BETWEEN self.L AND self.R",sql));
    }

    /// <summary>Новая запись требует доступного родителя до вызова записи.</summary>
    [Fact]
    public async Task NewRequiresParent()
    {
        using var remote = new ScriptedConnection(new([Script.Rows()]),false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var row = new ResourceNode { Editable=true, Scale=0 };
        await Assert.ThrowsAsync<FormatException>(() => row.SaveCardAsync(db,db,4,ResourceAction.New,"Имя","","0"));
        Assert.Empty(remote.CommandLog);
        await Assert.ThrowsAsync<FormatException>(() => row.SaveCardAsync(db,db,4,ResourceAction.New,"Имя","","0",
            new(999,null,null,null), scope:ResourceScope.Search("100,200",null)));
        Assert.Single(remote.CommandLog);
        Assert.Equal(2,remote.ParameterLog.Single()["RootCount"]);
    }
}
