using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверка PE-028: отрендеренные направления и ссылка существующего ID.</summary>
public sealed class ReplacementHistoryR2Tests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public ReplacementHistoryR2Tests() => DapperColumnMapper.Initialize();

    /// <summary>У 42 сотрудник 7 виден в «Кто замещает», у 7 сотрудник 42 — в «Кого замещает».</summary>
    [Theory]
    [InlineData(42, "Кто замещает", "Сотрудник 7")]
    [InlineData(7, "Кого замещает", "Сотрудник 42")]
    public async Task RenderedHeadingsMatchBothDirections(int id, string heading, string person)
    {
        await using var context = new BunitContext();
        var page = Render(context, id);
        page.WaitForAssertion(() => Assert.True(page.Markup.Contains(person), page.Markup), TimeSpan.FromSeconds(10));
        var sections = page.FindAll("section");
        var target = sections.Single(section => section.TextContent.Contains(heading));
        Assert.Contains(person, target.TextContent);
        Assert.Contains("userFilling.aspx?id=1", target.InnerHtml);
        Assert.Contains("Нет записей", sections.Single(section => !ReferenceEquals(section, target)).TextContent);
        await Task.CompletedTask;
    }

    private static IRenderedComponent<ReplacementHistory> Render(BunitContext ctx, int id)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddSingleton(new DbManager("Server=fixture", null,
            () => new ScriptedConnection(new(), false)
            {
                Respond = command =>
                {
                    if (command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
                        return Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"),
                            ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
                    if (command.CommandText.Contains("CanAccess", StringComparison.Ordinal))
                        return Script.Rows(Script.Row(("Value", 1)));
                    return command.CommandText == SQLQueries.SELECT_EmployeeReplacementHistory
                        ? Rows() : Script.Rows();
                }
            }));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo($"http://localhost/replacements.aspx?id={id}");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        return ctx.Render<ReplacementHistory>();
    }

    private static ScriptEntry Rows() => Script.Rows(Script.Row(("Id", 1), ("EmployeeId", 42),
        ("EmployeeName", "Сотрудник 42"), ("DeputyId", 7), ("DeputyName", "Сотрудник 7"),
        ("StartDate", new DateTime(2026, 12, 25)), ("ReturnDate", new DateTime(2026, 12, 26)),
        ("Notes", "Без изменения"), ("ChangedAt", new DateTime(2026, 12, 1))));
}
