using Bunit;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>S08 — действия на странице, а не только вызов построителя фильтров.</summary>
public sealed class StoreSearchStageTests(ITestOutputHelper trace)
{
    private static ScriptEntry Rows(int count,int start=1,int take=50) =>
        Script.Rows(Enumerable.Range(start,Math.Clamp(count-start+1,0,take)).Select(i=>Script.Row(
            ("Id",i),("Name","Dock-"+i),("Iban","RX"+i),("Total",count),("Storage","Depot"),
            ("TypeName","Type"),("Resource","Goods"),("Keeper","Keeper"),("KeeperId",9),("Manager","Owner"),
            ("ManagerId",8),("ManagerDepartment","Shipping"),("Branch","West"),("Note","Note"))).ToArray());

    private static ScriptedConnection Replies(params ScriptEntry[] rows)=>new(new(rows),false);
    private static string Field(string key)=>$"[data-condition='{key}']";
    private static string Input(string key)=>Field(key)+" .clay-text input";

    /// <summary>Пустая и непустая выдача, двенадцать колонок и повторное применение.</summary>
    [Fact]
    public async Task Results()
    {
        await using var v=new StoreStageScreen("",Replies(Script.Rows(),Rows(1),Rows(8)));
        Assert.Empty(v.Persons.CommandLog);
        Assert.Empty(v.Page.FindAll("#stores-search"));
        await v.Find();
        Assert.Contains("Склады не найдены",v.Page.Markup);
        Assert.Contains("Все доступные",v.Page.Find(".store-description").TextContent);
        v.Page.Find(Store146Screen.Field).Input("Dock");
        await v.Find();
        Assert.Equal(12,v.Page.FindAll("thead [data-col-sql]").Count);
        var cells=v.Page.FindAll("tbody tr").Single().QuerySelectorAll("td").Select(x=>x.TextContent.Trim()).ToArray();
        Assert.Equal(new[]{"Type","Depot","West","Dock-1","RX1","Goods","Keeper","Owner","Shipping","Note","",""},cells);
        Assert.Contains("Dock",v.Page.Find(".store-description").TextContent);
        await v.Find();
        Assert.Equal(8,v.Page.FindAll("[data-store-id]").Count);
        Assert.Equal(1,v.Page.Find(".clay-search-panel").TextContent.Split("Всего:").Length-1);
        Assert.Equal(3,v.Persons.CommandLog.Count);
    }

    /// <summary>Старый получатель мыши, Enter и сохранённое событие пагинатора не применяются.</summary>
    [Fact]
    public async Task Stale()
    {
        await using var v=new StoreStageScreen("StoreExcept=91",Replies(Rows(51),Rows(1)));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<StoreDirectoryRow>>().Instance;
        var stale=grid.OnQueryChanged;
        var action=v.Page.FindComponents<MudButton>().First(x=>x.Markup.Contains("Keeper")).Instance.OnClick;
        v.Page.Find(Store146Screen.Field).Input("NEXT");
        Assert.Empty(v.Page.FindAll("#stores-search"));
        Assert.Empty(v.Page.FindAll(".store-person"));
        var js=v.JSInterop.Invocations.Count;
        await v.Page.InvokeAsync(()=>action.InvokeAsync(new MouseEventArgs{Detail=1}));
        await v.Page.InvokeAsync(()=>action.InvokeAsync(new MouseEventArgs{Detail=0}));
        await v.Page.InvokeAsync(()=>stale.InvokeAsync(new ClayDataQuery { PageNumber=2,PageSize=50 }));
        Assert.Single(v.Persons.CommandLog);
        Assert.Equal(js,v.JSInterop.Invocations.Count);
        await v.Page.Find(".clay-search-input").KeyDownAsync(new KeyboardEventArgs{Key="Enter"});
        Assert.Equal(2,v.Persons.CommandLog.Count);
        await v.Page.InvokeAsync(()=>stale.InvokeAsync(new ClayDataQuery { PageNumber=2,PageSize=50 }));
        Assert.Equal(2,v.Persons.CommandLog.Count);
        Assert.Equal("%NEXT%",v.Persons.ParameterLog.Last()["Pattern"]);
    }

