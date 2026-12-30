using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Tree;
using Kesco.App.Web.Residences.Services;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Microsoft.Extensions.Configuration;
using System.Xml.Linq;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Контракт V3 и независимая от текущей выдачи модель отметок.</summary>
public class ResidenceTests
{
    /// <summary>Вытеснение работает в обе стороны без загруженных детей.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Branches(bool independent)
    {
        BranchChoice a = new(1,"А",1,8), b = new(10,"Б",2,5), c = new(20,"Лист",6,7),
            d = new(100,"Лист",3,4), e = new(2,"Край",9,10);
        BranchChoice[] set = [d,c,e];
        set = b.Toggle(set, independent);
        Assert.Equal(independent ? new[]{100,20,2,10} : new[]{20,2,10}, set.Select(x=>x.Id));
        set = a.Toggle(set, independent);
        Assert.Equal(independent ? new[]{100,20,2,10,1} : new[]{2,1}, set.Select(x=>x.Id));
        Assert.Equal(independent, BranchChoice.Conflict(set));
        if (independent) { Assert.Contains(d,b.Toggle(set,true)); return; }
        set = d.Toggle(set);
        Assert.Equal([2,100],set.Select(x=>x.Id));
        Assert.Empty(e.Toggle(d.Toggle(set)));
        Assert.Equal(3,(a with { Catalog=2 }).Toggle(set).Length);
    }

    /// <summary>Отказ отличается от пустого поиска, повтор возвращает свежий путь одним запросом.</summary>
    [Fact]
    public async Task FilterFailureAndNewCaption()
    {
        var connection = new ScriptedConnection(new([
            Script.Error(SqlExceptionFactory.Create(229)), Script.Rows(),
            Script.Rows(Script.Row(("Id",1),("Name","Ветка"),("Parent",0),("L",1),("R",4),("Matched",false)),
                        Script.Row(("Id",2),("Name","Новое"),("Parent",1),("L",2),("R",3),("Matched",true)))
        ]), false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>connection);
        var tree = new ResidenceTree(new ResidenceData(db,db,7),[new(){Id=2, Name="Старое"}],1,true,new(),()=>Task.CompletedTask);
        await tree.LoadFilteredAsync("Id=2",new(),100);
        Assert.True(tree.Failed);
        Assert.NotEqual(0,tree.Count);
        await tree.LoadFilteredAsync("Id=2",new(),100);
        Assert.False(tree.Failed);
        Assert.Equal(0,tree.Count);
        var result = await tree.LoadFilteredAsync("Id=2",new(),100);
        Assert.Equal(["Ветка","Новое"],result.Nodes.Select(x=>x.Text));
        Assert.Equal(1,tree.Count);
        Assert.Equal(3,connection.CommandLog.Count);
        Assert.All(connection.CommandLog,sql=>Assert.StartsWith("SELECT",sql));
    }

