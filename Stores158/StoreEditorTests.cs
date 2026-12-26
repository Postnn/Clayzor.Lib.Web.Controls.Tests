using Bunit;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Web;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки смены владельца, применения и восстановления ввода.</summary>
public sealed class StoreEditorTests
{
    private static ScriptEntry Record(int id,string text)=>Script.Rows(Script.Row(("Id",id),("Name",text),
        ("Type",21),("Manager",7),("Keeper",8),("Resource",4),("Storage",3)));
    private static ScriptEntry Empty()=>Script.Rows();
    private static ScriptEntry Type()=>Script.Rows(Script.Row(("Id",21),("Root",4),("Name","Тип")));
    private static string Value(IRenderedComponent<StoreEditor> page)=>page.Find("#store-name").GetAttribute("value")??"";
    internal static async Task ChooseAsync(IRenderedComponent<StoreEditor> page,
        IRenderedComponent<MudBlazor.MudDialogProvider> dialogs,string command,string choice)
    {
        var pending=page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==command)
            .ClickAsync(new MouseEventArgs());
        dialogs.WaitForElement(".clay-editor-cancel-dialog");
        Assert.Empty(page.FindAll(".clay-editor-cancel-dialog"));
        await dialogs.FindAll(".clay-editor-cancel-dialog button").Single(x=>x.TextContent.Trim()==choice)
            .ClickAsync(new MouseEventArgs());
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>Флаг и место по отдельности участвуют в сравнении со снимком.</summary>
    [Theory,InlineData(8),InlineData(21)]
    public async Task Changed(int kind)
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&_StoreType="+kind);
        var remote=new ScriptedConnection(new(),false){Respond=cmd=>cmd.CommandText.Contains("КорневойРесурс")?
            Script.Rows(Script.Row(("Id",kind),("Root",183),("Name","Тип"))):Empty()};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<StoreEditor>();
        bool Dirty()=>page.FindComponent<Microsoft.AspNetCore.Components.Routing.NavigationLock>().Instance.ConfirmExternalNavigation;
        Assert.False(Dirty());
        if(kind==8)
        {
            page.Find("[role=checkbox]").Click();
            Assert.True(Dirty());
            Assert.True(page.Find("#store-name").HasAttribute("disabled"));
            page.Find("[role=checkbox]").Click();
        }
        else
        {
            StoreField Storage()=>page.FindComponents<StoreField>().Single(x=>x.Instance.Label=="Место хранения").Instance;
            await page.InvokeAsync(()=>Storage().Changed.InvokeAsync(new StoreOption{Id=5}));
            Assert.True(Dirty());
            await page.InvokeAsync(()=>Storage().Changed.InvokeAsync(null));
        }
        Assert.False(Dirty());
    }

    /// <summary>Отказ перечитывания и варианты отмены. Отдельная регистрация черновика.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task Draft(bool enabled)
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=42");
        int reads=0;
        var remote=new ScriptedConnection(new(),false){Respond=cmd=>cmd.CommandText.Contains("DATEADD")?
            (++reads==2?Empty():Record(42,"Dock")):cmd.CommandText.Contains("КорневойРесурс")?Type():Empty()};
        StoreActionTests.Setup(b,nav,remote,drafts:enabled);
        var state=JsonSerializer.Serialize(new{Card=StoreWriteTests.Card with{Name="draft"},Reports=Array.Empty<int>()});
        b.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.register",_=>true).SetResult(new("only",true,1,state));
        b.JSInterop.Setup<ClayDraftEditorCloseState>("clayDraftStore.readEditorCloseState",_=>true).SetResult(new(1,false,[]));
        var dialogs=b.Render<MudBlazor.MudDialogProvider>();
        var page=b.Render<StoreEditor>();
        Assert.Equal(enabled?"draft":"Dock",Value(page));
        page.Find("#store-name").Input("edit");
        await ChooseAsync(page,dialogs,"Отмена","Продолжить редактирование");
        Assert.Equal("edit",Value(page));
        await ChooseAsync(page,dialogs,"Отмена","Отменить мои изменения и загрузить из БД");
        Assert.Equal("edit",Value(page));
        Assert.Contains("Не удалось перечитать",page.Markup);
        await ChooseAsync(page,dialogs,"Отмена","Отменить мои изменения и загрузить из БД");
        Assert.Equal("Dock",Value(page));
        await page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Отмена").ClickAsync(new MouseEventArgs());
        Assert.Empty(dialogs.FindAll(".clay-editor-cancel-dialog"));
        b.JSInterop.VerifyInvoke("storesWindow.close");
        Assert.Equal(enabled,b.JSInterop.Invocations.Any(x=>x.Identifier=="clayDraftStore.discard"));
        Assert.Equal(0,remote.CommittedTransactions);
    }

    /// <summary>Смена id во время чтения. Старые данные не заменяют новую карточку.</summary>
    [Fact]
    public async Task Navigation()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=42");
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var remote=new ScriptedConnection(new(),false){Respond=cmd=>
        {
            if(!cmd.CommandText.Contains("DATEADD"))return Empty();
            return (int)cmd.Parameters["Id"].Value! ==42?
                new ScriptEntry{Started=started,Release=gate,Rows=Record(42,"old").Rows}:Record(43,"new");
        }};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<StoreEditor>();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await page.InvokeAsync(()=>nav.NavigateTo("http://localhost/Store?id=43"));
            page.Render();
        }
        finally {gate.TrySetResult();}
        page.WaitForAssertion(()=>Assert.Equal("new",Value(page)));
        Assert.DoesNotContain("№ 42",page.Markup);
    }

    /// <summary>Новая ревизия не подтверждается вместе с предыдущей. Только одно добавление.</summary>
    [Fact]
    public async Task LateInput()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&_StoreType=21&_StoreManager=7&_StoreKeeper=8&_StoreResource=4&_StoreStorage=3&_StoreName=Seed");
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes=0;
        var remote=new ScriptedConnection(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            if(cmd.CommandText=="sp_Лица_InsUpd_Склады")
                return ++writes==1?new ScriptEntry{Started=started,Release=gate,SetNonQueryOutputs=StoreWriteTests.Result(42).SetNonQueryOutputs}:StoreWriteTests.Result(42);
            if(cmd.CommandText.Contains("DATEADD"))return Record(42,writes==2?"next":"Dock");
            return cmd.CommandText.Contains("КорневойРесурс")?Type():Empty();
        }};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<StoreEditor>();
        page.Find("#store-name").Input("Dock");
        var first=page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Применить").ClickAsync(new MouseEventArgs());
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.Find("#store-name").Input("next");
        }
        finally {gate.TrySetResult();await first;}
        Assert.Equal("next",Value(page));
        await page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="OK").ClickAsync(new MouseEventArgs());
        var calls=remote.ParameterLog.Where(x=>x.ContainsKey("КодСклада")).ToArray();
        Assert.Equal(2,calls.Length);
        Assert.Equal(DBNull.Value,calls[0]["КодСклада"]);
        Assert.Equal(42,calls[1]["КодСклада"]);
        Assert.Equal("next",calls[1]["Склад"]);
        b.JSInterop.VerifyInvoke("storesWindow.close");
    }
}
