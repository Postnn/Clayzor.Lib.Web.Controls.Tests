using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P21: пары ответственных, Users, Личное и свежие права.</summary>
public sealed class PersonResponsibleP21Tests
{
    /// <summary>Инициализирует сопоставление русских имён колонок.</summary>
    public PersonResponsibleP21Tests() => DapperColumnMapper.Initialize();

    /// <summary>Неизменённая пара и её Личное не пересоздаются; повтор без DML.</summary>
    [Fact]
    public async Task MergePreservesUnchangedPairsAndIsIdempotent()
    {
        var connection = new ScriptedConnection(new([
            Current((4, true), (5, false)), Access(2), Allowed(5, 8), Write(), Write(),
            Current((4, true), (5, false)), Access(2), Allowed(4, 5)
        ]), false) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        Assert.Equal(ResponsibleWriteStatus.Saved, await ResponsibleEmployeeWriteData.MergeAsync(db, new(7, 4, [4, 5], [5, 8])));
        Assert.Equal(ResponsibleWriteStatus.NoChanges, await ResponsibleEmployeeWriteData.MergeAsync(db, new(7, 4, [4, 5], [4, 5])));
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.DELETE_ResponsibleEmployee));
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.INSERT_ResponsibleEmployee));
        Assert.DoesNotContain(SQLQueries.UPDATE_ResponsiblePersonal, connection.CommandLog);
    }

    /// <summary>Несуществующий ID, конфликт состава и сбой записи не оставляют частичных изменений.</summary>
    [Fact]
    public async Task MergeRejectsUnknownConflictAndRollsBackFailure()
    {
        var unknownConnection = new ScriptedConnection(new([Current((4, true)), Access(2), Script.Rows()]), false) { AllowTransactions = true };
        using var unknownDb = new DbManager("Server=fixture", null, () => unknownConnection);
        Assert.Equal(ResponsibleWriteStatus.Denied, await ResponsibleEmployeeWriteData.MergeAsync(unknownDb, new(7, 4, [4], [999])));
        Assert.Empty(unknownConnection.CommandLog.Where(sql => sql.StartsWith("INSERT") || sql.StartsWith("DELETE")));

        var conflictConnection = new ScriptedConnection(new([Current((4, true)), Access(2)]), false) { AllowTransactions = true };
        using var conflictDb = new DbManager("Server=fixture", null, () => conflictConnection);
        Assert.Equal(ResponsibleWriteStatus.Conflict, await ResponsibleEmployeeWriteData.MergeAsync(conflictDb, new(7, 4, [9], [])));
        Assert.Equal(1, conflictConnection.RolledBackTransactions);

        var failureConnection = new ScriptedConnection(new([Current((4, true)), Access(2), Allowed(8),
            new ScriptEntry { Exception = SqlExceptionFactory.Create(50000, "insert") }]), false) { AllowTransactions = true };
        using var failureDb = new DbManager("Server=fixture", null, () => failureConnection);
        await Assert.ThrowsAsync<SqlException>(() => ResponsibleEmployeeWriteData.MergeAsync(failureDb, new(7, 4, [4], [8])));
        Assert.Equal(0, failureConnection.CommittedTransactions);
        Assert.Equal(1, failureConnection.RolledBackTransactions);
    }

    /// <summary>Неверный элемент/дубликат не меняют БД; подтверждённая очистка вызывает один Merge и полный refresh.</summary>
    [Fact]
    public async Task ResponsibleReturnValidatesWholeArrayAndMergesOnce()
    {
        await using var ctx = Render(out var page, out var connection, out var provider,
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 1)),
            Script.Rows(), Current((4, false)), Access(2), Write(),
            Access(7, 2), Script.Rows(Section(12)), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 4", page.Markup));
        var before = connection.CommandLog.Count;
        var version = ResponsibleVersion(page);
        Assert.Equal(ClaySelectReturnDecision.Rejected, await Apply(page, [4],
            "[{\"value\":4},{\"value\":0},{\"value\":8}]"));
        Assert.Equal(ClaySelectReturnDecision.Rejected, await Apply(page, [4],
            "[{\"value\":4},{\"value\":4}]"));
        Assert.Equal(before, connection.CommandLog.Count);

        var clearing = await StartApply(page, [4], "[]", version);
        provider.WaitForElement(".mud-dialog");
        Assert.Contains("Будут сняты: 4", provider.Markup);
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Подтвердить изменение")).ClickAsync();
        Assert.Equal(ClaySelectReturnDecision.Accepted, await clearing);
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-section-id='12']")));
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.DELETE_ResponsibleEmployee));
        var after = connection.CommandLog.Count;
        Assert.Equal(ClaySelectReturnDecision.Stale, await Apply(page, [4], "[]", version));
        Assert.Equal(after, connection.CommandLog.Count);
    }

    /// <summary>Подтверждённая замена 8 на 9 удаляет и добавляет только разность, сохраняя Личное у 4.</summary>
    [Fact]
    public async Task ConfirmedReplacementWritesOnlyExactDifference()
    {
        await using var ctx = Render(out var page, out var connection, out var provider,
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 0), Row(8, 12, 1)),
            Script.Rows(), Current((4, true), (8, false)), Access(2), Allowed(4, 9), Write(), Write(),
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 0), Row(9, 12, 1)));
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 8", page.Markup));
        var pending = await StartApply(page, [4, 8], "[{\"value\":4,\"label\":\"Сотрудник 4\"},{\"value\":9,\"label\":\"Сотрудник 9\"}]");
        provider.WaitForElement(".mud-dialog");
        Assert.Contains("Исходный набор: 4, 8", provider.Markup);
        Assert.Contains("Новый набор: 4, 9", provider.Markup);
        Assert.Contains("Будут сняты: 8", provider.Markup);
        Assert.Contains("Будут добавлены: 9", provider.Markup);
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Подтвердить изменение")).ClickAsync();
        Assert.Equal(ClaySelectReturnDecision.Accepted, await pending);
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 9", page.Markup));
        var delete = connection.CommandLog.FindIndex(sql => sql == SQLQueries.DELETE_ResponsibleEmployee);
        var insert = connection.CommandLog.FindIndex(sql => sql == SQLQueries.INSERT_ResponsibleEmployee);
        var allowed = connection.CommandLog.FindIndex(sql => sql.Contains("Инвентаризация.dbo.Сотрудники"));
        Assert.True(allowed >= 0);
        Assert.Contains("dbo.vwЛица", connection.CommandLog[allowed]);
        Assert.Equal(7, connection.ParameterLog[allowed]["PersonId"]);
        Assert.Equal(8, connection.ParameterLog[delete]["EmployeeId"]);
        Assert.Equal(9, connection.ParameterLog[insert]["EmployeeId"]);
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.DELETE_ResponsibleEmployee));
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.INSERT_ResponsibleEmployee));
        Assert.DoesNotContain(SQLQueries.UPDATE_ResponsiblePersonal, connection.CommandLog);
        Assert.Contains("Личное", page.Markup);
    }

    /// <summary>Смена лица во время подтверждения отзывает контекст и не выполняет запись.</summary>
    [Fact]
    public async Task PersonChangeDuringConfirmationCancelsWrite()
    {
        await using var ctx = Render(out var page, out var connection, out var provider,
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 0), Row(8, 12, 1)), Access(8, 0));
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 8", page.Markup));
        var pending = await StartApply(page, [4, 8], "[{\"value\":4,\"label\":\"Сотрудник 4\"}]");
        provider.WaitForElement(".mud-dialog");
        page.Render(parameters => parameters.Add(component => component.PersonId, 8));
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Подтвердить изменение")).ClickAsync();
        Assert.Equal(ClaySelectReturnDecision.Stale, await pending);
        Assert.Empty(connection.CommandLog.Where(sql => sql.StartsWith("INSERT") || sql.StartsWith("DELETE") || sql.StartsWith("UPDATE")));
    }

    /// <summary>Личное меняется только у выбранной пары и обновляет только её секцию.</summary>
    [Fact]
    public async Task PersonalFlagTargetsOnlySelectedPair()
    {
        await using var ctx = Render(out var page, out var connection, out _,
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 1), Row(5, 12, 1)),
            Script.Rows(), Access(2), Write(),
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 0), Row(5, 12, 1)));
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 4", page.Markup));
        await Invoke(page, "SetPersonalAsync", GetRow(page, 4));
        var index = connection.CommandLog.FindIndex(sql => sql == SQLQueries.UPDATE_ResponsiblePersonal);
        Assert.True(index >= 0);
        Assert.Equal(4, connection.ParameterLog[index]["EmployeeId"]);
        Assert.Equal(true, connection.ParameterLog[index]["Personal"]);
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.UPDATE_ResponsiblePersonal));
        page.WaitForAssertion(() => Assert.Contains("Личное", page.Markup));
    }

    /// <summary>После успешной записи сбой перечитывания предлагает только чтение без второго Merge.</summary>
    [Fact]
    public async Task SuccessfulWriteOffersReadRetryWithoutSecondMerge()
    {
        await using var ctx = Render(out var page, out var connection, out var provider,
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 0), Row(8, 12, 1)),
            Script.Rows(), Current((4, true), (8, false)), Access(2), Allowed(4), Write(),
            Script.Error(SqlExceptionFactory.Create(50000, "reload")),
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 0)));
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 8", page.Markup));
        var pending = await StartApply(page, [4, 8], "[{\"value\":4,\"label\":\"Сотрудник 4\"}]");
        provider.WaitForElement(".mud-dialog");
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Подтвердить изменение")).ClickAsync();
        Assert.Equal(ClaySelectReturnDecision.Accepted, await pending);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("button[aria-label='Повторить чтение']")));
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.DELETE_ResponsibleEmployee));
        await page.Find("button[aria-label='Повторить чтение']").ClickAsync();
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 4", page.Markup));
        Assert.DoesNotContain("Сотрудник 8", page.Markup);
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.DELETE_ResponsibleEmployee));
        Assert.Equal(1, connection.CommittedTransactions);
    }

    /// <summary>False и SqlException при смене Личное не дают успешного обновления и не повторяют команду.</summary>
    [Fact]
    public async Task PersonalFlagRejectionAndSqlFailureDoNotRefresh()
    {
        await using var rejectedCtx = Render(out var rejected, out var rejectedConnection, out _,
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 1)),
            Script.Rows(), Access(2), Script.NonQuery(0));
        rejected.WaitForAssertion(() => Assert.Contains("Сотрудник 4", rejected.Markup));
        await Invoke(rejected, "SetPersonalAsync", GetRow(rejected, 4));
        Assert.Equal(6, rejectedConnection.CommandLog.Count);
        Assert.Equal(1, rejectedConnection.CommandLog.Count(sql => sql == SQLQueries.UPDATE_ResponsiblePersonal));
        Assert.Equal(0, rejectedConnection.CommittedTransactions);

        await using var failedCtx = Render(out var failed, out var failedConnection, out _,
            Access(7, 2), Script.Rows(Section(12)), Script.Rows(Row(4, 12, 1)),
            Script.Rows(), Access(2), Script.Error(SqlExceptionFactory.Create(50000, "update")));
        failed.WaitForAssertion(() => Assert.Contains("Сотрудник 4", failed.Markup));
        await Invoke(failed, "SetPersonalAsync", GetRow(failed, 4));
        Assert.Equal(6, failedConnection.CommandLog.Count);
        Assert.Equal(1, failedConnection.RolledBackTransactions);
        Assert.Equal(0, failedConnection.CommittedTransactions);
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, out IRenderedComponent<MudDialogProvider> provider, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), true) { AllowTransactions = true };
        var scripted = connection;
        var errors = new ClayErrorService();
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => scripted));
        provider = ctx.Render<MudDialogProvider>();
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, 1)
            .Add(component => component.CurrentUser, new Employee { Id = 4, Language = "ru" })
            .Add(component => component.ShowMainMenu, false));
        return ctx;
    }

    private static async Task<ClaySelectReturnDecision> Apply(IRenderedComponent<PersonDossierSections> page,
        int[] expected, string json, long? version = null)
    {
        var method = page.Instance.GetType().GetMethod("ApplyResponsibleEmployeesAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return await page.InvokeAsync(async () => await (Task<ClaySelectReturnDecision>)method.Invoke(page.Instance,
            [12, expected, version ?? ResponsibleVersion(page), JsonDocument.Parse(json).RootElement.Clone(), CancellationToken.None])!);
    }

    private static async Task<Task<ClaySelectReturnDecision>> StartApply(IRenderedComponent<PersonDossierSections> page,
        int[] expected, string json, long? version = null)
    {
        var method = page.Instance.GetType().GetMethod("ApplyResponsibleEmployeesAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Task<ClaySelectReturnDecision>? pending = null;
        await page.InvokeAsync(() =>
        {
            pending = (Task<ClaySelectReturnDecision>)method.Invoke(page.Instance,
                [12, expected, version ?? ResponsibleVersion(page), JsonDocument.Parse(json).RootElement.Clone(), CancellationToken.None])!;
        });
        return pending!;
    }

    private static long ResponsibleVersion(IRenderedComponent<PersonDossierSections> page) =>
        (long)page.Instance.GetType().GetField("_responsibleVersion",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;

    private static async Task Invoke(IRenderedComponent<PersonDossierSections> page, string name, PersonDossierContextRow row)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, [StateData(page).Definition, row])!);
    }

    private static PersonDossierContextRow GetRow(IRenderedComponent<PersonDossierSections> page, int id) =>
        StateData(page).Rows.Single(row => row.Id == id);

    private static PersonDossierSectionData StateData(IRenderedComponent<PersonDossierSections> page)
    {
        var states = (System.Collections.IEnumerable)page.Instance.GetType().GetField("_states",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
        var state = states.Cast<object>().Single();
        return (PersonDossierSectionData)state.GetType().GetProperty("Data")!.GetValue(state)!;
    }

    private static ScriptEntry Access(int id, int level) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static ScriptEntry Access(int level) => Access(7, level);
    private static Dictionary<string, object?> Section(int id) => Script.Row(("Id", id), ("PersonType", 1),
        ("ViewName", "ResponsibleEmpls"), ("Caption", "Ответственные"), ("MinLevelChecked", 0), ("MinLevelNotChecked", 0));
    private static Dictionary<string, object?> Row(int id, int tab, int order) => Script.Row(("Код", id), ("Надпись", "Сотрудник"),
        ("Поле", $"Сотрудник {id}"), ("КодВкладки", tab), ("Порядок", order));
    private static ScriptEntry Current(params (int Id, bool Personal)[] rows) => Script.Rows(rows.Select(row =>
        Script.Row(("EmployeeId", row.Id), ("Personal", row.Personal))).ToArray());
    private static ScriptEntry Allowed(params int[] ids) => Script.Rows(ids.Select(id => Script.Row(("КодСотрудника", id))).ToArray());
    private static ScriptEntry Write() => new() { AffectedRows = 1 };
}