    /// <summary>Настройка отменяется целиком. Обязательные поля и исключения переживают очистку.</summary>
    [Fact]
    public async Task VisibilityAndClear()
    {
        await using var v=new StoreStageScreen("StoreManager=7&StoreExcept=91",Replies(Rows(1),Rows(1)));
        await v.Click(".store-expand");
        Assert.Equal(15,v.Page.FindAll("[data-condition]").Count);
        foreach(var (key,clid) in new[]{("Stores",75),("Query",75),("Storage",26),("Keeper",15),("Manager",16),("Rsrc",17)})
            Assert.Equal(clid.ToString(),v.Page.Find(Field(key)).GetAttribute("data-clid"));
        await v.Click(".store-setup");
        await v.Click("[data-visibility='Descr'] [role=checkbox]");
        await v.Click(".store-cancel");
        Assert.NotEmpty(v.Page.FindAll(Field("Descr")));
        await v.Click(".store-setup");
        await v.Click("[data-visibility='Descr'] [role=checkbox]");
        await v.Click("[data-visibility='Manager'] [role=checkbox]");
        await v.Click(".store-apply");
        Assert.Empty(v.Page.FindAll(Field("Descr")));
        Assert.NotEmpty(v.Page.FindAll(Field("Manager")));
        v.Page.Find(Input("Name")).Input("ABC");
        await v.Find();
        Assert.Contains("%ABC%",v.Persons.ParameterLog.Last().Values);
        await v.Click(".store-clear");
        Assert.Empty(v.Page.FindAll("#stores-search"));
        await v.Find();
        Assert.DoesNotContain("%ABC%",v.Persons.ParameterLog.Last().Values);
        Assert.All(v.Persons.ParameterLog,p=>
        {
            Assert.Equal(91,p["Excluded1"]);
            Assert.Contains(7,p.Values);
        });
        Assert.Empty(v.Profile);
    }

    /// <summary>Выбор дополнительных условий в интерфейсе, язык и отзыв разрешения.</summary>
    [Fact]
    public async Task Extra()
    {
        await using var v=new StoreStageScreen("clid=11",Replies(Rows(1)));
        v.Language="en";
        await v.Click(".store-expand");
        Assert.Contains("With storage",v.Page.Find(Field("Query")).TextContent);
        await v.Click("[data-query='801'] [role=checkbox]");
        await v.Click("[data-query='802'] [role=checkbox]");
        await v.Find();
        Assert.Contains("With IBAN",v.Page.Find(".store-description").TextContent);
        Assert.Equal("801,802",v.Profile["StoreSrchQuery"]);
        Assert.Contains("s.IBAN IS NOT NULL",v.Persons.CommandLog.Single());
        Assert.Contains("s.КодМестаХранения IS NOT NULL",v.Persons.CommandLog.Single());
        v.Allowed=false;
        await v.Find();
        Assert.Empty(v.Page.FindAll("#stores-search"));
        Assert.Single(v.Persons.CommandLog);
    }

    /// <summary>А, Б, А — первичный ключ меняет направление, после сжатия остаётся доступная страница.</summary>
    [Fact]
    public async Task SortAndShrink()
    {
        await using var v=new StoreStageScreen("",Replies(Rows(101),Rows(101),Rows(101),Rows(101),
            Script.Rows(),Rows(57),Rows(57,51)));
        await v.Find();
        await v.Click(".store-sort");
        foreach(var key in new[]{"Склад","IBAN","Склад"})
            await v.Click($"[data-sort='{key}']");
        Assert.Contains("ORDER BY IBAN ASC, Склад ASC, КодСклада",v.Persons.CommandLog[2]);
        Assert.Contains("ORDER BY Склад DESC, IBAN ASC, КодСклада",v.Persons.CommandLog[3]);
        Assert.Equal("Склад DESC, IBAN ASC",v.Profile["StoreSrchSort"]);
        await v.Page.FindAll(".clay-grid-paginator button").Last().ClickAsync(new MouseEventArgs());
        var grid=v.Page.FindComponent<ClayGrid<StoreDirectoryRow>>().Instance;
        Assert.Equal(2,grid.PageNumber);
        Assert.Equal(57,grid.TotalCount);
        Assert.Equal(Enumerable.Range(51,7),grid.Items.Select(x=>x.Id));
        Assert.All(v.Persons.CommandLog.Skip(3),x=>Assert.Contains("ORDER BY Склад DESC, IBAN ASC, КодСклада",x));
        trace.WriteLine(string.Join(",",v.Persons.ParameterLog.Select(p=>p["Start"])));
    }

    /// <summary>Зависимости распорядителя и исключение уже выбранных кодов внутри действующего ClaySelect.</summary>
    [Fact]
    public async Task Manager()
    {
        var manager=Script.Rows(Script.Row(("КодЛица",71),("Кличка","North")));
        await using var v=new StoreStageScreen("",Replies(manager,
            Script.Rows(Script.Row(("КодЛица",72),("Кличка","South"))),
            Script.Rows(Script.Row(("Id",80),("Name","Unit"))),Rows(1)));
        await v.Click(".store-expand");
        async Task Pick(string key)
        {
            await v.Click(Field(key)+" .clay-select-button");
            v.Page.WaitForElement(Field(key)+" .clay-select-option");
            await v.Click(Field(key)+" .clay-select-option");
        }
        await Pick("Manager");
        await Pick("Manager");
        Assert.Contains(71,v.Persons.ParameterLog[1].Values);
        await Pick("MngrDpt");
        Assert.Equal(71,v.Persons.ParameterLog[2]["Ids1"]);
        Assert.Equal(72,v.Persons.ParameterLog[2]["Ids2"]);
        await v.Find();
        Assert.Contains(80,v.Persons.ParameterLog.Last().Values);
        Assert.Contains("Unit",v.Page.Find(".store-description").TextContent);
        await v.Click(Field("Manager")+" .store-selection button");
        Assert.DoesNotContain("Unit",v.Page.Find(Field("MngrDpt")).TextContent);
        Assert.Empty(v.Page.FindAll("#stores-search"));
    }

