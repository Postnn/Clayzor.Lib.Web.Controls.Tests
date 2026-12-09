using ClosedXML.Excel;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Web.Controls.Themes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;
using MudBlazor;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.DynamicGrid;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет, что отказ подготовки печати остаётся в интерфейсе грида.</summary>
public sealed class ClayDynamicGridPrintNtfTests
{
    /// <summary>Отказ SQL не открывает печать, сбрасывает busy и объясняет причину.</summary>
    [Theory]
    [InlineData(53)]
    [InlineData(208)]
    public async Task PrintAll_ReadFailureDoesNotInvokeBrowserPrint(int sqlError)
    {
        var script = new Queue<ScriptEntry>([.. InitThroughCount(), Script.Rows(Script.Row(("cnt", 0))),
            Script.Rows(), Script.NonQuery()]);
        var error = new ClayErrorService();
        await using var context = CreateContext(error, script);
        _ = context.Render<MudDialogProvider>();
        var grid = Render(context);
        grid.WaitForAssertion(() => Assert.NotNull(grid.Instance.GetColumnMeta("ID")));
        var dialogAdded = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += reference =>
        {
            dialogAdded.TrySetResult(reference);
            return Task.CompletedTask;
        };
        var panel = context.Render<Clayzor.Lib.Web.Controls.Components.ClayErrorBar>();
        var query = (ClayDataQuery)typeof(ClayGrid<ClayDynamicRow>)
            .GetField("_lastQuery", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(grid.Instance)!;
        query.SearchText = "A%B";
        script.Enqueue(Script.Error(SqlExceptionFactory.Create(sqlError, "print query failed")));
        var operation = grid.InvokeAsync(() => (Task)typeof(ClayGrid<ClayDynamicRow>)
            .GetMethod("PrintAllInternal", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(grid.Instance, null)!);
        var dialog = await dialogAdded.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await grid.InvokeAsync(() => dialog.Close(DialogResult.Ok(false)));
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(script.Any());
        Assert.DoesNotContain("Подготовка печатной формы…", grid.Markup);
        Assert.DoesNotContain(context.JSInterop.Invocations, call => call.Identifier == "clayGridPrint.printHtml");
        Assert.True(error.HasOperationContext);
        Assert.Equal("print query failed", panel.Find(".clay-error-bar__message").TextContent);
        Assert.Contains("SELECT * FROM (SELECT ID FROM T)", Assert.Single(error.CommandTexts));
        panel.Find(".clay-error-details").Click();
        var details = panel.Find(".clay-error-details-wrapper").TextContent;
        Assert.Contains("LIKE @q ESCAPE", details);
        Assert.Contains(@"%A\%B%", details);
        Assert.Contains("SqlException", details);
    }

    /// <summary>Каждый режим печатает свою область, отмена не начинает подготовку.</summary>
    [Theory]
    [InlineData("PrintCurrentPageInternal", false, 41)]
    [InlineData("PrintAllInternal", false, 42)]
    [InlineData("PrintSelectedInternal", false, 43)]
    [InlineData("PrintAllInternal", true, 0)]
    public async Task Print_UsesRequestedRowsOrStopsAtCancellation(string method, bool cancel, int expectedId)
    {
        var script = new Queue<ScriptEntry>([.. InitThroughCount(), Script.Rows(Script.Row(("cnt", 1))),
            Script.Rows(Script.Row(("ID", 41))), Script.NonQuery()]);
        await using var context = CreateContext(new ClayErrorService(), script);
        _ = context.Render<MudDialogProvider>();
        var grid = Render(context);
        grid.WaitForAssertion(() => Assert.NotNull(grid.Instance.GetColumnMeta("ID")));
        var db = context.Services.GetRequiredService<ScriptedConnection>();
        var before = db.CommandLog.Count;
        var selectsRows = expectedId is 42 or 43;
        if (selectsRows)
        {
            var query = (ClayDataQuery)typeof(ClayGrid<ClayDynamicRow>)
                .GetField("_lastQuery", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(grid.Instance)!;
            query.SearchText = "A%B";
            script.Enqueue(Script.Rows(Script.Row(("ID", expectedId))));
        }
        if (expectedId == 43)
        {
            var selected = (HashSet<int>)typeof(ClayGrid<ClayDynamicRow>)
                .GetField("_selectedIds", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(grid.Instance)!;
            selected.Add(43);
        }

        var dialogAdded = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += reference =>
        {
            dialogAdded.TrySetResult(reference);
            return Task.CompletedTask;
        };
        var operation = grid.InvokeAsync(() => (Task)typeof(ClayGrid<ClayDynamicRow>)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(grid.Instance, null)!);
        var dialog = await dialogAdded.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await grid.InvokeAsync(() => dialog.Close(cancel ? DialogResult.Cancel() : DialogResult.Ok(false)));
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(before + (selectsRows ? 1 : 0), db.CommandLog.Count);
        if (selectsRows)
        {
            Assert.Contains("LIKE @q ESCAPE", db.CommandLog[^1]);
            Assert.Equal(@"%A\%B%", db.ParameterLog[^1]["q"]);
            if (expectedId == 43) Assert.Equal(43, db.ParameterLog[^1]["sid0"]);
        }
        var printCalls = await grid.InvokeAsync(() => context.JSInterop.Invocations["clayGridPrint.printHtml"].ToArray());
        if (cancel)
        {
            Assert.Empty(printCalls);
            return;
        }
        var html = Assert.IsType<string>(Assert.Single(printCalls).Arguments[0]);
        Assert.Contains($">{expectedId}</td>", html);
        if (selectsRows) Assert.DoesNotContain(">41</td>", html);
    }

    /// <summary>Оба режима грида передают живую тему в XLSX при каждом варианте выгрузки.</summary>
    [Theory]
    [InlineData(true, "ExcelCurrentPageInternal", 41)]
    [InlineData(true, "ExcelAllInternal", 42)]
    [InlineData(true, "ExcelSelectedInternal", 43)]
    [InlineData(false, "ExcelCurrentPageInternal", 41)]
    [InlineData(false, "ExcelAllInternal", 42)]
    [InlineData(false, "ExcelSelectedInternal", 43)]
    public async Task ExcelUsesActiveThemeAndPreservesRowSelection(bool dynamicGrid, string method, int expected)
    {
        var script = new Queue<ScriptEntry>(dynamicGrid
            ? [.. InitThroughCount(), Script.Rows(Script.Row(("cnt", 1))), Script.Rows(Script.Row(("ID", 41))), Script.NonQuery()]
            : []);
        await using var context = CreateContext(new ClayErrorService(), script);
        using var theme = new ClayThemeState(NullLogger<ClayThemeState>.Instance);
        context.Services.AddSingleton(theme);
        _ = context.Render<MudDialogProvider>();

        IRenderedComponent<IComponent> rendered;
        object instance;
        Type type;
        if (dynamicGrid)
        {
            var grid = Render(context);
            grid.WaitForAssertion(() => Assert.NotNull(grid.Instance.GetColumnMeta("ID")));
            rendered = grid;
            instance = grid.Instance;
            type = typeof(ClayGrid<ClayDynamicRow>);
        }
        else
        {
            var loader = context.Render<ExcelStaticLoader>();
            RenderFragment definitions = b =>
            {
                b.OpenComponent<ClayColumnDef>(0);
                b.AddAttribute(1, nameof(ClayColumnDef.ColumnId), 1);
                b.AddAttribute(2, nameof(ClayColumnDef.SqlName), "Id");
                b.AddAttribute(3, nameof(ClayColumnDef.DisplayName), "Код");
                b.CloseComponent();
            };
            RenderFragment columns = b =>
            {
                b.OpenComponent<ClayColumn<ExcelEntity>>(0);
                b.AddAttribute(1, nameof(ClayColumn<ExcelEntity>.ColumnId), 1);
                b.AddAttribute(2, nameof(ClayColumn<ExcelEntity>.TextSelector), (Func<ExcelEntity, string>)(item => item.Id.ToString()));
                b.CloseComponent();
            };
            var grid = context.Render<ClayGrid<ExcelEntity>>(p => p
                .Add(x => x.Options, new ClayGridOptions { Title = "Тест", SelectSql = "SELECT Id FROM Fixture", DefaultOrder = "Id" })
                .Add(x => x.DataLoader, loader.Instance)
                .Add(x => x.ColumnDefs, definitions)
                .Add(x => x.Columns, columns));
            loader.Instance.Attach(grid.Instance);
            grid.WaitForAssertion(() => Assert.Single(((IClayGrid)grid.Instance).GetVisibleColumns()));
            rendered = grid;
            instance = grid.Instance;
            type = typeof(ClayGrid<ExcelEntity>);
        }

        if (expected is 42 or 43) script.Enqueue(Script.Rows(Script.Row((dynamicGrid ? "ID" : "Id", expected))));
        if (expected == 43)
            ((HashSet<int>)type.GetField("_selectedIds", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(instance)!).Add(43);
        var opened = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += reference =>
        {
            opened.TrySetResult(reference);
            return Task.CompletedTask;
        };
        var export = rendered.InvokeAsync(() => (Task)type.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(instance, null)!);
        var dialog = await opened.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await theme.SelectAsync(ClayThemePreference.ModernLight);
        await rendered.InvokeAsync(() => dialog.Close(DialogResult.Ok(false)));
        await export.WaitAsync(TimeSpan.FromSeconds(6));

        var calls = await rendered.InvokeAsync(() => context.JSInterop.Invocations["clayGridExcel.downloadFile"].ToArray());
        var bytes = Convert.FromBase64String(Assert.IsType<string>(Assert.Single(calls).Arguments[1]));
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet(1);
        Assert.Equal(XLColor.FromHtml("#DDF2E9"), sheet.Cell(1, 1).Style.Fill.BackgroundColor);
        Assert.Equal(XLColor.FromHtml("#105A4B"), sheet.Cell(2, 1).Style.Font.FontColor);
        Assert.Equal(expected, sheet.Cell(3, 1).GetValue<int>());
        Assert.Equal(XLDataType.Number, sheet.Cell(3, 1).DataType);
        Assert.False(script.Any());
    }

    /// <summary>Минимальный статический загрузчик на реальной реализации Excel из ClayGridPageBase.</summary>
    public sealed class ExcelStaticLoader : ClayGridPageBase<ExcelEntity>
    {
        /// <summary>Привязывает текущую страницу к экземпляру тестового грида.</summary>
        public void Attach(IClayGrid grid)
        {
            Grid = grid;
            _rows = [new DetailRow<ExcelEntity> { Item = new ExcelEntity { Id = 41 } }];
        }
    }

    /// <summary>Числовая строка статического грида.</summary>
    public sealed class ExcelEntity : Entity
    {
        /// <inheritdoc />
        public override int Id { get; set; }
        /// <inheritdoc />
        protected override string SelectSql => "SELECT Id FROM Fixture";
        /// <inheritdoc />
        protected override string InsertSql => throw new NotSupportedException();
        /// <inheritdoc />
        protected override string UpdateSql => throw new NotSupportedException();
        /// <inheritdoc />
        protected override string DeleteSql => throw new NotSupportedException();
    }

    private static ScriptEntry[] InitThroughCount()
    {
        var s = new ClayGridSchemaMap().Settings;
        var c = new ClayGridSchemaMap().Columns;
        return [
            Script.Rows(Script.Row((s.GridId, 101), (s.Title, "Список"), (s.Sql, "SELECT ID FROM T"), (s.Id, "ID"))),
            Script.Rows(Script.Row(("Column1", 0))),
            Script.Rows(Script.Row((c.ColumnId, 1), (c.GridId, 101), (c.Column, "ID"), (c.Header, "Код"),
                (c.Order, 1), (c.Type, 2))),
            Script.Rows(),
            Script.Rows(),
        ];
    }

    private static IRenderedComponent<ClayGrid<ClayDynamicRow>> Render(BunitContext context) =>
        context.Render<ClayGrid<ClayDynamicRow>>(p => p.Add(c => c.Options,
            new ClayGridOptions { Dynamic = true, DynamicGridId = 101 }));

    private static BunitContext CreateContext(ClayErrorService error, Queue<ScriptEntry> script)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(error);
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton(Options.Create(new ClayGridDynamicSettings()));
        context.Services.AddSingleton(sp => new ClayFormWindowService(sp.GetRequiredService<IJSRuntime>()));
        var connection = new ScriptedConnection(script);
        context.Services.AddSingleton(connection);
        context.Services.AddSingleton(_ => new DbManager("Server=test", error, () => connection));
        return context;
    }
}
