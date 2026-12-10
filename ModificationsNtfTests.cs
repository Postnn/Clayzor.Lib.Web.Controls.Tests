using System.Data;
using System.Reflection;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Employees;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components;
using Kesco.App.Web.Inventory.Components.Pages.Reports;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет пустой, частичный и не сформированный отчёт как разные состояния.</summary>
public sealed class ModificationsNtfTests
{
    /// <summary>Ошибка загрузки каталога не выдаётся за информационное уведомление.</summary>
    [Fact]
    public async Task InitialCatalogErrorCanBeRetried()
    {
        var script = new Queue<ScriptEntry>([Script.Error(new InvalidOperationException()), Catalog(("Оборудование", ValidSql))]);
        await using var context = CreateContext(script);
        var page = context.Render<Modifications>();
        var warning = page.WaitForComponent<MudAlert>();
        Assert.Equal(Severity.Error, warning.Instance.Severity);
        Assert.Contains("Не удалось загрузить список разделов", warning.Markup);

        await ClickAsync(page, "Перечитать разделы");

        Assert.False(Button(page, "Сформировать").HasAttribute("disabled"));
        Assert.DoesNotContain("Не удалось загрузить список разделов", page.Markup);
        Assert.Empty(script);
    }

    /// <summary>Пустой успешный раздел не смешивается со сбоем соседнего раздела.</summary>
    [Fact]
    public async Task PartialReportKeepsEmptySuccessfulSection()
    {
        var script = new Queue<ScriptEntry>([
            Catalog(("Оборудование", ValidSql), ("Сотрудники", null)),
            Catalog(("Оборудование", ValidSql), ("Сотрудники", null)), Schema(), EmptyPage()
        ]);
        await using var context = CreateContext(script);
        var page = await OpenReportAsync(context);

        Assert.Contains("Отчёт сформирован частично.", page.Markup);
        Assert.Contains("Ничего не найдено.", page.Markup);
        Assert.Contains("Не указан SQL раздела.", page.Markup);
        Assert.Empty(script);
    }

    /// <summary>Отказ всех разделов — общий Error, а не частичный успех и не пустой грид.</summary>
    [Fact]
    public async Task AllSectionsFailIsErrorNotPartialReport()
    {
        var script = new Queue<ScriptEntry>([Catalog(("Оборудование", null)), Catalog(("Оборудование", null))]);
        await using var context = CreateContext(script);
        var page = await OpenReportAsync(context);

        var error = page.FindComponents<MudAlert>().Single(alert => alert.Markup.Contains("ни одного выбранного раздела"));
        Assert.Equal(Severity.Error, error.Instance.Severity);
        Assert.DoesNotContain("Отчёт сформирован частично.", page.Markup);
        Assert.DoesNotContain("Ничего не найдено.", page.Markup);
        Assert.Contains("Не указан SQL раздела.", page.Markup);
    }

    /// <summary>Общий отказ повторного чтения оставляет последний экран явно помеченным.</summary>
    [Fact]
    public async Task FailedGenerationKeepsPreviousReportMarked()
    {
        var script = new Queue<ScriptEntry>([Catalog(("Оборудование", ValidSql)), Catalog(("Оборудование", ValidSql)),
            Schema(), EmptyPage(), Script.Error(new InvalidOperationException())]);
        await using var context = CreateContext(script);
        var page = await OpenReportAsync(context);

        await ClickAsync(page, "Сформировать");

        var error = page.FindComponents<MudAlert>().Single(alert => alert.Markup.Contains("Не удалось сформировать отчёт."));
        Assert.Equal(Severity.Error, error.Instance.Severity);
        Assert.Contains("Показан предыдущий результат отчёта.", page.Markup);
        Assert.Contains("Ничего не найдено.", page.Markup);
    }

    /// <summary>Явный отказ доступа к прежнему разделу скрывает его строки.</summary>
    [Fact]
    public async Task RevokedSectionReadHidesPreviouslyVisibleRows()
    {
        var catalog = Catalog(("Оборудование", ValidSql));
        var script = new Queue<ScriptEntry>([catalog, catalog, Schema(), DataPage(26, 1),
            catalog, Script.Error(new UnauthorizedAccessException())]);
        await using var context = CreateContext(script);
        var page = await OpenReportAsync(context);
        Assert.Single(page.FindAll("tbody tr"));

        await ClickAsync(page, "Далее");

        Assert.Contains("Нет доступа к данным раздела.", page.Markup);
        Assert.Empty(page.FindAll("tbody tr"));
        Assert.DoesNotContain("Повторить чтение раздела", page.Markup);
    }

