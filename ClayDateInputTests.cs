using System.Reflection;
using Bunit;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.ColumnTypes;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет сокращённый ввод и клавиатурный выбор даты без запуска браузера.</summary>
public sealed class ClayDateInputTests
{
    /// <summary>Формат, текущая дата и граница двузначного года определены явно.</summary>
    [Theory]
    [InlineData("9", 2026, 12, 9)]
    [InlineData("9/11", 2026, 11, 9)]
    [InlineData("9-11-26", 2026, 11, 9)]
    [InlineData("0911", 2026, 11, 9)]
    [InlineData("091126", 2026, 11, 9)]
    [InlineData("09112026", 2026, 11, 9)]
    [InlineData("2026-11-09", 2026, 11, 9)]
    [InlineData("29.2.2024", 2024, 2, 29)]
    [InlineData("01.01.00", 2000, 1, 1)]
    [InlineData("01.01.50", 2050, 1, 1)]
    [InlineData("01.01.51", 1951, 1, 1)]
    public void ParsesSupportedCalendarDates(string raw, int year, int month, int day)
    {
        Assert.True(ClayDateText.TryParse(raw, new DateTime(2026, 12, 8), out var date));
        Assert.Equal(new DateTime(year, month, day), date);
    }

    /// <summary>Недопустимый ввод отличается от очистки поля.</summary>
    [Theory]
    [InlineData("31.02.2026")]
    [InlineData("29.02.2026")]
    [InlineData("00.12.2026")]
    [InlineData("9/0")]
    [InlineData("abc")]
    [InlineData("2026-11-09x")]
    [InlineData("2026-11-09-10")]
    public void RejectsInvalidDates(string raw)
    {
        Assert.False(ClayDateText.TryParse(raw, new DateTime(2026, 12, 8), out var date));
        Assert.Null(date);
        Assert.True(ClayDateText.TryParse(" ", new DateTime(2026, 12, 8), out date));
        Assert.Null(date);
    }

    /// <summary>Невозможная дата остаётся видимой, затем правильная дата форматируется и принимается.</summary>
    [Fact]
    public async Task EditableCalendarKeepsInvalidTextAndCommittedDate()
    {
        await using var context = CreateContext();
        _ = context.Render<MudPopoverProvider>();
        var original = new DateTime(2026, 11, 8);
        var picker = context.Render<ClayConfirmedDateInput>(p => p
            .Add(x => x.Editable, true)
            .Add(x => x.DateFormat, "dd.MM.yyyy")
            .Add(x => x.Date, original)
            .Add(x => x.MaxDate, new DateTime(2026, 12, 31)));

        picker.Find("input").Change("31.02.2026");
        Assert.Equal(original, picker.Instance.Date);
        Assert.Equal("31.02.2026", picker.Find("input").GetAttribute("value"));
        Assert.Contains("Некорректная дата", picker.Markup);

        picker.Find("input").Change("01012027");
        Assert.Equal(original, picker.Instance.Date);
        Assert.Contains("вне допустимого диапазона", picker.Markup);

        picker.Find("input").Change("091126");
        Assert.Equal(new DateTime(2026, 11, 9), picker.Instance.Date);
        Assert.Equal("09.11.2026", picker.Find("input").GetAttribute("value"));
        Assert.False(picker.Instance.HasErrors);

        picker.Find("input").Change("");
        Assert.Null(picker.Instance.Date);
    }

