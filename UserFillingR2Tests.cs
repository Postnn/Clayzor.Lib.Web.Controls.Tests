using System.Data.Common;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Documents;
using Clayzor.Lib.Web.DBSelect.Employees;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки прямого получателя замещения и прежнего API чтения примечаний.</summary>
public sealed class UserFillingR2Tests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public UserFillingR2Tests() => DapperColumnMapper.Initialize();

    /// <summary>PE-028: прежний ReadAsync не возвращает Notes без права на замещаемого.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task Pe028PreviousReadApiRequiresReplacementAccess(int access, bool expectedFound)
    {
        using var connection = new ScriptedConnection(new(), false)
        {
            Respond = command => ReplacementResponse(command, access, requireActor: false)
        };
        using var db = new DbManager("Server=fixture", null, () => connection);
        var row = await EmployeeReplacement.ReadAsync(db, 1, null);
        Assert.Equal(expectedFound, row is not null);
        if (expectedFound) Assert.Equal("Маркер примечания", row!.Notes);
    }

    /// <summary>PE-028: прямые id/uid открываются только разрешённому профилю с подтверждённым actor.</summary>
    [Theory]
    [InlineData("id=1", 0, -1)]
    [InlineData("id=1", 1, 1)]
    [InlineData("uid=42", 0, -1)]
    [InlineData("uid=42", 1, 0)]
    public async Task Pe028DirectUserFillingHonoursActorAccess(string target, int access, int expectedId)
    {
        await using var ctx = new BunitContext();
        var connection = Configure(ctx, target, access);
        var page = ctx.Render<UserFilling>();
        if (expectedId >= 0)
        {
            page.WaitForAssertion(() => Assert.NotNull(Field<EmployeeReplacement?>(page, "_row")), TimeSpan.FromSeconds(10));
            var row = Field<EmployeeReplacement?>(page, "_row")!;
            Assert.Equal(expectedId, row.Id);
            Assert.Equal(42, row.EmployeeId);
            if (expectedId == 1) Assert.Contains("Маркер примечания", page.Markup);
            else Assert.DoesNotContain("Маркер примечания", page.Markup);
        }
        else
        {
            page.WaitForAssertion(() => Assert.NotNull(Field<string?>(page, "_message")), TimeSpan.FromSeconds(10));
            Assert.Null(Field<EmployeeReplacement?>(page, "_row"));
            Assert.Null(Field<EmployeeReplacement?>(page, "_original"));
            Assert.DoesNotContain("Маркер примечания", page.Markup);
        }
        Assert.Contains(connection.CommandLog, sql => sql == SQLQueries.SELECT_EmployeeReplacement);
    }

    /// <summary>R05. Отказ чтения во время сброса оставляет правку в исходном окне.</summary>
    [Fact]
    public async Task ResetFailureKeepsNotes()
    {
        await using var ctx=new BunitContext();
        var fail=false;
        var db=Configure(ctx,"id=1",1,()=>fail);
        var dialogs=ctx.Render<MudBlazor.MudDialogProvider>();
        var page=ctx.Render<UserFilling>();
        await page.WaitForElement("textarea").InputAsync("Поздняя правка");
        async Task Reset()
        {
            var pending=page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Отмена").ClickAsync();
            var dialog=dialogs.WaitForComponent<Clayzor.Lib.Web.Controls.Components.Form.ClayEditorCancelDialog>();
            await dialog.FindAll("button").Single(x=>x.TextContent.Contains("загрузить из БД")).ClickAsync();
            await pending;
        }
        fail=true;
        await Reset();
        Assert.Equal("Поздняя правка",Field<EmployeeReplacement?>(page,"_row")!.Notes);
        fail=false;
        await Reset();
        Assert.Equal("Маркер примечания",Field<EmployeeReplacement?>(page,"_row")!.Notes);
        Assert.Equal(0,db.CommittedTransactions);
    }

    /// <summary>R04. После Apply отмена закрывает замещение без отправки значения.</summary>
    [Fact]
    public async Task CancelAfterApplyHasNoResult()
    {
        await using var b=new BunitContext();
        var db=Configure(b,"id=1",1);
        var page=b.Render<UserFilling>();
        await page.WaitForElement("textarea").InputAsync("Правка");
        Task Click(string label)=>page.InvokeAsync(()=>page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==label).ClickAsync());
        await Click("Применить");
        Assert.Single(db.CommandLog,x=>x==SQLQueries.UPDATE_EmployeeReplacement);
        await Click("Отмена");
        Assert.Single(b.JSInterop.Invocations["window.close"]);
        Assert.Empty(b.JSInterop.Invocations["clayDialogResult.finish"]);
    }

    /// <summary>R05. Смена владельца исключает чтение старой записи и не затрагивает следующий адрес.</summary>
    [Theory, InlineData(false,5), InlineData(false,0), InlineData(true,5)]
    public async Task ReplacementOwnerReset(bool late,int next)
    {
        await using var b=new BunitContext();
        var dialogsReady=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operatorId=4;
        ScriptEntry Actor()
        {
            var id=operatorId;
            var reply=id==0 ? Script.Rows() : Store146Screen.Employee(id);
            if(!late || id!=5) return reply;
            return new ScriptEntry{Rows=reply.Rows,Started=dialogsReady,Release=release,IgnoreCancellation=true};
        }
        var db=Configure(b,"id=1",1,()=>operatorId!=4,Actor);
        var dialogs=b.Render<MudBlazor.MudDialogProvider>();
        var page=b.Render<UserFilling>();
        await page.WaitForElement("textarea").InputAsync("Правка оператора 4");
        var reads=db.CommandLog.Count(x=>x==SQLQueries.SELECT_EmployeeReplacement);
        operatorId=next;
        var pending=page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Отмена").ClickAsync();
        var dialog=dialogs.WaitForComponent<Clayzor.Lib.Web.Controls.Components.Form.ClayEditorCancelDialog>();
        await dialog.FindAll("button").Single(x=>x.TextContent.Contains("загрузить из БД")).ClickAsync();
        try
        {
            if(late)
            {
                await dialogsReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
                operatorId=4;
                var nav=(FakeNavigationManager)b.Services.GetRequiredService<NavigationManager>();
                await page.InvokeAsync(()=>nav.NavigateTo("http://localhost/userFilling.aspx?uid=42"));
                // DbManager сериализует чтения. Новый адрес уже принят, завершаем прежнее чтение.
                release.TrySetResult();
                page.WaitForAssertion(()=>Assert.Equal(0,Field<EmployeeReplacement?>(page,"_row")?.Id));
                await page.WaitForElement("textarea").InputAsync("Новая карточка");
            }
        }
        finally { release.TrySetResult(); await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
        Assert.Equal(reads+(late?1:0),db.CommandLog.Count(x=>x==SQLQueries.SELECT_EmployeeReplacement));
        Assert.DoesNotContain("Правка оператора 4",page.Markup);
        if(late) Assert.Equal("Новая карточка",Field<EmployeeReplacement?>(page,"_row")!.Notes);
        else { Assert.Null(Field<EmployeeReplacement?>(page,"_row")); Assert.Empty(page.FindAll("textarea")); }
        Assert.DoesNotContain(SQLQueries.UPDATE_EmployeeReplacement,db.CommandLog);
        Assert.DoesNotContain(SQLQueries.INSERT_EmployeeReplacement,db.CommandLog);
    }

    private static ScriptedConnection Configure(BunitContext ctx, string target, int access, Func<bool>? rejectRead=null, Func<ScriptEntry>? actor=null)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddClayEntityPresence();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new ClayDialogRegistry(TimeProvider.System));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo($"http://localhost/userFilling.aspx?{target}");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        var connection = new ScriptedConnection(new(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
                ? actor?.Invoke() ?? Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"),
                    ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)))
                : command.CommandText==SQLQueries.UPDATE_EmployeeReplacement ? Script.Scalar(1)
                : command.CommandText==SQLQueries.SELECT_EmployeeReplacement && rejectRead?.Invoke()==true
                    ? Script.Error(SqlExceptionFactory.Create(547,"read failed"))
                    : ReplacementResponse(command, access, requireActor: true)
        };
        var documents = new ScriptedConnection(new(), false){Respond=cmd=>cmd.CommandText==SQLQueries.SELECT_ReplacementDocument?Script.Rows(Script.Row(("Id",9))):Script.Rows()};
        var db = new DbManager("Server=fixture", null, () => connection);
        var documentDb = new DbManager("Server=documents", null, () => documents);
        ctx.Services.AddSingleton(db);
        ctx.Services.AddKeyedSingleton("DS_doc", documentDb);
        ctx.Services.AddSingleton(new EmployeeSelectDataSource(db));
        ctx.Services.AddSingleton(new DocumentSelectDataSource(documentDb));
        return connection;
    }

    private static ScriptEntry ReplacementResponse(DbCommand command, int access, bool requireActor)
    {
        if (command.CommandText != SQLQueries.SELECT_EmployeeReplacement) return Script.Rows();
        var sql = command.CommandText;
        var guarded = sql.Contains("actor.SID=SUSER_SID()", StringComparison.Ordinal) &&
            sql.Contains("fn_Подчинённые", StringComparison.Ordinal) &&
            sql.Contains("target.КодСотрудника=s.КодСотрудника", StringComparison.Ordinal);
        var id = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter =>
            parameter.ParameterName.TrimStart('@') == "Id").Value);
        if (!guarded) return Script.Rows(ReplacementRow(id));
        var actor = command.Parameters.Cast<DbParameter>().SingleOrDefault(parameter =>
            parameter.ParameterName.TrimStart('@') == "ActorId")?.Value;
        if (requireActor && Convert.ToInt32(actor ?? 0) != 4) return Script.Rows();
        return access == 1 ? Script.Rows(ReplacementRow(id)) : Script.Rows();
    }

    private static Dictionary<string, object?> ReplacementRow(int id) => Script.Row(("Id", id), ("EmployeeId", 42),
        ("EmployeeName", "Сотрудник 42"), ("PersonId", 7),
        ("StartDate", id == 0 ? (DateTime?)null : new DateTime(2026, 12, 25)),
        ("ReturnDate", id == 0 ? (DateTime?)null : new DateTime(2026, 12, 26)),
        ("DeputyId", id == 0 ? (int?)null : 7), ("DocumentId", id == 0 ? (int?)null : 9),
        ("Notes", id == 0 ? null : "Маркер примечания"),
        ("ChangedAt", id == 0 ? (DateTime?)null : new DateTime(2026, 12, 1)),
        ("ChangedBy", id == 0 ? (int?)null : 4), ("Editor", id == 0 ? null : "Оператор"));

    private static T Field<T>(IRenderedComponent<UserFilling> page, string name) =>
        (T)page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
}
