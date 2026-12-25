using Bunit;
using Clayzor.Lib.DALC;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверка PE-028: отрендеренные направления и ссылка существующего ID.</summary>
public sealed class ReplacementHistoryR2Tests
{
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
        ctx.Services.AddSingleton(new DbManager("Server=fixture", null,
            () => new ScriptedConnection(new([Rows()]), false)));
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