    /// <summary>Чтение A на DS_user завершается после принятия B на DS_person.</summary>
    [Theory, InlineData(false),InlineData(true)]
    public async Task OutOfOrder(bool fail)
    {
        await using var v=new StoreStageScreen("StoreExcept=91",Replies(Rows(2),Rows(4)));
        await v.Click(".store-expand");
        await v.Click("[data-query='801'] [role=checkbox]");
        v.DelayCatalog=true;
        v.LateFailure=fail;
        v.Page.Find(Store146Screen.Field).Input("A");
        var first=v.Find();
        try
        {
            await v.Started.Task.WaitAsync(TimeSpan.FromSeconds(6));
            Assert.Empty(v.Persons.CommandLog);
            await v.Click("[data-query='801'] [role=checkbox]");
            v.Page.Find(Store146Screen.Field).Input("B");
            await v.Find().WaitAsync(TimeSpan.FromSeconds(6));
            Assert.False(first.IsCompleted);
            Assert.Equal(2,v.Page.FindAll("[data-store-id]").Count);
            Assert.Equal("%B%",v.Persons.ParameterLog.Single()["Pattern"]);
        }
        finally { v.Release.TrySetResult(); await first.WaitAsync(TimeSpan.FromSeconds(6)); }
        Assert.Equal(2,v.Page.FindAll("[data-store-id]").Count);
        Assert.Contains("B",v.Page.Find(".store-description").TextContent);
        Assert.Empty(v.Page.FindAll("[aria-label='Загрузка складов']"));
        v.Page.Find(Store146Screen.Field).Input("C");
        await v.Find();
        Assert.Equal(4,v.Page.FindAll("[data-store-id]").Count);
        Assert.Equal("%C%",v.Persons.ParameterLog.Last()["Pattern"]);
        Assert.All(v.Persons.ParameterLog,args=>Assert.Equal(91,args["Excluded1"]));
    }

    /// <summary>Отмена и применение настроек в разных открытиях 11. Активное поле не скрывается.</summary>
    [Fact]
    public async Task ReopenFields()
    {
        var settings=new Dictionary<string,string>{{"StoreSrchChecked","Name"},{"StoreSrchName","ABC"}};
        await using(var first=new StoreStageScreen("clid=11",Replies(),profile:settings))
        {
            await first.Click(".store-setup");
            await first.Click("[data-visibility='Name'] [role=checkbox]");
            await first.Click("[data-visibility='Descr'] [role=checkbox]");
            await first.Click(".store-cancel");
            Assert.False(settings.ContainsKey("StoreSrchFields"));
            await first.Click(".store-setup");
            await first.Click("[data-visibility='Descr'] [role=checkbox]");
            await first.Click(".store-apply");
            Assert.Contains("Name",settings["StoreSrchFields"]);
            Assert.DoesNotContain("Description",settings["StoreSrchFields"]);
            Assert.Single(first.Users.CommandLog,x=>x.Contains("INSERT"));
            Assert.Empty(first.Persons.CommandLog);
        }
        await using var next=new StoreStageScreen("clid=11",Replies(Rows(1)),profile:settings);
        await next.Click(".store-expand");
        Assert.Empty(next.Page.FindAll(Field("Descr")));
        Assert.NotEmpty(next.Page.FindAll(Field("Name")));
        await next.Find();
        Assert.Contains("%ABC%",next.Persons.ParameterLog.Single().Values);
    }

    /// <summary>Выбор режима пустоты и режима без дат независимо от значений соседей.</summary>
    [Fact]
    public async Task Modes()
    {
        await using var v=new StoreStageScreen("",Replies(Rows(1),Rows(1)));
        await v.Click(".store-expand");
        var name=v.Page.FindComponents<MudSelect<int>>()[5];
        await name.InvokeAsync(()=>name.Instance.ValueChanged.InvokeAsync(23));
        Assert.Empty(v.Page.FindAll(Input("Name")));
        var valid=v.Page.FindComponents<MudSelect<int>>()[2];
        await valid.InvokeAsync(()=>valid.Instance.ValueChanged.InvokeAsync(4));
        Assert.Empty(v.Page.FindAll(Field("Valid")+" .clay-date"));
        await v.Find();
        var sql=v.Persons.CommandLog.Single();
        Assert.Contains("Склад = @",sql);
        Assert.Contains("От IS NULL AND До IS NULL",sql);
        Assert.Contains("Пусто",v.Page.Find(".store-description").TextContent);
        await v.Click(".store-clear");
        await v.Find();
        Assert.DoesNotContain("Склад = @",v.Persons.CommandLog.Last());
        Assert.DoesNotContain("От IS NULL AND До IS NULL",v.Persons.CommandLog.Last());
    }
}
