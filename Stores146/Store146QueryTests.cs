using System.Globalization;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;
using Kesco.App.Web.Stores.Services;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Снимает команды после раскрытия параметров Dapper. Множества проверяет verify146.py.</summary>
public sealed class Store146QueryTests(ITestOutputHelper output)
{
    private static readonly DateOnly Leap = new(2028,2,29);

    private void Capture(string tag, ScriptedConnection db)
    {
        Assert.NotEmpty(db.CommandLog);
        for (var i=0; i<db.CommandLog.Count; i++)
            output.WriteLine("S146 " + JsonSerializer.Serialize(new { tag, i, sql=db.CommandLog[i], args=db.ParameterLog[i] }));
    }

    private static ScriptedConnection Replies(int count=1) =>
        new(new(Enumerable.Range(0,count).Select(_=>Script.Rows())),false);

    private static StoreSearchEntry Parse(string query, IReadOnlyDictionary<string,string>? saved=null) =>
        StoreSearchEntry.Parse(new Uri("http://localhost/Search?"+query),saved,Leap);

    private async Task Directory(string tag, StoreSearchEntry entry, bool oldApi=false)
    {
        using var remote=Replies();
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        var employee=new Employee{Id=54};
        if (oldApi)
            await StoreDirectoryRow.ReadAsync(db,employee,entry.Search,1,50,entry.Excluded,entry.Kind,entry.Types,default);
        else
            await StoreDirectoryRow.ReadAsync(db,employee,entry.Search,1,50,entry.Excluded,entry.Kind,entry.Types,default,entry.Filter);
        Capture(tag,remote);
    }

    /// <summary>Фиксированное сегодня и три явных дня. Ошибочная дата в режиме 4 не читается.</summary>
    [Fact]
    public async Task Valid()
    {
        foreach (var mode in Enumerable.Range(0,5))
        {
            var prefix="StoreSrchValidMode="+mode;
            foreach (var (name,date) in new (string,string?)[]{("absent",null),("empty",""),
                ("bad","20280230"),("minus","20280228"),("day","20280229"),("plus","20280301")})
            {
                var query=prefix+(date==null?"":"&StoreSrchValid="+date);
                if (name=="bad" && mode!=4)
                {
                    Assert.Throws<FormatException>(()=>Parse(query));
                    output.WriteLine($"Valid {mode} {query} rejected before DS_person");
                    continue;
                }
                var entry=Parse(query);
                Assert.Equal(mode,entry.Filter.Valid!.Mode);
                if (name=="absent") Assert.Equal(mode==4 ? null : Leap,entry.Filter.Valid.Day);
                await Directory($"date-{mode}-{name}",entry);
            }
        }
        await Directory("actual",Parse("StoreActual=20280229"));
        await Directory("actual-on",Parse("StoreActual=1"));
        await Directory("actual-off",Parse("StoreActual=0"));
        Assert.Throws<FormatException>(()=>Parse("StoreActual=20280230"));
    }

