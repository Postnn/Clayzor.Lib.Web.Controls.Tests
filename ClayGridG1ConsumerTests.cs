using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Search = Kesco.App.Web.Users.Components.Pages.Search;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Локальная пагинация и вложенный список выбора на одной форме.</summary>
public sealed class ClayGridG1ConsumerTests
{
    /// <summary>Users переключает страницы из памяти, а список выбранных сотрудников остаётся без панели.</summary>
    [Fact]
    public async Task LocalPagesAndSelection()
    {
        static ScriptEntry Employees(int count) => Script.Rows(Enumerable.Range(1, count)
            .Select(i => Script.Row(("КодСотрудника", i), ("Сотрудник", $"Сотрудник-{i:00}"))).ToArray());
        var queue = new Queue<ScriptEntry>([
            Employees(11), Script.Rows(),
            Script.Rows(Script.Row(("Id", 1), ("Name", "Выбранный"))),
            Script.Rows(), Script.Rows()
        ]);
        var db = new ScriptedConnection(queue);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(new ClayAppSettings());
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => db));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        var configuration = new ConfigurationBuilder().Build();
        ctx.Services.AddSingleton<IConfiguration>(configuration);
        ctx.Services.AddClayTree(configuration);
        var nav = new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Search.aspx?return=2&requestId=12345678123456781234567812345678&returnOrigin=http://localhost&selectedid=1&search=Сотрудник");
        ctx.Services.AddSingleton<NavigationManager>(nav);
        var page = ctx.Render<Search>();
        page.WaitForAssertion(() =>
        {
            Assert.Empty(queue);
            Assert.Equal(11, page.FindAll("#users-search-grid tbody tr").Count);
            Assert.Single(page.FindAll("#users-selected-grid tbody tr"));
        });
        var field = page.FindComponent<MudNumericField<int>>();
        await field.InvokeAsync(() => field.Instance.ValueChanged.InvokeAsync(5));
        Assert.Equal(5, page.FindAll("#users-search-grid tbody tr").Count);
        queue.Enqueue(Employees(8));
        page.Find(".clay-search-entry button").Click();
        page.WaitForAssertion(() => Assert.Contains("Всего: 8", page.Find("#users-search-grid").TextContent));
        var commands = db.CommandLog.Count;
        page.FindAll("#users-search-grid .clay-grid-paginator button")[^2].Click();
        var rows = page.FindAll("#users-search-grid tbody tr");
        Assert.Equal(3, rows.Count);
        for (var i = 0; i < 3; i++) Assert.Contains($"Сотрудник-0{6+i}", rows[i].TextContent);
        page.FindAll("#users-search-grid .clay-grid-paginator button")[^3].Click();
        Assert.Equal(5, page.FindAll("#users-search-grid tbody tr").Count);
        Assert.Equal(commands, db.CommandLog.Count);
        Assert.Single(page.FindAll("#users-selected-grid tbody tr"));
        Assert.Empty(page.FindAll("#users-selected-grid .clay-grid-paginator"));
        Assert.DoesNotContain("Всего:", page.Find("#users-selected-grid").TextContent);
    }
}