    /// <summary>Переходы по календарю не изменяют принятую дату до Enter.</summary>
    [Theory]
    [InlineData(2026, 11, 30, "ArrowRight", 2026, 12, 1)]
    [InlineData(2026, 12, 1, "ArrowLeft", 2026, 11, 30)]
    [InlineData(2026, 12, 31, "ArrowRight", 2027, 1, 1)]
    [InlineData(2027, 1, 1, "ArrowLeft", 2026, 12, 31)]
    [InlineData(2026, 11, 27, "ArrowDown", 2026, 12, 4)]
    [InlineData(2026, 12, 4, "ArrowUp", 2026, 11, 27)]
    [InlineData(2026, 12, 31, "PageUp", 2026, 11, 30)]
    [InlineData(2026, 12, 31, "PageDown", 2027, 1, 31)]
    public async Task KeyboardMovesCalendarThenEnterCommits(
        int y1, int m1, int d1, string key, int y2, int m2, int d2)
    {
        await using var context = CreateContext();
        var provider = context.Render<MudPopoverProvider>();
        var initial = new DateTime(y1, m1, d1);
        var expected = new DateTime(y2, m2, d2);
        var picker = context.Render<ClayConfirmedDateInput>(p => p
            .Add(x => x.Date, initial)
            .Add(x => x.ClosingDelay, 0)
            .Add(x => x.ShowAdjacentMonthDays, true));
        await picker.InvokeAsync(picker.Instance.OpenAsync);
        await KeyAsync(picker, key);
        Assert.Equal(initial, picker.Instance.Date);
        Assert.Equal(new DateTime(y2, m2, 1), picker.Instance.PickerMonth);
        Assert.Equal(d2.ToString(), provider.Find(".clay-date-keyboard-day").TextContent.Trim());
        await KeyAsync(picker, "Enter");
        Assert.Equal(expected, picker.Instance.Date);
        Assert.Empty(provider.FindAll(".mud-popover-open .mud-day"));
    }

    /// <summary>Соседняя дата в сетке ноября переходит в декабрь, а Escape не подтверждает её.</summary>
    [Fact]
    public async Task AdjacentDayAndEscapeLeaveAcceptedValueUnchanged()
    {
        await using var context = CreateContext();
        var provider = context.Render<MudPopoverProvider>();
        var initial = new DateTime(2026, 12, 3);
        var picker = context.Render<ClayConfirmedDateInput>(p => p
            .Add(x => x.Date, initial)
            .Add(x => x.ShowAdjacentMonthDays, true)
            .Add(x => x.MaxDate, new DateTime(2026, 12, 4)));
        await picker.InvokeAsync(picker.Instance.OpenAsync);
        await picker.InvokeAsync(() => picker.Instance.GoToDate(new DateTime(2026, 11, 1), submitDate: false));
        await KeyAsync(picker, "ArrowRight");
        Assert.Equal(new DateTime(2026, 12, 1), picker.Instance.PickerMonth);
        Assert.Equal("4", provider.Find(".clay-date-keyboard-day").TextContent.Trim());
        await KeyAsync(picker, "ArrowRight");
        Assert.Equal("4", provider.Find(".clay-date-keyboard-day").TextContent.Trim());
        await KeyAsync(picker, "Escape");
        Assert.Equal(initial, picker.Instance.Date);
        Assert.Empty(provider.FindAll(".mud-popover-open .mud-day"));
    }

    /// <summary>Enter читает ещё не отправленный браузером текст, а не предыдущую принятую дату.</summary>
    [Fact]
    public async Task EnterCommitsLiveInputText()
    {
        await using var context = CreateContext();
        _ = context.Render<MudPopoverProvider>();
        var focus = context.JSInterop.SetupModule("./_content/Clayzor/js/clayEditorFocus.js");
        focus.Setup<string?>("readEditorText", "live-date").SetResult("091126");
        focus.Setup<long?>("captureSelectionById", "live-date").SetResult(21);
        var picker = context.Render<ClayConfirmedDateInput>(p => p
            .Add(x => x.Editable, true)
            .Add(x => x.InputId, "live-date")
            .Add(x => x.DateFormat, "dd.MM.yyyy")
            .Add(x => x.Date, new DateTime(2026, 11, 8)));

        await KeyAsync(picker, "Enter");
        Assert.Equal(new DateTime(2026, 11, 9), picker.Instance.Date);
        Assert.Equal("09.11.2026", picker.Find("input").GetAttribute("value"));
        Assert.Single(context.JSInterop.Invocations["completeSelectionById"]);
    }