    /// <summary>Модель V4 DatePicker.Value по исходнику 0ac108d7, без Web Forms и реальной БД.</summary>
    [Fact]
    public async Task LegacyDatePath()
    {
        foreach (var mode in Enumerable.Range(0,5))
        {
            foreach (var raw in new string?[]{null,"","31.02.2028","20280229","29.02.2028"})
            {
                // На чистом контроле base.Value начинается с пустой строки.
                var accepted=DateTime.TryParse(raw,CultureInfo.GetCultureInfo("ru-RU"),DateTimeStyles.None,out var date);
                string? value=accepted ? date.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture) : "";
                Assert.NotNull(value);
                Assert.Equal(raw=="29.02.2028",accepted);
                var predicate=mode==4 ? "both null" : accepted ? $"mode {mode} at {value}" : "none";
                output.WriteLine($"V4 model {mode} raw '{raw??"<missing>"}' predicate {predicate}");
            }
            await Directory($"dotted-{mode}",Parse($"StoreSrchValidMode={mode}&StoreSrchValid=29.02.2028"));
        }
        Assert.True(DateTime.TryParseExact("20280229","yyyyMMdd",CultureInfo.GetCultureInfo("en-US"),
            DateTimeStyles.None,out var legacyDay));
        Assert.Equal(Leap,DateOnly.FromDateTime(legacyDay));
    }

    private async Task Form(string tag,string query,int total=0,params (string Name,string Value)[] saved)
    {
        using var users = new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows(),
            Script.Rows(saved.Select(x=>Script.Row(("Name",x.Name),("Value",x.Value))).ToArray())]),false);
        // Для навигации задаём только каркас страницы. Независимый расчёт ID выполняется вне этого транспорта.
        using var remote=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>
            {
                var start=Convert.ToInt32(cmd.Parameters["Start"].Value);
                var finish=Convert.ToInt32(cmd.Parameters["Finish"].Value);
                return Script.Rows(Enumerable.Range(start,Math.Max(0,Math.Min(total,finish)-start+1))
                    .Select(x=>Script.Row(("Id",9000+x),("Name","Макет "+x),("Total",total))).ToArray());
            }
        };
        await using var view=new Store146Screen(query,users,remote);
        view.Find();
        if (total>0)
        {
            var pages = tag=="page501" ? 2 : (total+2)/3;
            for (var page=2;page<=pages;page++)
                view.Page.FindAll(".clay-grid-paginator button")[^2].Click();
            Assert.Equal(pages,remote.CommandLog.Count);
        }
        Assert.DoesNotContain(users.CommandLog,x=>x.Contains("INSERT"));
        Capture(tag,remote);
    }

    /// <summary>Реальная кнопка, конфликт семейств, профиль, подсказка и прямой параметр.</summary>
    [Fact]
    public async Task Priorities()
    {
        (string,string)[] saved=[("StoreSrchText","lime"),("StoreSrchChecked","Text")];
        const string mixed="Search=pear&StoreSrchText=plum&_StoreSrchText=fig";
        Assert.Throws<FormatException>(()=>Parse(mixed));
        using var users=new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows()]),false);
        using var remote=Replies();
        await using var denied=new Store146Screen(mixed,users,remote);
        Assert.Empty(denied.Page.FindAll(Store146Screen.Button));
        Assert.Contains("Смешаны",denied.Page.Markup);
        Assert.Empty(remote.CommandLog);
        await Form("old","Search=pear&_Search=fig",0,saved);
        await Form("direct","StoreSrchText=plum&_StoreSrchText=fig",0,saved);
        await Form("saved","StoreSrchText=&_StoreSrchText=fig",0,saved);
        await Form("hint","_StoreSrchText=fig");
        await Form("old-with-saved","Search=pear",0,saved);
        await Form("old-empty","Search=&_Search=fig",0,saved);
        await Form("date-ui","StoreSrchValidMode=0&StoreSrchValid=20280229");
    }

    /// <summary>Связанные сортировки, сочетания отрицаний и полная навигация через ClayGrid.</summary>
    [Fact]
    public async Task PredicatesAndPages()
    {
        foreach (var x in new[]{12,16})
        {
            await Form($"general{x}",$"StoreSrchTextMode={x}&StoreSrchText=red%20blue");
            foreach (var y in new[]{12,16})
                await Form($"and{x}-{y}",$"StoreSrchDescr=red%20blue&StoreSrchDescrMode={x}&StoreSrchDprt=red%20blue&StoreSrchDprtMode={y}");
        }
        foreach(var key in new[]{"Хранитель","Распорядитель","ПодразделениеРаспорядителя","МестоХранения","ТипыСкладов.ТипСклада","Ресурсы.РесурсРус"})
            await Form("sort-"+key,"StoreSrchResults=3&StoreSrchSort="+Uri.EscapeDataString(key+" ASC, Склады.IBAN DESC"),8);
        await Form("limit-page","StoreSrchResults=3&StoreSrchSort=КодСклада%20ASC",8);
    }

    /// <summary>Сравнивает прежнюю перегрузку и действующий поиск. Берёт лимит, конец страницы и следующий ID.</summary>
    [Fact]
    public async Task GroupsAndLimit()
    {
        foreach (var group in new[]{-2,-1,1,2})
        {
            var entry=Parse("StoreKindType="+group);
            await Directory("overload"+group,entry,true);
            await Directory("catalog"+group,entry);
            foreach (var kind in new[]{StoreCatalog.Type,StoreCatalog.Store})
                await Lookup(kind.ToString()+group,new(kind,[],[],group),kind==StoreCatalog.Store?[-811,-812,819,820,821,822]:[-1,19,20,21]);
        }
        await Lookup("selected",new(StoreCatalog.Store,[],[820],-2),[820,821]);
        await Lookup("bank",new(StoreCatalog.Bank,[],[]),[71,72,73,74]);
        await Lookup("keeper",new(StoreCatalog.Keeper,[],[]),[71,72,73,74]);
        using var remote=Replies(5);
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        foreach (var kind in new[]{StoreCatalog.Department,StoreCatalog.Resource,StoreCatalog.Agreement})
        {
            using var invalid=new StoreSelectDataSource(new(kind,[],[]),db,null,new(){Id=54});
            await Assert.ThrowsAsync<FormatException>(()=>invalid.SearchAsync(new(){Limit=5}));
            await Assert.ThrowsAsync<FormatException>(()=>invalid.ExpandPageAsync(""));
            await Assert.ThrowsAsync<FormatException>(()=>invalid.GetByIdAsync(71));
        }
        Assert.Empty(remote.CommandLog);
        using var boundary=new StoreSelectDataSource(new(StoreCatalog.Storage,[],[]),db,null,new(){Id=54});
        await boundary.SearchAsync(new(){Limit=500});
        await boundary.ExpandPageAsync("");
        await boundary.GetByIdAsync(6500);
        await boundary.GetByIdAsync(6501);
        await boundary.GetByIdAsync(6504);
        Capture("boundary",remote);
        await Form("page501","StoreSrchResults=500&StoreSrchSort=КодСклада%20ASC",503);
        using var last=new StoreSelectDataSource(new(StoreCatalog.Storage,[],[]),(_,_,_,take,_) =>
            Task.FromResult(Enumerable.Range(6001,503).Take(take).Select(i=>new StoreOption{Id=i}).ToArray()));
        var expanded=await last.ExpandPageAsync("");
        Assert.True(expanded.HasMore);
        Assert.Equal(6500,expanded.Items.Last().Id);
        Assert.DoesNotContain(expanded.Items,item=>item.Id==6501);
    }

    private async Task Lookup(string tag,StoreScope scope,int[] ids)
    {
        using var remote=Replies(2+ids.Length);
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        using var source=new StoreSelectDataSource(scope,db,null,new(){Id=54});
        await source.SearchAsync(new(){Limit=20});
        await source.ExpandPageAsync("");
        foreach(var id in ids) await source.GetByIdAsync(id);
        Assert.Equal(2+ids.Count(x=>!scope.Selected.Contains(x)),remote.CommandLog.Count);
        Capture(tag,remote);
    }
}
