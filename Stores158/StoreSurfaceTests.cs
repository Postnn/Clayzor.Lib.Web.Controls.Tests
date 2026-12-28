using Bunit;
using Kesco.App.Web.Stores.Components.Pages;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Доставка на формы, смена владельца и поздние ответы.</summary>
public sealed class StoreSurfaceTests
{
    private static ScriptEntry Person()=>Script.Rows(Script.Row(("Id",7),("Ru","Организация"),("En","Firm")));
    private static ScriptEntry Account()=>Script.Rows(Script.Row(("Id",9),("Kind",8),("Currency",183),("Manager",7),
        ("Bank",6),("Ru","Банк"),("En","Bank"),("Bic","123"),("Swift","SW")));

    /// <summary>Реальный набор флажков, позднее подтверждение и следующая печать в локальный приёмник.</summary>
    [Fact]
    public async Task Print()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/StorePerson?personId=7");
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var remote=new ScriptedConnection(new([Person(),Account(),Script.Rows(),
            new ScriptEntry{Started=started,Release=gate,Rows=Person().Rows},Account(),Script.Rows(),Person(),Account(),Script.Rows()]),false);
        StoreActionTests.Setup(b,nav,remote);
        b.JSInterop.Setup<bool>("clayFormWindow.open",_=>true).SetResult(true);
        var page=b.Render<StorePerson>();
        Assert.Equal(9,page.FindAll("[role=checkbox]").Count);
        page.FindAll("[role=checkbox]")[6].Click();
        Assert.Contains("Банк",page.Markup);
        var first=page.Find(".store-print").ClickAsync(new MouseEventArgs());
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.FindAll("button").First(x=>x.TextContent.Contains("Очистить")).Click();
        }
        finally{gate.TrySetResult();await first;}
        Assert.DoesNotContain("Банк",page.Markup);
        Assert.DoesNotContain(b.JSInterop.Invocations,x=>x.Identifier=="clayFormWindow.open");
        page.FindAll("[role=checkbox]")[6].Click();
        page.FindAll("button").First(x=>x.TextContent.Contains("English")).Click();
        Assert.Contains("Bank",page.Markup);
        await page.Find(".store-print").ClickAsync(new MouseEventArgs());
        var url=(string)b.JSInterop.VerifyInvoke("clayFormWindow.open").Arguments[0]!;
        Assert.Contains("storeVal=9",url);
        Assert.Contains("lang=en",url);
    }

    /// <summary>Переход на пустой отчёт после отказа от перемещения.</summary>
    [Fact]
    public async Task Plan()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/StoreOrder?id=1&selected=2,4,999");
        var remote=new ScriptedConnection(new(),false){Respond=cmd=>
        {
            if(!cmd.Parameters.Contains("Report"))return Script.Rows(Script.Row(("Id",1),("Name","A")),Script.Row(("Id",2),("Name","B")));
            if((int)cmd.Parameters["Report"].Value! ==2)return Script.Rows();
            return Script.Rows(Enumerable.Range(1,5).Select(i=>Script.Row(("Id",i),("Position",i),("Name","Dock-"+i))).ToArray());
        }};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<StoreOrder>();
        var grid=page.FindComponent<ClayGrid<StorePosition>>();
        Assert.Equal(5,grid.Instance.Items.Count());
        page.FindAll("button").First(x=>x.TextContent.Contains("Выше")).Click();
        Assert.Equal([2,1,4,3,5],grid.Instance.Items.Select(x=>x.Id));
        var select=page.FindComponents<MudSelect<int>>().First();
        await select.InvokeAsync(()=>select.Instance.ValueChanged.InvokeAsync(2));
        Assert.Contains("Сохранить изменения",page.Markup);
        await page.FindAll("button").Single(x=>x.TextContent=="Применить" && !x.ClassList.Contains("clay-form-toolbar-button")).ClickAsync();
        Assert.Contains("План не сохранён",page.Markup);
        Assert.Equal([2,1,4,3,5],grid.Instance.Items.Select(x=>x.Id));
        page.FindAll("button").First(x=>x.TextContent.Contains("Отбросить")).Click();
        Assert.Empty(page.FindComponent<ClayGrid<StorePosition>>().Instance.Items);
        Assert.DoesNotContain("Dock-",page.Markup);
    }

    /// <summary>Вторая правка договора до освобождения первой не получает её участников.</summary>
    [Fact]
    public async Task Agreement()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&_StoreType=21");
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var persons=new ScriptedConnection(new(),false){Respond=_=>Script.Rows()};
        var docs=new ScriptedConnection(new(),false){Respond=cmd=>
        {
            if(!cmd.CommandText.Contains("КодЛица1"))return Script.Rows();
            int id=(int)cmd.Parameters["Id"].Value!;
            var rows=Script.Rows(Script.Row(("First",id),("Second",id+1)));
            return id==10?new ScriptEntry{Started=started,Release=gate,Rows=rows.Rows}:rows;
        }};
        StoreActionTests.Setup(b,nav,persons,docs);
        var page=b.Render<StoreEditor>();
        StoreField Field(string label)=>page.FindComponents<StoreField>().Single(x=>x.Instance.Label==label).Instance;
        Task Pick(int id)=>page.InvokeAsync(()=>Field("Договор").Changed.InvokeAsync(new StoreOption{Id=id}));
        var first=Pick(10);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second=Pick(20);
        try {Assert.Equal(20,Field("Договор").Value);}
        finally {gate.TrySetResult();await Task.WhenAll(first,second);}
        Assert.Equal(20,Field("Хранитель").Value);
        Assert.Equal(21,Field("Распорядитель").Value);
        Assert.Null(Field("Подразделение распорядителя").Value);
    }
}
