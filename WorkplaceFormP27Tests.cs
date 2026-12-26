using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>PE-027: первое открытие формы использует actor текущей загрузки.</summary>
public sealed class WorkplaceFormP27Tests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public WorkplaceFormP27Tests() => DapperColumnMapper.Initialize();

    /// <summary>Actor 4 доходит до проверки доступа, затем состояние загружается один раз.</summary>
    [Fact]
    public async Task FirstLoadUsesResolvedActor()
    {
        const string state = "<State><Employee>Иванов</Employee><PlaceType>1</PlaceType></State>";
        using var connection = new ScriptedConnection(new([
            Employee(), Script.Rows(Script.Row(("Value", 1))), Script.Rows(Script.Row(("Value", state)))
        ]), false);
        await using var ctx = new BunitContext();
        Configure(ctx,connection);
        var page = ctx.Render<Workplace>();
        page.WaitForAssertion(() => Assert.True(page.Markup.Contains("Иванов"), page.Markup));
        var access = connection.ParameterLog[connection.CommandLog.IndexOf(SQLQueries.SELECT_WorkplaceAccess)];
        Assert.Equal(4, access["ActorId"]);
        Assert.Equal(42, access["EmployeeId"]);
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.SELECT_WorkplaceState));
    }

    private static void Configure(BunitContext ctx,ScriptedConnection connection)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/Location.aspx?id=42");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => connection));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddSingleton(new Clayzor.Lib.Web.DBSelect.Locations.LocationSelectDataSource(
            new DbManager("Server=locations", errors, () => new ScriptedConnection(new(), false))) { AllOpen = true });
    }

    /// <summary>R04/R05. Временный отказ сброса и потеря ответа после одной записи рабочего места.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task FailedResetAndLostAck(bool apply)
    {
        await using var ctx=new BunitContext();
        bool deny=false;
        using var connection=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            if (cmd.CommandText==SQLQueries.SELECT_WorkplaceAccess) return Script.Rows(Script.Row(("Value",1)));
            if (cmd.CommandText==SQLQueries.UPDATE_WorkplaceState) return Script.Scalar(1);
            if (cmd.CommandText==SQLQueries.SELECT_WorkplaceState)
                return deny?Script.Error(SqlExceptionFactory.Create(547,"read failed")):Script.Rows(Script.Row(("Value","<State><Employee>Иванов</Employee><PlaceType>1</PlaceType></State>")));
            return Employee();
        }};
        Configure(ctx,connection);
        var dialogs=ctx.Render<MudDialogProvider>();
        var page=ctx.Render<Workplace>();
        page.WaitForAssertion(()=>Assert.Contains("Иванов",page.Markup));
        var field=page.FindComponent<Clayzor.Lib.Web.Controls.Components.Select.ClaySelect<Clayzor.Lib.Entities.Inventory.LocationLookup,int?>>();
        await page.InvokeAsync(()=>field.Instance.ValueChanged.InvokeAsync(17));
        Task Click(string label)=>page.InvokeAsync(()=>page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==label).ClickAsync());
        deny=true;
        var pending=Click("Отмена");
        var dialog=dialogs.WaitForComponent<Clayzor.Lib.Web.Controls.Components.Form.ClayEditorCancelDialog>();
        await dialog.FindAll("button").Single(x=>x.TextContent.Contains("загрузить из БД")).ClickAsync();
        await pending;
        Assert.Equal(17,field.Instance.Value);
        deny=false;
        if (apply)
        {
            await Click("Применить");
            await Click("Отмена");
            Assert.Single(ctx.JSInterop.Invocations["window.close"]);
            Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
            Assert.Single(connection.CommandLog,x=>x==SQLQueries.UPDATE_WorkplaceState);
            return;
        }
        var lost=true;
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish",_=>lost).SetException(new JSException("lost ACK"));
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish",_=>!lost).SetResult(true);
        await Click("OK");
        page.WaitForAssertion(()=>Assert.Contains("Повторить возврат",page.Markup));
        lost=false;
        await Click("Повторить возврат");
        Assert.Equal(2,ctx.JSInterop.Invocations["clayDialogResult.finish"].Count);
        Assert.Single(connection.CommandLog,x=>x==SQLQueries.UPDATE_WorkplaceState);
    }

    /// <summary>R05. Ранее выбранное место скрывается до запроса состояния от другого оператора.</summary>
    [Theory,InlineData(false,5,false),InlineData(true,5,false),InlineData(false,0,false),InlineData(true,5,true)]
    public async Task WorkplaceOwnerReset(bool existing,int next,bool late)
    {
        await using var ctx=new BunitContext();
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int actor=4;
        using var db=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            if (cmd.CommandText==SQLQueries.SELECT_WorkplaceAccess) return Script.Rows(Script.Row(("Value",1)));
            if (cmd.CommandText==SQLQueries.SELECT_WorkplaceState)
                return actor!=4 ? Script.Error(SqlExceptionFactory.Create(547,"read failed")) :
                    Script.Rows(Script.Row(("Value",$"<State><Employee>Сотрудник-{cmd.Parameters["EmployeeId"].Value}</Employee><PlaceType>1</PlaceType></State>")));
            if(actor==4) return Employee();
            var response=actor==0?Script.Rows():Store146Screen.Employee(actor);
            return late ? new ScriptEntry{Rows=response.Rows,Started=started,Release=release,IgnoreCancellation=true}:response;
        }};
        Configure(ctx,db);
        var nav=(FakeNavigationManager)ctx.Services.GetRequiredService<NavigationManager>();
        if(existing)nav.NavigateTo("http://localhost/Location.aspx?id=42&IdLoc=11");
        var dialogs=ctx.Render<MudDialogProvider>();
        var page=ctx.Render<Workplace>();
        page.WaitForAssertion(()=>Assert.Contains("Сотрудник-42",page.Markup));
        var field=page.FindComponent<Clayzor.Lib.Web.Controls.Components.Select.ClaySelect<Clayzor.Lib.Entities.Inventory.LocationLookup,int?>>();
        await page.InvokeAsync(()=>field.Instance.ValueChanged.InvokeAsync(17));
        var count=db.CommandLog.Count(x=>x==SQLQueries.SELECT_WorkplaceAccess);
        actor=next;
        var pending=page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Отмена").ClickAsync();
        var dialog=dialogs.WaitForComponent<Clayzor.Lib.Web.Controls.Components.Form.ClayEditorCancelDialog>();
        await dialog.FindAll("button").Single(x=>x.TextContent.Contains("загрузить из БД")).ClickAsync();
        try
        {
            if(late)
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                actor=4;
                await page.InvokeAsync(()=>nav.NavigateTo("http://localhost/Location.aspx?id=43"));
                // DbManager сериализует чтения. Новый адрес уже принят, завершаем прежнее чтение.
                release.TrySetResult();
                page.WaitForAssertion(()=>Assert.Contains("Сотрудник-43",page.Markup));
            }
        }
        finally {release.TrySetResult();await pending.WaitAsync(TimeSpan.FromSeconds(5));}
        Assert.Equal(count+(late?1:0),db.CommandLog.Count(x=>x==SQLQueries.SELECT_WorkplaceAccess));
        Assert.DoesNotContain("Сотрудник-42",page.Markup);
        if(late)Assert.Contains("Сотрудник-43",page.Markup);
        else Assert.Empty(page.FindAll(".clay-select-input"));
        Assert.DoesNotContain(SQLQueries.UPDATE_WorkplaceState,db.CommandLog);
    }

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
}