    /// <summary>Раскрытие и одиночное выделение сохраняются в прежнем параметре настроек.</summary>
    [Fact]
    public async Task StateRoundTripAndSelectionWrite()
    {
        var initial = ResidenceTree.Parse("1, 11,1|11");
        Assert.Equal(["1", "11"], initial.ExpandedIds.Order());
        Assert.Equal(["11"], initial.SelectedIds);
        Assert.Equal(initial.ExpandedIds, ResidenceTree.Parse(ResidenceTree.Encode(initial)).ExpandedIds);
        Assert.Equal(initial.SelectedIds, ResidenceTree.Parse(ResidenceTree.Encode(initial)).SelectedIds);
        var large = new ClayTreeState { ExpandedIds = Enumerable.Range(1, 500).Select(x => x.ToString()).ToHashSet(), SelectedIds = ["499"] };
        var encoded = ResidenceTree.Encode(large);
        Assert.True(encoded.Length <= 1000);
        Assert.Equal(["499"], ResidenceTree.Parse(encoded).SelectedIds);

        var connection = new ScriptedConnection(new([Script.Scalar(1), Script.Scalar(1)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        Residence[] rows = [new() { Id = 1, Name = "Родитель", Parent = 0 }, new() { Id = 2, Name = "Дочерний", Parent = 1 }];
        IReadOnlySet<string>? open = new HashSet<string> { "1" };
        IReadOnlySet<string>? selected = new HashSet<string> { "2" };
        var tree = new ResidenceTree(new ResidenceData(db, db, 7), rows, 1, false, new(), () => Task.CompletedTask)
        {
            Expanded = () => open,
            Selected = () => selected
        };
        var state = new ClayTreeState { SelectedIds = ["2"] };
        await tree.SaveAsync("tree", state);
        await tree.SaveAsync("tree", state);
        Assert.Single(connection.CommandLog);
        Assert.Equal("1|2", connection.ParameterLog[0]["Value"]);
        var restored = await tree.LoadAsync("tree");
        Assert.Equal(["2"], restored!.SelectedIds);
        Assert.Contains("1", restored.ExpandedIds);

        open = new HashSet<string>();
        selected = new HashSet<string>();
        restored = await tree.LoadAsync("tree");
        Assert.Equal(["2"], restored!.SelectedIds);
        Assert.Contains("1", restored.ExpandedIds);
        await tree.SaveAsync("tree", new ClayTreeState());
        restored = await tree.LoadAsync("tree");
        Assert.Empty(restored!.SelectedIds);
        Assert.Empty(restored.ExpandedIds);
        open = null;
        selected = null;
        restored = await tree.LoadAsync("tree");
        Assert.Empty(restored!.SelectedIds);
        Assert.Empty(restored.ExpandedIds);
        var collapsed = new ResidenceTree(new ResidenceData(db, db, 7), rows, 1, false,
            ResidenceTree.Parse("|2"), () => Task.CompletedTask);
        restored = await collapsed.LoadAsync("tree");
        Assert.Equal(["2"], restored!.SelectedIds);
        Assert.Empty(restored.ExpandedIds);
        Assert.Equal(2, connection.CommandLog.Count);
    }

    /// <summary>После обмена ветвей старый D не исчезает при отметке E.</summary>
    [Fact]
    public void HiddenMarkUsesOneSnapshot()
    {
        BranchChoice old = new(100,"Д",3,4), moved = old with { Left=7, Right=8 }, e = new(2,"Е",2,5);
        Assert.Equal([100,2], BranchChoice.ToggleSnapshot([old],2,[moved,e]).Select(x=>x.Id));
        Assert.Throws<FormatException>(()=>BranchChoice.ToggleSnapshot([old],2,[e]));
        Assert.Throws<FormatException>(()=>BranchChoice.ToggleSnapshot([moved],2,[old,e]));
        Assert.Throws<FormatException>(()=>BranchChoice.ToggleSnapshot([old],2,[old,e],false,6,9));
        Assert.Equal(2,BranchChoice.ToggleSnapshot([moved],2,[old,e],true).Length);
        Assert.Equal([2],BranchChoice.ToggleSnapshot([old],2,[old,e]).Select(x=>x.Id));
    }

    /// <summary>Нельзя переносить корень, перемещать в потомка или сортировать разные группы.</summary>
    [Fact]
    public void Movement()
    {
        Residence a = new() { Id=1, L=1, R=8 }, b = new() { Id=10, Parent=1, L=2, R=5 },
            c = new() { Id=20, Parent=1, L=6, R=7 }, d = new() { Id=100, Parent=10, L=3, R=4 };
        Assert.False(ResidenceData.CanMove(a,c,false));
        Assert.False(ResidenceData.CanMove(b,d,false));
        Assert.False(ResidenceData.CanMove(d,c,true));
        Assert.True(ResidenceData.CanMove(b,c,true));
        Assert.True(ResidenceData.CanMove(d,c,false));
    }

    /// <summary>Подмена только DbConnection. Ни одна команда не идёт в рабочую базу.</summary>
    [Theory]
    [InlineData(ResidenceAction.Rename, "SET МестоХранения=@Name")]
    [InlineData(ResidenceAction.Child, "INSERT dbo.МестаХранения")]
    [InlineData(ResidenceAction.Copy, "INSERT dbo.МестаХранения")]
    [InlineData(ResidenceAction.Delete, "DELETE dbo.МестаХранения")]
    [InlineData(ResidenceAction.Reorder, "SET L=@TargetL")]
    [InlineData(ResidenceAction.Reparent, "SET Parent=@Destination")]
    public async Task EditCommand(ResidenceAction action, string clause)
    {
        var connection = new ScriptedConnection(new([Script.Scalar(9)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var data = new ResidenceData(db, db, 42);
        Residence row = new() { Id=9, Name="Старое", Parent=1, L=2, R=3 };
        Residence? other = action is ResidenceAction.Reorder or ResidenceAction.Reparent
            ? new() { Id=12, Parent=1, L=4, R=5 } : null;
        Assert.Equal(9, await data.ChangeAsync(action, row, other, "Новое", default));
        var sql = Assert.Single(connection.CommandLog);
        Assert.Contains(clause, sql);
        Assert.Contains("ROLLBACK TRANSACTION", sql);
        Assert.DoesNotContain("Новое", sql);
        Assert.Equal(42, Assert.Single(connection.ParameterLog)["Actor"]);
    }

    /// <summary>Дубли и подмена канала запрещены.</summary>
    [Theory]
    [InlineData("return=1&RETURN=2")]
    [InlineData("return=2&requestId=x")]
    [InlineData("return=2&selectedid=1&selectedids=2")]
    [InlineData("return=4")]
    [InlineData("clid=")]
    public void Invalid(string query) => Assert.Throws<FormatException>(() =>
        ResidenceEntry.Parse(new Uri("http://localhost/?"+query), new ConfigurationBuilder().Build()));

    /// <summary>Проверка вложенного XML с кириллицей и спецсимволами.</summary>
    [Fact]
    public void SoapXml()
    {
        var name = "Кириллица & <текст> +";
        var rows = Enumerable.Range(1,30).Select(i=>new Residence { Id=i,Name=name });
        var result = XElement.Parse(ResidenceData.Xml(rows,name,name));
        Assert.Equal(25,result.Elements("Row").Count());
        Assert.Equal(name,(string?)result.Elements("Row").First().Attribute("Name"));
        Assert.Equal(name,(string?)result.Attribute("searchParams"));
        Assert.Equal("25",(string?)XElement.Parse(ResidenceData.Xml([],name,name)).Attribute("count"));
    }
}
