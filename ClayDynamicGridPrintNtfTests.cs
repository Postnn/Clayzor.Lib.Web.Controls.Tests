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
        var printCalls = context.JSInterop.Invocations.Where(call => call.Identifier == "clayGridPrint.printHtml");
        if (cancel)
        {
            Assert.Empty(printCalls);
            return;
        }
        var html = Assert.IsType<string>(Assert.Single(printCalls).Arguments[0]);
        Assert.Contains($">{expectedId}</td>", html);
        if (selectsRows) Assert.DoesNotContain(">41</td>", html);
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
