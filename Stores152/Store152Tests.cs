using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;
using Kesco.App.Web.Stores.Services;
using MudBlazor;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки решений владельца #151 на реальном входе и публичной границе сборки.</summary>
public sealed class Store152Tests(ITestOutputHelper trace)
{
    private void Capture(string tag,ScriptedConnection db)
    {
        for(int i=0;i<db.CommandLog.Count;i++)
            trace.WriteLine("S152 "+System.Text.Json.JsonSerializer.Serialize(new{tag,i,sql=db.CommandLog[i],args=db.ParameterLog[i]}));
    }

    private static ScriptedConnection Empty(int n=1)=>new(new(Enumerable.Range(0,n).Select(_=>Script.Rows())),false);
    private static ScriptedConnection Users()=>new(new([Store146Screen.Employee(54),Script.Rows(),Script.Rows()]),false);
    private static DbManager Database(ScriptedConnection transport)=>new("Server=synthetic",new FakeSqlErrorHandler(),()=>transport);

    /// <summary>Старые и новые параметры сохраняют имена и порядок.</summary>
    [Fact]
    public void PublicMetadata()
    {
        var scope=typeof(StoreScope);
        string[] names=["Catalog","Ids","Selected","GroupId","Manager","Resource","Day","CardType",
            "Types","Managers","AddVirtual","NoDependency"];
        Type[] types=[typeof(StoreCatalog),typeof(int[]),typeof(int[]),typeof(int?),typeof(int?),typeof(int?),
            typeof(DateTime?),typeof(int?),typeof(int[]),typeof(int[]),typeof(bool),typeof(bool)];
        foreach(int n in new[]{8,12})
        {
            var ctor=scope.GetConstructor(types[..n]);
            Assert.NotNull(ctor);
            Assert.Equal(names[..n],ctor.GetParameters().Select(x=>x.Name));
            var split=scope.GetMethod("Deconstruct",types[..n].Select(x=>x.MakeByRefType()).ToArray());
            Assert.NotNull(split);
            Assert.Equal(names[..n],split.GetParameters().Select(x=>x.Name));
            Assert.All(split.GetParameters(),x=>Assert.True(x.IsOut));
        }
        Assert.NotNull(typeof(StorePreferences).GetConstructor([typeof(DbManager),typeof(Employee)]));
        Assert.NotNull(typeof(StorePreferences).GetConstructor([typeof(DbManager),typeof(Employee),typeof(Func<Task<string>>)]));
    }

    /// <summary>Два поколения вызовов и защитная копия массивов на смене фильтра.</summary>
    [Fact]
    public async Task CurrentCalls()
    {
        var simple=new StoreScope(StoreCatalog.Storage,[],[]);
        var extended=new StoreScope(StoreCatalog.Store,[],[],Types:[21],Managers:[7]);
        var (kind,_,_,_,_,_,_,_,types,managers,_,_)=extended;
        Assert.Equal(StoreCatalog.Store,kind);
        using var source=new StoreSelectDataSource(simple,(scope,_,_,_,_)=>
            Task.FromResult(new[]{new StoreOption{Id=scope.Types![0],Name=scope.Managers![0].ToString()}}));
        source.Change(extended with { Selected=[5] });
        types![0]=19;
        managers![0]=99;
        var option=Assert.Single((await source.ExpandPageAsync("")).Items);
        Assert.Equal((21,"7"),(option.Id,option.Name));
    }

    /// <summary>Регистр доступа при чтении не меняет белый список записи.</summary>
    [Fact]
    public async Task CaseInsensitiveRead()
    {
        using var remote=new ScriptedConnection(new([Script.Rows(Script.Row(("Name","StoreSrchText"),("Value","M")))]),false);
        using var db=Database(remote);
        var data=new StorePreferences(db,new(){Id=54});
        var owner=new StoreOwner(54,11,false);
        var values=await data.LoadAsync(owner,default);
        Assert.Equal("M",values["StoreSrchText"]);
        Assert.Equal("M",values["storesrchtext"]);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>data.SaveAsync(owner,"storesrchtext","bad",default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>data.SaveAsync(owner,"StoreSrchText","bad",default));
        Assert.Single(remote.CommandLog);
    }

