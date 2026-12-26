using Clayzor.Lib.Web.Controls.Components.Filter;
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
    /// <summary>Пустая и непустая выдача, четырнадцать колонок и повторное применение.</summary>
    [Fact]
    public async Task Results()
    {
        await using var v=new StoreStageScreen("",Replies(Script.Rows(),Rows(1),Rows(8)));
        Assert.Empty(v.Persons.CommandLog);
        Assert.Empty(v.Page.FindAll("#stores-search [data-store-id]"));
        await v.Find();
        Assert.Contains("Склады не найдены",v.Page.Markup);
        Assert.Single(v.Page.FindAll(".clay-grid-toolbar"));
        await Store146Screen.Type(v.Page,"Dock");
        Assert.Equal(14,v.Page.FindAll("thead [data-col-sql]").Count);
        var cells=v.Page.FindAll("tbody tr").Single().QuerySelectorAll("td:not(.clay-grid-service-cell)").Select(x=>x.TextContent.Trim()).ToArray();
        Assert.Equal(new[]{"Type","Depot","West","Dock-1","RX1","Goods","Keeper","Owner","Shipping","Note","","","","1"},cells);
        Assert.Equal("%Dock%",v.Persons.ParameterLog.Last()["Pattern"]);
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
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        var stale=grid.OnQueryChanged;
        var action=v.Page.FindComponents<MudButton>().First(x=>x.Markup.Contains("Keeper")).Instance.OnClick;
        await Store146Screen.Type(v.Page,"NEXT");
        Assert.Single(v.Page.FindAll("#stores-search [data-store-id]"));
        var js=v.JSInterop.Invocations.Count;
        await v.Page.InvokeAsync(()=>action.InvokeAsync(new MouseEventArgs{Detail=1}));
        await v.Page.InvokeAsync(()=>action.InvokeAsync(new MouseEventArgs{Detail=0}));
        await v.Page.InvokeAsync(()=>stale.InvokeAsync(new ClayDataQuery { PageNumber=2,PageSize=50 }));
        Assert.Equal(2,v.Persons.CommandLog.Count);
        Assert.DoesNotContain(v.JSInterop.Invocations.Skip(js),call=>call.Identifier=="clayFormWindow.open");
        Assert.Equal(2,v.Persons.CommandLog.Count);
        await v.Page.InvokeAsync(()=>stale.InvokeAsync(new ClayDataQuery { PageNumber=2,PageSize=50 }));
        Assert.Equal(2,v.Persons.CommandLog.Count);
        Assert.Equal("%NEXT%",v.Persons.ParameterLog.Last()["Pattern"]);
    }

    /// <summary>Сброс фильтров не снимает входные ограничения.</summary>
    [Fact]
    public async Task VisibilityAndClear()
    {
        await using var v=new StoreStageScreen("StoreManager=7&StoreExcept=91",Replies(Rows(1),Rows(1)));
        await Store146Screen.Type(v.Page,"ABC");
        Assert.True(v.Page.FindComponent<ClayGrid<object>>().Instance.Options.ShowColumnSettings);
        Assert.Contains("%ABC%",v.Persons.ParameterLog.Last().Values);
        await v.Page.Find(Store146Screen.Form).TriggerEventAsync("onreset",EventArgs.Empty);
        Assert.Empty(v.Page.FindAll("#stores-search [data-store-id]"));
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
        await using var v=new StoreStageScreen("clid=11",Replies(Rows(1),Rows(1)));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        Assert.Equal(new[]{"С IBAN","С местом"},grid.Conditions.Select(x=>x.Label));
        await v.Page.InvokeAsync(()=>grid.RestoreFilter(new(){Nodes=[..grid.Conditions]}));
        Assert.Contains("Iban IS NOT NULL",v.Persons.CommandLog.Last());
        Assert.Contains("StorageId IS NOT NULL",v.Persons.CommandLog.Last());
        Assert.Empty(v.Writes);
        v.Allowed=false;
        await v.Find();
        Assert.Empty(v.Page.FindAll("#stores-search [data-store-id]"));
        Assert.Equal(2,v.Persons.CommandLog.Count);
    }

    /// <summary>А, Б, А — первичный ключ меняет направление, после сжатия остаётся доступная страница.</summary>
    [Fact]
    public async Task SortAndShrink()
    {
        await using var v=new StoreStageScreen("",Replies(Rows(101),Rows(101),Rows(101),Rows(101),
            Script.Rows(),Rows(57),Rows(57,51)));
        await v.Find();
        foreach(var key in new[]{"Name","Iban","Name"})
            await v.Click($"[data-col-sql='{key}']");
        Assert.Contains("ORDER BY Name ASC, Id",v.Persons.CommandLog[1]);
        Assert.Contains("ORDER BY Iban ASC, Name ASC, Id",v.Persons.CommandLog[2]);
        Assert.Contains("ORDER BY Iban ASC, Name DESC, Id",v.Persons.CommandLog[3]);
        Assert.False(v.Profile.ContainsKey("StoreSrchSort"));
        await v.Page.FindAll(".clay-grid-paginator button").Last().ClickAsync(new MouseEventArgs());
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        Assert.Equal(2,grid.PageNumber);
        Assert.Equal(57,grid.TotalCount);
        Assert.Equal(Enumerable.Range(51,7),grid.Items.Cast<Clayzor.Lib.Entities.Entity>().Select(x=>x.Id));
        Assert.All(v.Persons.CommandLog.Skip(3),x=>Assert.Contains("ORDER BY Iban ASC, Name DESC, Id",x));
        trace.WriteLine(string.Join(",",v.Persons.ParameterLog.Select(p=>p["Start"])));
    }

    /// <summary>Входные ограничения распорядителя участвуют и в фильтре по подразделению.</summary>
    [Fact]
    public async Task Manager()
    {
        await using var v=new StoreStageScreen("StoreManager=71",Replies(Rows(1),Rows(1)));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        await v.Page.InvokeAsync(()=>grid.RestoreFilter(new(){Nodes=[new ColumnFilter{ Column="ManagerDepartment", Value="North" }]}));
        Assert.Contains(71,v.Persons.ParameterLog.Last().Values);
        Assert.Contains("%North%",v.Persons.ParameterLog.Last().Values);
        Assert.Contains("ManagerDepartment LIKE",v.Persons.CommandLog.Last());
    }

    /// <summary>Сброс и повторный поиск во время проверки условий.</summary>
    [Theory, InlineData(false),InlineData(true)]
    public async Task OutOfOrder(bool fail)
    {
        await using var v=new StoreStageScreen("StoreExcept=91",Replies(Rows(1),Rows(2),Rows(4)));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        v.DelayCatalog=true;
        v.LateFailure=fail;
        var first=v.Page.InvokeAsync(()=>grid.OnQueryChanged.InvokeAsync(new ClayDataQuery
            { PageSize=50, CompositeFilter=new(){ Nodes=[grid.Conditions[0]] } }));
        try
        {
            await v.Started.Task.WaitAsync(TimeSpan.FromSeconds(6));
            Assert.Single(v.Persons.CommandLog);
            await v.Page.Find(Store146Screen.Form).TriggerEventAsync("onreset",EventArgs.Empty);
            await Store146Screen.Type(v.Page,"B");
            Assert.False(first.IsCompleted);
            Assert.Equal(2,v.Page.FindAll("[data-store-id]").Count);
            Assert.Equal("%B%",v.Persons.ParameterLog.Last()["Pattern"]);
        }
        finally { v.Release.TrySetResult(); await first.WaitAsync(TimeSpan.FromSeconds(6)); }
        Assert.Equal(2,v.Page.FindAll("[data-store-id]").Count);
        Assert.Equal(2,v.Persons.CommandLog.Count);
        Assert.Empty(v.Page.FindAll("[aria-label='Загрузка складов']"));
        await Store146Screen.Type(v.Page,"C");
        Assert.Equal(4,v.Page.FindAll("[data-store-id]").Count);
        Assert.Equal("%C%",v.Persons.ParameterLog.Last()["Pattern"]);
        Assert.All(v.Persons.ParameterLog,args=>Assert.Equal(91,args["Excluded1"]));
    }

    /// <summary>Повторный вход сохраняет входной профиль без записи видимости полей V4.</summary>
    [Fact]
    public async Task ReopenFields()
    {
        var settings=new Dictionary<string,string>{{"StoreSrchChecked","Name"},{"StoreSrchName","ABC"}};
        for(int i=0;i<2;i++)
        {
            await using var v=new StoreStageScreen("clid=11",Replies(Rows(1)),profile:settings);
            await v.Find();
            Assert.Contains("%ABC%",v.Persons.ParameterLog.Single().Values);
            Assert.Empty(v.Writes);
            Assert.Empty(v.Page.FindAll(".store-setup"));
        }
    }

    /// <summary>Пустое название и открытые границы в общем редакторе и после сброса.</summary>
    [Fact]
    public async Task Modes()
    {
        await using var v=new StoreStageScreen("",Replies(Rows(1),Rows(1),Rows(1)));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        await v.Page.InvokeAsync(()=>grid.RestoreFilter(new(){Nodes=[
            new ColumnFilter { Column="Name",Operator=ColumnFilterOperator.IsEmpty },
            new ColumnFilter { Column="ValidFrom",Operator=ColumnFilterOperator.IsNull },
            new ColumnFilter { Column="ValidThrough",Operator=ColumnFilterOperator.IsNull }]}));
        var sql=v.Persons.CommandLog.Last();
        Assert.Contains("Name IS NULL OR Name = ''",sql);
        Assert.Contains("ValidFrom IS NULL AND ValidThrough IS NULL",sql);
        await v.Page.Find(Store146Screen.Form).TriggerEventAsync("onreset",EventArgs.Empty);
        await v.Find();
        Assert.DoesNotContain("Name IS NULL",v.Persons.CommandLog.Last());
        Assert.DoesNotContain("ValidFrom IS NULL",v.Persons.CommandLog.Last());
    }
}
