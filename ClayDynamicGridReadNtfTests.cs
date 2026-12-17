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
        if (confirm) Assert.Equal("delete rejected", error.ErrorMessage);
    }

    /// <summary>Диалог условий берёт исходный тип колонки из определения динамического грида.</summary>
    [Theory]
    [InlineData(ClayColumnKind.Number)]
    [InlineData(ClayColumnKind.Text)]
    [InlineData(ClayColumnKind.Date)]
    [InlineData(ClayColumnKind.Bool)]
    [InlineData(ClayColumnKind.DateTimeLocal)]
    [InlineData(ClayColumnKind.TimeLocal)]
    public async Task DynamicConditionDialogUsesRegisteredColumnType(ClayColumnKind kind)
    {
        var script = new Queue<ScriptEntry>([.. InitThroughCount(kind: kind), Script.Rows(Script.Row(("cnt", 0))),
            Script.Rows(), Script.NonQuery()]);
        await using var context = CreateContext(new ClayErrorService(), script);
        var dialogs = context.Render<MudDialogProvider>();
        var popovers = context.Render<MudPopoverProvider>();
        var grid = Render(context);
        grid.WaitForAssertion(() => Assert.NotNull(grid.Instance.GetColumnMeta("ID")));
        var reference = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += dialog =>
        {
            reference.TrySetResult(dialog);
            return Task.CompletedTask;
        };

        var show = grid.InvokeAsync(() => ((IClayGrid)grid.Instance).AddFilterAsync("ID"));
        var shown = await reference.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            var dialog = dialogs.FindComponent<ClayColumnFilterDialog>();
            Assert.NotNull(dialogs.Find(".mud-dialog").QuerySelector(".clay-column-filter-fields"));
            Assert.StartsWith("Показать только те строки", dialog.Find(".clay-column-filter-fields > [data-clay-edit-scope] > .mud-typography-body2:first-child").TextContent.Trim());
            var editor = dialog.FindComponent<Clayzor.Lib.Web.Controls.Components.Filter.ClayFilterValueEditor>();
            Assert.Same(grid.Instance.GetColumnMeta("ID")!.Type, editor.Instance.Type);
            switch (kind)
            {
                case ClayColumnKind.Number:
                    Assert.NotNull(editor.FindComponent<MudNumericField<int?>>());
                    break;
                case ClayColumnKind.Date:
                    Assert.NotNull(editor.FindComponent<MudDatePicker>());
                    break;
                case ClayColumnKind.Bool:
                    Assert.NotNull(editor.FindComponent<MudSelect<bool?>>());
                    break;
            }
            var select = dialog.FindComponent<MudSelect<ColumnFilterOperator>>();
            await select.InvokeAsync(() => select.Instance.OpenMenu());
            var menu = popovers.Find(".clay-filter-operator-popover");
            Assert.Equal(kind == ClayColumnKind.Text, menu.TextContent.Contains("содержит", StringComparison.OrdinalIgnoreCase));
            await select.InvokeAsync(() => select.Instance.CloseMenu());
            await dialog.InvokeAsync(() => dialog.FindAll("button")
                .Single(button => button.TextContent.Contains("добавить условие", StringComparison.Ordinal))
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
            dialog.WaitForAssertion(() =>
            {
                var logicalOperators = dialog.FindAll(".clay-column-filter-logic__choice");
                Assert.Equal(new[] { "И", "ИЛИ" }, logicalOperators.Select(x => x.TextContent.Trim()));
                Assert.Equal(new[] { "true", "false" }, logicalOperators.Select(x => x.GetAttribute("aria-pressed")));
            });
            await dialog.InvokeAsync(() => dialog.FindAll(".clay-column-filter-logic__choice")[1]
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
            dialog.WaitForAssertion(() => Assert.Equal(new[] { "false", "true" },
                dialog.FindAll(".clay-column-filter-logic__choice").Select(x => x.GetAttribute("aria-pressed"))));
            Assert.NotNull(dialog.Find(".clay-column-filter-logic__remove[aria-label='Удалить второе условие']"));

            var valueSelectors = kind switch
            {
                ClayColumnKind.Number => ".clay-filter-value--number",
                ClayColumnKind.Date or ClayColumnKind.DateTimeLocal or ClayColumnKind.TimeLocal => ".clay-filter-value--date",
                ClayColumnKind.Bool => ".clay-filter-value--boolean",
                _ => null,
            };
            if (valueSelectors is not null)
                Assert.Equal(2, dialog.FindAll(valueSelectors).Count);
            else
                Assert.Empty(dialog.FindAll("[class*='clay-filter-value--']"));

            if (kind == ClayColumnKind.Date)
            {
                var pickers = dialog.FindComponents<MudDatePicker>();
                Assert.Equal(2, pickers.Count);
                for (var index = 0; index < pickers.Count; index++)
                {
                    var day = 9 + index;
                    var picker = pickers[index];
                    await picker.InvokeAsync(picker.Instance.OpenAsync);
                    var button = popovers.FindAll(".mud-popover-open .mud-day:not(.mud-adjacent-month)")
                        .Single(element => element.TextContent.Trim() == day.ToString());
                    button.Click();
                    picker.WaitForAssertion(() => Assert.Equal(day, picker.Instance.Date?.Day));
                    popovers.WaitForAssertion(() => Assert.Empty(popovers.FindAll(".mud-popover-open .mud-day")));
                }
                Assert.Equal(9, pickers[0].Instance.Date?.Day);
                Assert.Equal(10, pickers[1].Instance.Date?.Day);
                var apply = () => dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Применить");
                Assert.False(apply().HasAttribute("disabled"));

                pickers[1].Find("input").Change("31.02.2026");
                pickers[1].WaitForAssertion(() => Assert.Contains("31.02.2026", pickers[1].Markup));
                dialog.WaitForAssertion(() => Assert.True(apply().HasAttribute("disabled")));
                Assert.Equal(9, pickers[0].Instance.Date?.Day);

                pickers[1].Find("input").Change("091126");
                pickers[1].WaitForAssertion(() => Assert.Equal(new DateTime(2026, 11, 9), pickers[1].Instance.Date));
                dialog.WaitForAssertion(() => Assert.False(apply().HasAttribute("disabled")));
            }
        }
        finally
        {
            await grid.InvokeAsync(() => shown.Close(DialogResult.Cancel()));
            await show.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Меню из фильтра по значениям тоже использует операторы типа колонки и общие стили плотности.</summary>
    [Fact]
    public async Task DynamicValueFilterHasNumericConditionMenu()
    {
        const string popoverClass = "clay-filter-operator-popover";
        var script = new Queue<ScriptEntry>([.. InitThroughCount(kind: ClayColumnKind.Number),
            Script.Rows(Script.Row(("cnt", 0))), Script.Rows(), Script.NonQuery()]);
        await using var context = CreateContext(new ClayErrorService(), script);
        var dialogs = context.Render<MudDialogProvider>();
        var popovers = context.Render<MudPopoverProvider>();
        var grid = Render(context);
        grid.WaitForAssertion(() => Assert.NotNull(grid.Instance.GetColumnMeta("ID")));
        script.Enqueue(Script.Rows(Script.Row(("cnt", 1))));
        script.Enqueue(Script.Rows(Script.Row(("blank", 0))));
        script.Enqueue(Script.Rows(Script.Row(("v", 42))));
        var reference = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += dialog =>
        {
            reference.TrySetResult(dialog);
            return Task.CompletedTask;
        };

        // Dynamic grids leave value filtering off until enabled in the column settings.
        var disabled = (HashSet<string>)typeof(ClayGrid<ClayDynamicRow>)
            .GetField("_valueFilterDisabledColumns", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(grid.Instance)!;
        Assert.True(disabled.Remove("ID"));
        Assert.True(((IClayGrid)grid.Instance).IsValueFilterAvailable("ID"));
        var show = grid.InvokeAsync(() => ((IClayGrid)grid.Instance).OpenValueFilterDialog("ID"));
        var shown = await reference.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            var dialog = dialogs.FindComponent<ClayColumnValueFilterDialog>();
            Assert.Contains("Числовые фильтры", dialog.Markup);
            Assert.Same(grid.Instance.GetColumnMeta("ID")!.Type, dialog.Instance.ColumnDescriptor);
            var menu = dialog.FindComponent<MudMenu>();
            await menu.InvokeAsync(() => menu.Instance.OpenMenuAsync(new EventArgs(), false));
            var popover = popovers.Find($".{popoverClass}");
            Assert.NotEmpty(popover.QuerySelectorAll(".mud-menu-item"));
            Assert.DoesNotContain("содержит", popover.TextContent, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await grid.InvokeAsync(() => shown.Close(DialogResult.Cancel()));
            await show.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Плотность списка берётся из корневых токенов, а не из размеров, заданных в диалоге.</summary>
    [Fact]
    public void FilterPopoverUsesSharedDensityTokens()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Clayzor.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var css = File.ReadAllText(Path.Combine(root.FullName, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "css", "clay.css"));
        var selector = ":is(.clay-filter-operator-popover, .clay-filter-value-popover) :is(.mud-list-item, .mud-menu-item) {";
        var start = css.IndexOf(selector, StringComparison.Ordinal);
        Assert.True(start >= 0);
        var style = css[(start + selector.Length)..].Split('}', 2)[0];
        Assert.Contains("min-height: var(--clay-control-height);", style);
        Assert.Contains("font-size: var(--clay-font-size);", style);
    }

    /// <summary>Сужает рамку диалога в обеих компактных плотностях, не меняя обычную.</summary>
    [Fact]
    public void ColumnFilterFrameHasWidthLimitsOnlyInCompactModes()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Clayzor.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var css = File.ReadAllText(Path.Combine(root.FullName, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "css", "clay.css"));
        Assert.Matches(@":root\[data-density=""compact""\]\s*\{\s*--clay-column-filter-width: 380px;", css);
        Assert.Matches(@":root\[data-density=""extra-compact""\]\s*\{\s*--clay-column-filter-width: 340px;", css);
        const string selector = ":root:is([data-density=\"compact\"], [data-density=\"extra-compact\"]) .mud-dialog:has(.clay-column-filter-fields) {";
        var start = css.IndexOf(selector, StringComparison.Ordinal);
        Assert.True(start >= 0);
        var rule = css[(start + selector.Length)..].Split('}', 2)[0];
        Assert.Contains("max-inline-size: min(var(--clay-column-filter-width), calc(100vw - 24px));", rule);
        const string extraCompactIntro = ":root[data-density=\"extra-compact\"] .clay-column-filter-fields > [data-clay-edit-scope] > .mud-typography-body2:first-child {";
        var intro = css.IndexOf(extraCompactIntro, StringComparison.Ordinal);
        Assert.True(intro >= 0);
        Assert.Contains("margin-block-end: 8px;", css[(intro + extraCompactIntro.Length)..].Split('}', 2)[0]);
    }

    /// <summary>Добавление, редактирование и удаление остаются в закреплённой колонке динамического грида.</summary>
    [Fact]
    public async Task DynamicServiceColumnPinsHeaderAndBothRowActions()
    {
        var script = new Queue<ScriptEntry>([.. InitThroughCount(allowDelete: true, allowEdit: true),
            Script.Rows(Script.Row(("cnt", 1))), Script.Rows(Script.Row(("ID", 42))), Script.NonQuery()]);
        await using var context = CreateContext(new ClayErrorService(), script);
        var grid = Render(context);
        grid.WaitForAssertion(() =>
        {
            var header = grid.Find("th.clay-grid-service-header.sticky-left");
            var cell = grid.Find("td.clay-grid-service-cell.sticky-left");
            Assert.Contains("width:56px", header.GetAttribute("style"));
            Assert.Contains("width:56px", cell.GetAttribute("style"));
            Assert.Single(header.QuerySelectorAll(".clay-grid-service-add"));
            Assert.Equal(["Редактировать", "Удалить"],
                cell.QuerySelectorAll("button").Select(button => button.GetAttribute("aria-label")));
        });
    }

    private static ScriptEntry[] InitThroughCount(bool allowDelete = false, ClayColumnKind kind = ClayColumnKind.Text, bool allowEdit = false)
    {
        var s = new ClayGridSchemaMap().Settings;
        var c = new ClayGridSchemaMap().Columns;
        return [
            Script.Rows(Script.Row((s.GridId, 101), (s.Title, "Список"), (s.Sql, "SELECT ID FROM T"), (s.Id, "ID"), (s.EditForm, allowEdit ? "/Equipment/EquipmentForm?id={id}" : null), (s.NewForm, allowEdit ? "/Equipment/EquipmentIns" : null), (s.SqlDelete, allowDelete ? "DELETE FROM T WHERE ID = @id" : null))),
            Script.Rows(Script.Row(("Column1", 0))),
            Script.Rows(Script.Row((c.ColumnId, 1), (c.GridId, 101), (c.Column, "ID"), (c.Header, "Код"),
                (c.Order, 1), (c.Type, (int)kind))),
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
