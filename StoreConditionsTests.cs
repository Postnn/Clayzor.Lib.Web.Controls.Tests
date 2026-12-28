using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Kesco.App.Web.Stores.Services;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Параметры настоящей команды DS_person на подменном соединении.</summary>
public sealed class StoreConditionsTests(ITestOutputHelper output)
{
    private static Uri Address(string query) => new("http://localhost/Search?" + query);

    /// <summary>Полный граничный набор попадает в команду поиска, транспорт возвращает строку.</summary>
    [Fact]
    public async Task FiveHundredStorageKeys()
    {
        var ids = Enumerable.Range(1,500).ToArray();
        var entry = StoreSearchEntry.Parse(Address(""));
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("Id",8),("Name","Склад"),("Total",1)))]),false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var filter = entry.Filter with { Storage = new StoreList(1,ids) };
        var rows = await StoreDirectoryRow.ReadAsync(db,new Employee{Id=1},entry.Search,1,50,entry.Excluded,entry.Kind,entry.Types,default,filter);
        Assert.Equal(8,Assert.Single(rows).Id);
        Assert.True(Assert.Single(remote.ParameterLog).Count >= 500);
    }

    /// <summary>Исключение старого и нового семейства, происхождение и предзаполнение CLID.</summary>
    [Fact]
    public void Origins()
    {
        var settings = new Dictionary<string,string>{{"StoreSrchManager","8"},{"StoreSrchChecked","Manager"},{"StoreSrchText",""}};
        var entry = StoreSearchEntry.Parse(Address("StoreManager=7&_StoreManager=9"),settings);
        Assert.Equal(7,Assert.Single(entry.Filter.Manager!.Ids));
        Assert.Equal(StoreOrigin.Direct,entry.Conditions.Single(x=>x.Key=="StoreManager").Value.Origin);
        entry = StoreSearchEntry.Parse(Address("_StoreSrchManager=9&_StoreSrchText=hint"),settings);
        Assert.Equal("",entry.Search);
        Assert.Equal(8,Assert.Single(entry.Filter.Manager!.Ids));
        Assert.Equal(StoreOrigin.Saved,entry.Conditions.Single(x=>x.Key=="StoreSrchManager").Value.Origin);
        Assert.Equal([41,42],StoreSearchEntry.Parse(Address("StoreExcept=41&StoreSrchExceptions=42")).Excluded);
        Assert.Null(StoreSearchEntry.Parse(Address(""),new Dictionary<string,string>{{"StoreSrchManager","7"}}).Filter.Manager);
    }

    /// <summary>Недостоверный вход не превращается в запрос без ограничения.</summary>
    [Theory, InlineData("StoreSrchQuery="), InlineData("StoreSrchQuery=1"),InlineData("StoreSrchManager=0"),
        InlineData("StoreSrchValid=20260229"),InlineData("StoreActual=20261301"),InlineData("StoreSize=1000"),
        InlineData("StoreManager=1&StoreSrchManager=2"),InlineData("StoreSrchNameMode=99"),
        InlineData("StoreSrchName=abc&storesrchname=def"),InlineData("StoreSrchChecked=Query")]
    public void Reject(string query) => Assert.Throws<FormatException>(()=>StoreSearchEntry.Parse(Address(query)));

    /// <summary>Непустая строка транспорта и сериализованный след генерации для независимой проверки множеств.</summary>
    [Fact]
    public async Task Commands()
    {
        async Task Command(string name,string query,int page=1,int size=50,Dictionary<string,string>? saved=null,bool legacy=false)
        {
            var entry = StoreSearchEntry.Parse(Address(query),saved,new DateOnly(2026,12,21));
            using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("Id",8),("Name","А"),("Total",51)))]),false);
            using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
            var rows = await StoreDirectoryRow.ReadAsync(db,new Employee{Id=1},entry.Search,page,size,entry.Excluded,entry.Kind,entry.Types,default,legacy ? null : entry.Filter);
            Assert.Equal(8,Assert.Single(rows).Id);
            var sql = Assert.Single(remote.CommandLog);
            var args = Assert.Single(remote.ParameterLog);
            Assert.Contains("COUNT(*) OVER()",sql);
            Assert.Contains("Position BETWEEN",sql);
            Assert.DoesNotContain("альфа",sql);
            if (name=="nine") Assert.Equal(123,args["Code"]);
            if (name=="ten") Assert.DoesNotContain("КодСклада=@Code",sql);
            if (name=="all") Assert.Contains("КодПодразделенияРаспорядителя IN",sql);
            if (name=="missing") Assert.Contains("КодДоговора IS NULL",sql);
            output.WriteLine("COMMAND "+JsonSerializer.Serialize(new {name,sql,args}));
        }
        for (int mode=11; mode<=24; mode++)
            await Command("text"+mode,$"StoreSrchDescrMode={mode}&StoreSrchDescr=альфа%20%20%26%09%C2%A0бета");
        for (int mode=0; mode<=4; mode++)
            await Command("date"+mode,$"StoreSrchValidMode={mode}&StoreSrchValid=20261221");
        await Command("nine","Search=000000123");
        await Command("ten","Search=0000000123");
        await Command("name","StoreSrchName=ABC");
        await Command("both","StoreSrchName=ABC&StoreSrchIban=ABC");
        await Command("split","Search=альфа%20бета");
        await Command("neg12","StoreSrchTextMode=12&StoreSrchText=альфа%20бета");
        await Command("neg16","StoreSrchTextMode=16&StoreSrchText=альфа%20бета");
        await Command("apostrophe","StoreSrchName=альфа%27бета");
        await Command("missingDate","StoreSrchValidMode=0");
        await Command("disabledDate","",saved:new(){{"StoreSrchValidMode","0"},{"StoreSrchValid","20261221"}});
        await Command("explicitEmpty","StoreSrchValidMode=0&StoreSrchValid=",saved:new(){{"StoreSrchValid","20261221"}});
        await Command("open","StoreSrchValidMode=4");
        await Command("empty","StoreSrchValid=&StoreSrchValidMode=0");
        await Command("missing","StoreSrchStorageMode=4&StoreSrchMngrDptMode=4&StoreSrchAgrmntMode=4");
        await Command("all","StoreSrchStores=1,2&StoreSrchManager=7&StoreSrchKeeper=9&StoreSrchStorage=4&StoreSrchType=21&StoreSrchMngrDpt=5&StoreSrchRsrc=6&StoreSrchAgrmnt=8&StoreSrchDprt=A");
        await Command("unknown","StoreNoName=1");
        await Command("excluded","StoreExcept=41&StoreSrchExceptions=42");
        await Command("manager","StoreManager=7&_StoreManager=9");
        await Command("group","StoreKindType=-2&StoreType=1");
        await Command("notin","StoreSrchStorageMode=2&StoreSrchStorage=4");
        await Command("present","StoreSrchStorageMode=3");
        string[] fields=["ТипыСкладов.ТипСклада","МестоХранения","Склады.Филиал","Склады.Склад","Склады.IBAN",
            "Ресурсы.РесурсРус","Хранитель","Распорядитель","ПодразделениеРаспорядителя","Склады.Примечание","Склады.От","По"];
        for (var index=0;index<fields.Length;index++)
        for (var page=1;page<=2;page++)
            await Command($"sort{index}.{page}","StoreSrchSort="+Uri.EscapeDataString(fields[index]+" ASC"),page,2);
        await Command("oldgroup","StoreKindType=-2",legacy:true);
        await Command("disabled","",saved:new(){{"StoreSrchText","ABC"},{"StoreSrchChecked","Manager"},{"StoreSrchManager","7"},{"StoreSrchQuery","17"}});
        await Command("enabled","",saved:new(){{"StoreSrchText","ZZZ"},{"StoreSrchChecked","Text,Manager"},{"StoreSrchManager","7"}});
        foreach (var mode in new[]{"2","3"})
            await Command("direct"+mode,"StoreSrchManager=7",saved:new(){{"StoreSrchManagerMode",mode}});
        await Command("page1","StoreSrchSort=От%20DESC",1,5);
        await Command("page2","StoreSrchSort=От%20DESC",2,5);
    }
}
