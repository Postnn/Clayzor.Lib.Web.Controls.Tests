using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки PE-026 и PE-028 на реально подключённых командах Users.</summary>
public sealed class UsersAccessR2Tests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public UsersAccessR2Tests() => DapperColumnMapper.Initialize();

    /// <summary>PE-026: один сотрудник получает разные команды по фактическим полномочиям актора.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public async Task Pe026EmployeeCommandsFollowActorPermissions(int access, bool visible)
    {
        await using var ctx = new BunitContext();
        Configure(ctx, 42, access, out var db);
        var page = ctx.Render<EmployeeDetails>();
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 42", page.Markup), TimeSpan.FromSeconds(10));
        Assert.Equal(visible, page.Markup.Contains("Location.aspx?id=42", StringComparison.Ordinal));
        Assert.Equal(visible, page.Markup.Contains("replacements.aspx?id=42", StringComparison.Ordinal));
        Assert.Contains("Dossier.aspx?id=7", page.Markup);
        Assert.DoesNotContain(SQLQueries.SP_PersonInfoEmployeeContacts, db.CommandLog);
        Assert.DoesNotContain("ifrUser", page.Markup);
        Assert.DoesNotContain("UserProxy", page.Markup);
    }

    /// <summary>PE-028: разрешённая история показывает существующий id и новый uid с примечанием.</summary>
    [Fact]
    public async Task Pe028AllowedHistoryHasExistingAndNewTransitions()
    {
        await using var ctx = new BunitContext();
        Configure(ctx, 42, 1, out _);
        var page = ctx.Render<ReplacementHistory>();
        page.WaitForAssertion(() => Assert.Contains("Конфиденциальное примечание", page.Markup), TimeSpan.FromSeconds(10));
        Assert.Contains("userFilling.aspx?id=1", page.Markup);
        Assert.Contains("userFilling.aspx?uid=42", page.Markup);
    }

    /// <summary>PE-028: прямой вход без права не читает чужую историю и не предлагает новый uid.</summary>
    [Fact]
    public async Task Pe028DeniedHistoryDoesNotReadNotes()
    {
        await using var ctx = new BunitContext();
        Configure(ctx, 42, 0, out var connection);
        var page = ctx.Render<ReplacementHistory>();
        page.WaitForAssertion(() => Assert.Contains("недоступ", page.Markup, StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(10));
        Assert.DoesNotContain("Конфиденциальное примечание", page.Markup);
        Assert.DoesNotContain("userFilling.aspx?uid=42", page.Markup);
        Assert.DoesNotContain(connection.CommandLog, sql => sql == SQLQueries.SELECT_EmployeeReplacementHistory);
    }

    /// <summary>PE-028: прежний публичный ReadAsync также ограничен действующими правами SQL.</summary>
    [Fact]
    public async Task Pe028PreviousReadApiCannotExposeForeignNotes()
    {
        using var connection = new ScriptedConnection(new(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_EmployeeReplacementHistory
                ? command.CommandText.Contains("fn_Подчинённые", StringComparison.Ordinal) &&
                  command.CommandText.Contains("SUSER_SID()", StringComparison.Ordinal)
                    ? Script.Rows()
                    : Script.Rows(HistoryRow())
                : Script.Rows()
        };
        using var db = new DbManager("Server=fixture", null, () => connection);
        var rows = await EmployeeReplacementHistory.ReadAsync(db, 42);
        Assert.Empty(rows);
    }

    private static void Configure(BunitContext ctx, int employeeId, int access, out ScriptedConnection connection)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo($"http://localhost/user?id={employeeId}");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_person_form"] = "Dossier.aspx" }).Build());
        var scripted = new ScriptedConnection(new(), false)
        {
            Respond = command =>
            {
                if (command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
                    return Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"),
                        ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
                if (command.CommandText == SQLQueries.SELECT_СотрудникПоИдентификатору)
                    return Script.Rows(Script.Row(("КодСотрудника", employeeId), ("Сотрудник", $"Сотрудник {employeeId}"),
                        ("Employee", "Employee"), ("Состояние", 0), ("КодЛица", 7), ("КодОбщегоСотрудника", null),
                        ("КодЛицаЗаказчика", 1), ("Организация", "Организация")));
                if (command.CommandText == SQLQueries.SELECT_WorkplaceAccess || command.CommandText.Contains("CanAccess", StringComparison.Ordinal))
                    return Script.Rows(Script.Row(("Value", access)));
                if (command.CommandText == SQLQueries.SELECT_EmployeeReplacementHistory) return Script.Rows(HistoryRow());
                return Script.Rows();
            }
        };
        connection = scripted;
        ctx.Services.AddSingleton(new DbManager("Server=fixture", null, () => scripted));
    }

    private static Dictionary<string, object?> HistoryRow() => Script.Row(("Id", 1), ("EmployeeId", 42),
        ("EmployeeName", "Сотрудник 42"), ("DeputyId", 7), ("DeputyName", "Сотрудник 7"),
        ("StartDate", new DateTime(2026, 12, 25)), ("ReturnDate", new DateTime(2026, 12, 26)),
        ("Notes", "Конфиденциальное примечание"), ("ChangedAt", new DateTime(2026, 12, 1)));
}
