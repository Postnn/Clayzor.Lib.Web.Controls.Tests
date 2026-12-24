using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;
using Kesco.App.Web.Stores.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессии Stores из независимой проверки S03–S06.</summary>
public sealed class StoreIssue145Tests
{
    private static StoreSearchEntry Parse(string url, params (string Key,string Value)[] profile) =>
        StoreSearchEntry.Parse(new Uri("http://localhost/Search?"+url),
            profile.ToDictionary(x=>"StoreSrch"+x.Key,x=>x.Value));

    /// <summary>Выключенный текст и его режим не попадают в поиск.</summary>
    [Fact]
    public void TextOff()
    {
        var entry=Parse("",("Text","A"),("TextMode","21"),("Manager","7"),("Checked","Manager"));
        Assert.Null(entry.Filter.Text);
        Assert.Equal(7,Assert.Single(entry.Filter.Manager!.Ids));
        Assert.Equal("A",entry.Conditions.Single(x=>x.Key=="StoreSrchText").Value.Text);
        Assert.Equal(new StoreText(21,"A"),Parse("",("Text","A"),("TextMode","21"),("Checked","Text")).Filter.Text);
    }

    /// <summary>Только активный Query блокирует вход из профиля.</summary>
    [Fact]
    public void DormantQuery()
    {
        Assert.Null(Parse("",("Query","17"),("Checked","Manager"),("Manager","7")).Filter.Query);
        Assert.Throws<FormatException>(()=>Parse("",("Query","17"),("Checked","Query")));
        Assert.Throws<FormatException>(()=>Parse("StoreSrchQuery=17"));
    }

    /// <summary>Пустое современное значение передаёт приоритет настройке и затем подсказке.</summary>
    [Fact]
    public void EmptyModern()
    {
        const string url="StoreSrchManager=&_StoreSrchManager=9";
        Assert.Equal([8],Parse(url,("Manager","8"),("Checked","Manager")).Filter.Manager!.Ids);
        Assert.Equal([9],Parse(url).Filter.Manager!.Ids);
        Assert.Equal("",Parse("Search=&_Search=A").Search);
    }

    /// <summary>Сохранённый режим не инвертирует и не снимает прямой фильтр.</summary>
    [Theory,InlineData("2"),InlineData("3")]
    public void RequiredManager(string mode)
    {
        var manager=Parse("StoreSrchManager=7",("ManagerMode",mode)).Filter.Manager!;
        Assert.Equal(1,manager.Mode);
        Assert.Equal([7],manager.Ids);
    }

    /// <summary>Отсутствие календарной даты при явном режиме отличается от пустого ввода.</summary>
    [Fact]
    public void MissingDay()
    {
        var today=DateOnly.FromDateTime(DateTime.Today);
        Assert.Equal(today,Parse("StoreSrchValidMode=0").Filter.Valid!.Day);
        Assert.Null(Parse("StoreSrchValidMode=0&StoreSrchValid=").Filter.Valid!.Day);
        Assert.Null(Parse("StoreSrchValidMode=4").Filter.Valid!.Day);
        Assert.Null(Parse("",("ValidMode","0")).Filter.Valid);
    }

    /// <summary>Восстановление связанного поля и стандартного вторичного ключа.</summary>
    [Fact]
    public void RelatedSort()
    {
        Assert.Equal("Хранитель ASC, IBAN DESC",Parse("StoreSrchSort=Хранитель%20ASC,Склады.IBAN%20DESC").Filter.Sort);
        Assert.DoesNotContain(Parse("StoreSrchSort=bad").Conditions,x=>x.Applied && x.Key=="StoreSrchSort");
    }

    /// <summary>Прямой вызов с одним кэшированным Employee недостаточен для записи.</summary>
    [Fact]
    public async Task CachedActor()
    {
        using var remote=new ScriptedConnection(new([Script.NonQuery()]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var data=new StorePreferences(db,new(){Id=3});
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>data.SaveAsync(new(3,11,false),"StoreSrchText","A",default));
        Assert.Empty(remote.CommandLog);
    }

    /// <summary>Граница списка типов в DBSelect включает 20.</summary>
    [Fact]
    public async Task TypeTwenty()
    {
        using var remote=new ScriptedConnection(new([Script.Rows()]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        await StoreLookup.ReadAsync(db,null,new(){Id=3},new(StoreCatalog.Type,[],[],2),"",null,10,default);
        Assert.Contains("КодТипаСклада>=20",Assert.Single(remote.CommandLog));
    }

    /// <summary>Последняя разрешённая страница имеет контрольную строку.</summary>
    [Fact]
    public async Task FiveHundred()
    {
        using var remote=new ScriptedConnection(new([Script.Rows(Enumerable.Range(1,501).Select(i=>Script.Row(("Id",i))).ToArray())]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        using var source=new StoreSelectDataSource(new(StoreCatalog.Storage,[],[]),db,null,new(){Id=3});
        var result=await source.SearchAsync(new(){Limit=500});
        Assert.True(result.HasMore);
        Assert.Equal(500,result.Items.Count);
    }
}