    /// <summary>Отказ до запросов по обоим каналам. Не включать в ошибку значения URL.</summary>
    [Fact]
    public async Task ColdConflict()
    {
        using var users=Users();
        using var db=Empty();
        await using var view=new Store146Screen("Search=pear&StoreSrchText=plum",users,db);
        Assert.Empty(users.CommandLog);
        Assert.Empty(db.CommandLog);
        Assert.Empty(view.Page.FindAll(Store146Screen.Form));
        Assert.Contains("Search",view.Page.Markup);
        Assert.Contains("StoreSrchText",view.Page.Markup);
        Assert.DoesNotContain("pear",view.Page.Markup);
        Assert.DoesNotContain("plum",view.Page.Markup);
    }

    /// <summary>Новое положительное ожидание вместо одного старого BadSearch по #151 §2.</summary>
    [Theory, InlineData("StoreManager=7&StoreSrchExceptions=42",1),
        InlineData("StoreManager=7&StoreSrchExceptions=41,42",0),
        InlineData("StoreManager=7&StoreExcept=42,42&_StoreSrchExceptions=42",1)]
    public async Task Intersection(string url,int total)
    {
        using var users=Users();
        using var db=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>total==0?Script.Rows():Script.Rows(Script.Row(("Id",41),("Name","Only41"),("Total",1)))
        };
        await using var view=new Store146Screen(url,users,db);
        Assert.NotEmpty(view.Page.FindAll(Store146Screen.Form));
        await view.BeginFind();
        await view.BeginFind();
        Assert.Equal(2,db.CommandLog.Count);
        Assert.All(db.CommandLog,sql=>
        {
            Assert.Contains("КодРаспорядителя IN",sql);
            Assert.Contains("КодСклада NOT IN",sql);
        });
        Assert.All(db.ParameterLog,p=>
        {
            Assert.Contains(7,p.Values);
            Assert.Equal(total==1?new[]{42}:new[]{41,42},p.Where(x=>x.Key.StartsWith("Excluded")).Select(x=>(int)x.Value!));
        });
        Assert.Equal(total,view.Page.FindAll("#stores-search tbody tr").Count(x=>x.TextContent.Contains("Only41")));
        Capture("intersection"+(url.Contains("StoreExcept=")?"both":total.ToString()),db);
    }

    /// <summary>Оба ограничения сохраняются при переходе по страницам.</summary>
    [Fact]
    public async Task IntersectionPages()
    {
        using var users=Users();
        using var db=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            int id=Convert.ToInt32(cmd.Parameters["Start"].Value)==1?41:45;
            return Script.Rows(Script.Row(("Id",id),("Name","Item"+id),("Total",2)));
        }};
        await using var page=new Store146Screen("StoreManager=7&StoreSrchExceptions=42&StoreSize=1",users,db);
        Assert.NotEmpty(page.Page.FindAll(Store146Screen.Form));
        await page.BeginFind();
        await page.Page.FindAll(".clay-grid-paginator button")[^2].ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Contains("Item45",page.Page.Markup);
        Capture("intersectionPages",db);
    }

    /// <summary>Повреждение любого списка отклоняет весь поиск.</summary>
    [Theory,InlineData("StoreManager=0&StoreSrchExceptions=42"),InlineData("StoreManager=7&StoreSrchExceptions=x"),
        InlineData("StoreManager=7&StoreExcept=0&StoreSrchExceptions=42")]
    public async Task Invalid(string query)
    {
        using var users=Users();
        using var db=Empty();
        await using var page=new Store146Screen(query,users,db);
        Assert.Empty(page.Page.FindAll(Store146Screen.Form));
        Assert.Empty(db.CommandLog);
    }

    /// <summary>Сопоставляет день открытия с параметром DS_person, включая смещение границы режима 3.</summary>
    [Theory,InlineData("StoreActual=0"),InlineData("StoreActual=1"),InlineData("StoreSrchValidMode=0"),
        InlineData("StoreSrchValidMode=1"),InlineData("StoreSrchValidMode=2"),InlineData("StoreSrchValidMode=3")]
    public async Task AppliedDate(string query)
    {
        using var users=Users();
        using var db=Empty();
        await using var view=new Store146Screen(query,users,db);
        await view.BeginFind();
        var dates=db.ParameterLog.Single().Values.OfType<DateTime>().ToArray();
        Assert.Equal(query.StartsWith("StoreActual=") ? 2 : 1,dates.Length);
        var sent=Assert.Single(dates.Distinct());
        if (query.StartsWith("StoreActual="))
        {
            Assert.NotNull(view.Page.FindComponent<Clayzor.Lib.Web.Controls.Components.Grid.ClayGrid<object>>().Instance.ActiveCompositeFilter);
            return;
        }
        var day=query.EndsWith("=3")?sent.AddDays(-1):sent;
        Assert.Contains(day.ToString("dd.MM.yyyy"),view.Page.Markup);
    }

    /// <summary>Явный текст предупреждения и только одна независимая запись размера.</summary>
    [Fact]
    public async Task Warning()
    {
        using var users=new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows(),Script.Rows(
            Script.Row(("Name","StoreSrchText"),("Value","LOCAL"),("Inherited","COMMON")),
            Script.Row(("Name","StoreSrchChecked"),("Value","Text"),("Inherited","Text"))),
            Store146Screen.Employee(54),Script.NonQuery()]),false);
        using var db=new ScriptedConnection(new(),false){Respond=cmd=>Script.Rows(Enumerable.Range(1,
            Math.Min(51,Convert.ToInt32(cmd.Parameters["Finish"].Value))).Select(i=>
            Script.Row(("Id",i),("Name","Test"),("Total",51))).ToArray())};
        await using var page=new Store146Screen("clid=11",users,db);
        page.Input("");
        await page.BeginFind();
        const string message="Текст очищен только в этом окне. При следующем открытии снова применятся сохранённые настройки.";
        Assert.Contains(message,page.Page.Markup);
        Assert.DoesNotContain(users.CommandLog,x=>x.Contains("INSERT"));
        var field=page.Page.FindComponent<MudNumericField<int>>();
        await field.InvokeAsync(()=>field.Instance.ValueChanged.InvokeAsync(5));
        Assert.Contains(message,page.Page.Markup);
        Assert.Single(users.CommandLog,x=>x.Contains("INSERT"));
        Assert.Equal("StoreSrchResults",users.ParameterLog.Last()["Name"]);
    }

    /// <summary>Только четыре подписи V4 получают запасной ключ при существующей ссылке.</summary>
    [Theory, InlineData("МестоХранения"),InlineData("Хранитель"),InlineData("Распорядитель"),InlineData("ПодразделениеРаспорядителя")]
    public async Task Missing(string field)
    {
        using var remote=Empty(18);
        using var db=Database(remote);
        foreach (string order in new[]{"ASC","DESC"})
        foreach (int size in new[]{1,2})
        for(int page=1; page<=(6+size-1)/size; page++)
            await StoreDirectoryRow.ReadAsync(db,new(){Id=54},"",page,size,[],null,[],default,new(Sort:field+" "+order));
        Capture("missing-"+field,remote);
        Assert.All(remote.CommandLog,sql=>
        {
            Assert.Contains("N'#'",sql);
            Assert.Contains("nvarchar(11)",sql);
            Assert.Contains(", КодСклада) AS Position",sql);
        });
    }
}
