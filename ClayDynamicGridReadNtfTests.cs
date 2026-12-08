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

/// <summary>Проверяет границу между успешным чтением и отказом чтения динамического грида.</summary>
public sealed class ClayDynamicGridReadNtfTests
{
    /// <summary>Посторонняя ошибка не подавляет сообщение об отсутствии определения грида.</summary>
    [Fact]
    public async Task MissingDefinition_IsNotMaskedByUnrelatedConnectivityFailure()
    {
        var error = new ClayErrorService();
        error.HandleSqlError(SqlExceptionFactory.Create(53, "unrelated"), "Server=test", "other request", []);
        await using var context = CreateContext(error, new Queue<ScriptEntry>([Script.Rows()]));
        var grid = Render(context);

        grid.WaitForAssertion(() => Assert.Contains("Грид не найден", grid.Find(".clay-grid-error-text").TextContent));
        Assert.DoesNotContain("unrelated", grid.Markup);
    }

    /// <summary>Сбой определения или подсчёта строк даёт сообщение о чтении и повтор.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectivityFailure_ProvidesReadErrorAndRetry(bool atCount)
    {
        var error = new ClayErrorService();
        var script = new Queue<ScriptEntry>(atCount ? InitThroughCount() : []);
        script.Enqueue(Script.Error(SqlExceptionFactory.Create(53, "read unavailable")));
        await using var context = CreateContext(error, script);
        var grid = Render(context);

        grid.WaitForAssertion(() => Assert.Contains("Не удалось загрузить данные запроса",
            grid.Find(".clay-grid-error-text").TextContent));
        Assert.Contains("Повторить", grid.Markup);
        Assert.DoesNotContain("Грид не найден", grid.Markup);
        Assert.DoesNotContain("read unavailable", grid.Find(".clay-grid-error-text").TextContent);
    }

    /// <summary>Устаревший идентификатор не изменяет текущую сортировку и не запускает SQL.</summary>
    [Fact]
    public async Task UnknownSortColumn_RejectsOperationBeforeReading()
    {
        var script = new Queue<ScriptEntry>([.. InitThroughCount(), Script.Rows(Script.Row(("cnt", 0))),
            Script.Rows(), Script.NonQuery()]);
        await using var context = CreateContext(new ClayErrorService(), script);
        var grid = Render(context);
        grid.WaitForAssertion(() => Assert.NotNull(grid.Instance.GetColumnMeta("ID")));
        script.Enqueue(Script.Rows(Script.Row(("cnt", 0))));
        script.Enqueue(Script.Rows());

        await grid.InvokeAsync(() => grid.Instance.ToggleSort("RemovedColumn"));

        Assert.Equal(2, script.Count);
        Assert.Contains(context.Services.GetRequiredService<ISnackbar>().ShownSnackbars,
            item => item.Severity == Severity.Error);
    }

    /// <summary>Отказ не удаляет строку. SQL-отказ после «Да» не запускает повтор или дочитывание.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DynamicDelete_HasLegacyConfirmationAndHandlesSqlError(bool confirm)
    {
        var script = new Queue<ScriptEntry>([.. InitThroughCount(true), Script.Rows(Script.Row(("cnt", 0))),
            Script.Rows(), Script.NonQuery()]);
        var error = new ClayErrorService();
        await using var context = CreateContext(error, script);
        var provider = context.Render<MudDialogProvider>();
        var grid = Render(context);
        grid.WaitForAssertion(() => Assert.NotNull(grid.Instance.GetColumnMeta("ID")));
        var dialogAdded = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += reference =>
        {
            dialogAdded.TrySetResult(reference);
            return Task.CompletedTask;
        };
        if (confirm) script.Enqueue(Script.Error(SqlExceptionFactory.Create(547, "delete rejected")));
        var pending = grid.InvokeAsync(() => (Task)typeof(ClayGrid<ClayDynamicRow>)
            .GetMethod("HandleDynamicDelete", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(grid.Instance, [Script.Row(("ID", 42))])!);
        var dialog = await dialogAdded.Task.WaitAsync(TimeSpan.FromSeconds(2));
        provider.WaitForAssertion(() => Assert.Contains("Вы уверены, что хотите удалить эту запись?", provider.Markup));
        var buttons = provider.FindAll("button").Select(button => button.TextContent.Trim()).ToArray();
        Assert.Contains("Да", buttons);
        Assert.Contains("Нет", buttons);
        await grid.InvokeAsync(() => dialog.Close(confirm ? DialogResult.Ok(true) : DialogResult.Cancel()));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(script.Any());
        Assert.Equal(confirm, error.HasOperationContext);
        if (confirm) Assert.Contains("Не удалось удалить запись", error.ErrorMessage);
    }

    private static ScriptEntry[] InitThroughCount(bool allowDelete = false)
    {
        var s = new ClayGridSchemaMap().Settings;
        var c = new ClayGridSchemaMap().Columns;
        return [
            Script.Rows(Script.Row((s.GridId, 101), (s.Title, "Список"), (s.Sql, "SELECT ID FROM T"), (s.Id, "ID"), (s.SqlDelete, allowDelete ? "DELETE FROM T WHERE ID = @id" : null))),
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
        context.Services.AddSingleton(_ => new DbManager("Server=test", error, () => connection));
        return context;
    }
}