    /// <summary>Переход с кнопки дня использует дату кнопки, а не старое значение поля.</summary>
    [Fact]
    public async Task KeyboardOnFocusedAdjacentButtonCrossesMonth()
    {
        await using var context = CreateContext();
        var provider = context.Render<MudPopoverProvider>();
        var js = context.JSInterop.SetupModule("./_content/Clayzor/js/clayEditorFocus.js");
        var initial = new DateTime(2026, 11, 10);
        var picker = context.Render<ClayConfirmedDateInput>(p => p
            .Add(x => x.Date, initial)
            .Add(x => x.ShowAdjacentMonthDays, true));
        await picker.InvokeAsync(picker.Instance.OpenAsync);
        var calendar = provider.Find(".clay-date-keyboard-calendar");
        js.Setup<string?>("readFocusedCalendarDay", calendar.Id).SetResult("20261203");
        Assert.NotNull(calendar.QuerySelector(".clay-calendar-day-20261203.mud-adjacent-month"));

        await calendar.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal(new DateTime(2026, 12, 1), picker.Instance.PickerMonth);
        Assert.Equal("4", provider.Find(".clay-date-keyboard-day").TextContent.Trim());
        Assert.Equal(initial, picker.Instance.Date);
    }

    /// <summary>Составной фильтр не применяет прежнюю дату, когда поле содержит ошибочный ввод.</summary>
    [Fact]
    public async Task CompoundFilterBlocksInvalidDateUntilCorrected()
    {
        await using var context = CreateContext();
        _ = context.Render<MudPopoverProvider>();
        var provider = context.Render<MudDialogProvider>();
        var service = context.Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<ClayFilterDialog>();
        parameters.Add(x => x.Root, new ClayFilterGroupNode
        {
            Nodes = [new ColumnFilter
            {
                Column = "Issued",
                Source = ClayFilterSource.CompositeDialog,
                Operator = ColumnFilterOperator.Equals,
                Value = new DateTime(2026, 11, 8),
            }],
        });
        parameters.Add(x => x.Columns, [new ClayFilterColumnInfo
        {
            SqlName = "Issued", DisplayName = "Выдано", Type = new DateColumnType(),
        }]);
        var dialog = await provider.InvokeAsync(() => service.ShowAsync<ClayFilterDialog>("Фильтр", parameters));
        var filter = provider.FindComponent<ClayFilterDialog>();
        var date = filter.FindComponent<ClayConfirmedDateInput>();
        var apply = () => filter.FindAll("button").Single(button => button.TextContent.Trim() == "Применить");
        await date.Find("input").ChangeAsync(new ChangeEventArgs { Value = "31.02.2026" });
        filter.WaitForAssertion(() => Assert.True(apply().HasAttribute("disabled")));
        Assert.Equal(new DateTime(2026, 11, 8), date.Instance.Date);
        Assert.False(dialog.Result.IsCompleted);

        await date.Find("input").ChangeAsync(new ChangeEventArgs { Value = "091126" });
        filter.WaitForAssertion(() => Assert.False(apply().HasAttribute("disabled")));
        apply().Click();
        var result = await dialog.Result.WaitAsync(TimeSpan.FromSeconds(5));
        var root = Assert.IsType<ClayFilterGroupNode>(result?.Data);
        Assert.Equal(new DateTime(2026, 11, 9), Assert.IsType<ColumnFilter>(Assert.Single(root.Nodes)).Value);
    }

    private static Task KeyAsync(IRenderedComponent<ClayConfirmedDateInput> picker, string key) =>
        picker.InvokeAsync(() => (Task)typeof(ClayConfirmedDateInput)
            .GetMethod("OnHandleKeyDownAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(picker.Instance, [new KeyboardEventArgs { Key = key }])!);

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.Services.AddMudServices();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        return context;
    }
}