    /// <summary>Отказ перелистывания оставляет страницу и даёт повторить ту же следующую.</summary>
    [Fact]
    public async Task FailedPageKeepsRowsAndRetryReadsSamePage()
    {
        var catalog = Catalog(("Оборудование", ValidSql));
        var script = new Queue<ScriptEntry>([catalog, catalog, Schema(), DataPage(26, 1),
            catalog, Schema(), Script.Error(new InvalidOperationException()), catalog, Schema(), DataPage(26, 26)]);
        await using var context = CreateContext(script);
        var page = await OpenReportAsync(context);
        Assert.Equal("1", page.Find("tbody tr td").TextContent.Trim());

        await ClickAsync(page, "Далее");
        Assert.Contains("Показана ранее загруженная страница.", page.Markup);
        Assert.Equal("1", page.Find("tbody tr td").TextContent.Trim());

        await ClickAsync(page, "Повторить чтение раздела");
        Assert.Equal("26", page.Find("tbody tr td").TextContent.Trim());
        Assert.DoesNotContain("Показана ранее загруженная страница.", page.Markup);
        Assert.Empty(script);
    }

    /// <summary>Отсутствие периода не выполняет запрос и не стирает последний результат.</summary>
    [Fact]
    public async Task MissingPeriodDoesNotDiscardPreviousReport()
    {
        var script = new Queue<ScriptEntry>([Catalog(("Оборудование", ValidSql)), Catalog(("Оборудование", ValidSql)), Schema(), EmptyPage()]);
        await using var context = CreateContext(script);
        var page = await OpenReportAsync(context);
        typeof(Modifications).GetField("_period", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(page.Instance, new ClayPeriod(ClayPeriodKind.Custom, null, null));
        await ClickAsync(page, "Сформировать");

        var notice = page.FindComponents<MudAlert>().Single(alert => alert.Markup.Contains("Не определен период."));
        Assert.Equal(Severity.Info, notice.Instance.Severity);
        Assert.Contains("Отчёт показан для предыдущих параметров.", page.Markup);
        Assert.Contains("Ничего не найдено.", page.Markup);
        Assert.Empty(script);
    }

    private const string ValidSql = "SELECT 1 AS Id, GETDATE() AS Изменено, 1 AS Изменил";

    private static ScriptEntry Catalog(params (string Name, string? Sql)[] sections)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Sql", typeof(string));
        table.Columns.Add("FormReference", typeof(string));
        for (var index = 0; index < sections.Length; index++)
            table.Rows.Add(index + 1, sections[index].Name, sections[index].Sql, "@URI_card");
        return new ScriptEntry { ReaderFactory = table.CreateDataReader };
    }

    private static DataTable Columns()
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Изменено", typeof(DateTime));
        table.Columns.Add("Изменил", typeof(int));
        return table;
    }

    private static ScriptEntry Schema() => new() { ReaderFactory = () => Columns().CreateDataReader() };

    private static ScriptEntry EmptyPage() => DataPage(0);

    private static ScriptEntry DataPage(long total, params int[] ids)
    {
        var count = new DataTable();
        count.Columns.Add("Total", typeof(long));
        count.Rows.Add(total);
        var rows = Columns();
        foreach (var id in ids) rows.Rows.Add(id, DBNull.Value, DBNull.Value);
        return new ScriptEntry { ReaderFactory = () => new DataTableReader([count, rows]) };
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<Modifications> page, string title) =>
        page.FindAll("button").Single(button => button.TextContent.Trim() == title);

    private static Task ClickAsync(IRenderedComponent<Modifications> page, string title) =>
        Button(page, title).ClickAsync(new MouseEventArgs());

    private static async Task<IRenderedComponent<Modifications>> OpenReportAsync(BunitContext context)
    {
        var page = context.Render<Modifications>();
        page.WaitForAssertion(() => Assert.False(Button(page, "Сформировать").HasAttribute("disabled")));
        await ClickAsync(page, "Сформировать");
        return page;
    }

    private static BunitContext CreateContext(Queue<ScriptEntry> script)
    {
        var context = new BunitContext();
        DapperColumnMapper.Initialize();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_card"] = "/Equipment/Card" }).Build());
        context.Services.AddSingleton<ClayErrorService>();
        context.Services.AddSingleton<ClayFormWindowService>();
        context.Services.AddScoped<EmployeeSelectDataSource>();
        context.Services.AddScoped<AuthenticationStateProvider, TestAuthenticationStateProvider>();
        context.Services.AddScoped(_ => new DbManager("Server=fixture", null, () => new ScriptedConnection(script)));
        context.ComponentFactories.AddStub<ClayInventoryMainMenu>();
        context.Render<MudPopoverProvider>();
        return context;
    }
}
