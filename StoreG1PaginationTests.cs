using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Search = Kesco.App.Web.Stores.Components.Pages.Search;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет штатную панель вместе со всей областью результатов Stores.</summary>
public sealed class StoreG1PaginationTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;
    Task IAsyncLifetime.DisposeAsync() => _ctx.DisposeAsync().AsTask();

    private readonly Queue<ScriptEntry> _responses = new();
    private readonly ScriptedConnection _db;
    private readonly IRenderedComponent<Search> _page;

    /// <summary>Интерактивная форма с изолированными источниками сотрудника и складов.</summary>
    public StoreG1PaginationTests()
    {
        DapperColumnMapper.Initialize();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddMudServices();
        _ctx.Services.AddMudExtensions();
        var errors = new ClayErrorService();
        _ctx.Services.AddSingleton(errors);
        _ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        _ctx.Services.AddSingleton(new ClayAppSettings());
        _ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        _ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        _db = new ScriptedConnection(_responses, false);
        var users = new ScriptedConnection(new([Script.Rows(Script.Row(("КодСотрудника", 3),
            ("Сотрудник", "Тестов Оператор"))), Script.Rows(), Script.Rows(), Script.Rows(Script.Row(("КодСотрудника",3))), Script.NonQuery()]), false);
        _ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => _db));
        _ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => users));
        _ctx.Services.AddScoped<StoreUserContext>();
        _ctx.Services.AddSingleton(new ClayFormWindowService(_ctx.JSInterop.JSRuntime));
        _ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        var nav = new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Search");
        _ctx.Services.AddSingleton<NavigationManager>(nav);
        _ctx.Renderer.SetRendererInfo(new RendererInfo("Server", true));
        _page = _ctx.Render<Search>();
        _page.WaitForElement(".clay-search-input input");
        Assert.DoesNotContain("Всего:", PanelText);
    }

    private string PanelText => _page.Find(".clay-search-panel").TextContent;
    private void Supply(int total, int start, int size) =>
        _responses.Enqueue(Script.Rows(Enumerable.Range(start, Math.Min(size, total - start + 1))
            .Select(i => Script.Row(("Id", i), ("Name", $"Склад-{i}!"), ("Iban", $"IBAN-{i}!"), ("Total", total))).ToArray()));

    private async Task SearchAgain(int total, int size)
    {
        Supply(total, 1, size);
        await _page.Find(".clay-search-entry button").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
    }

    private async Task Resize(int size)
    {
        Supply(51, 1, size);
        var input = _page.FindComponent<MudNumericField<int>>();
        await input.InvokeAsync(() => input.Instance.ValueChanged.InvokeAsync(size));
    }

    private void Check(int total, int size, int number, bool reordered = false)
    {
        var start = (number - 1) * size + 1;
        Assert.Equal((long)start, _db.ParameterLog.Last()["Start"]);
        Assert.Equal((long)number * size, _db.ParameterLog.Last()["Finish"]);
        var rows = _page.FindAll("#stores-search tbody tr");
        Assert.Equal(Math.Min(size, total - start + 1), rows.Count);
        if (reordered)
            Assert.Equal(["Тип склада", "Место хранения", "Отделение/Филиал", "IBAN", "Название", "Ресурс/Валюта", "Хранитель", "Распорядитель", "Подразделение распорядителя", "Примечание", "Начало действия", "Конец действия"], _page.FindAll("#stores-search thead [data-col-sql]")
                .Select(h => h.TextContent.Trim()));
        for (var i = 0; i < rows.Count; i++)
        {
            var cells = rows[i].QuerySelectorAll("td").Select(c => c.TextContent.Trim()).ToArray();
            Assert.Equal((start+i).ToString(), rows[i].QuerySelector("[data-store-id]")!.GetAttribute("data-store-id"));
            Assert.Equal($"IBAN-{start+i}!", cells[reordered ? 3 : 4]);
            Assert.Equal($"Склад-{start+i}!", cells[reordered ? 4 : 3]);
        }
        var pages = (total + size - 1) / size;
        var pager = _page.FindAll(".clay-grid-paginator");
        if (pages == 1 && total < 10) Assert.Empty(pager);
        else
        {
            Assert.Contains($"Стр. {number} из {pages}", Assert.Single(pager).TextContent);
            var buttons = _page.FindAll(".clay-grid-paginator button").TakeLast(4).ToArray();
            Assert.Equal([number == 1, number == 1, number == pages, number == pages],
                buttons.Select(b => b.HasAttribute("disabled")));
        }
        Assert.Equal(1, PanelText.Split("Всего:").Length - 1);
        Assert.Contains($"Всего: {total} записей", PanelText);
    }

    /// <summary>Один счётчик на обеих страницах, при сжатии выдачи и повторном расширении.</summary>
    [Fact]
    public async Task SingleTotalAcrossPages()
    {
        await SearchAgain(51,50);
        Check(51,50,1);
        await Resize(5);
        Check(51,5,1);
        await SearchAgain(8,5);
        Check(8,5,1);
        Supply(8,6,5);
        await _page.FindAll(".clay-grid-paginator button")[^2].ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Check(8,5,2);
        Supply(8,1,5);
        await _page.FindAll(".clay-grid-paginator button")[^3].ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Check(8,5,1);
        await SearchAgain(5,5);
        Check(5,5,1);
        await SearchAgain(8,5);
        Check(8,5,1);
    }

    /// <summary>На страницах из одной строки сохраняется соответствие заголовков и ячеек.</summary>
    [Fact]
    public async Task NineSingleRowsWithReorder()
    {
        await SearchAgain(51,50);
        var grid = _page.FindComponent<ClayGrid<StoreDirectoryRow>>();
        await grid.InvokeAsync(() => grid.Instance.OnColumnDrop("Iban","Name",true));
        await Resize(1);
        Check(51,1,1,true);
        await SearchAgain(9,1);
        Check(9,1,1,true);
        foreach (var (index, number) in new[] { (1,9), (3,8), (2,9), (4,1) })
        {
            Supply(9,number,1);
            await _page.FindAll(".clay-grid-paginator button")[^index].ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            Check(9,1,number,true);
        }
    }
}
