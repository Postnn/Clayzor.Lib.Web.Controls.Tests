using Bunit;
using Clayzor.Lib.Web.Controls.Components.Form;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет, что общие правила плотности адресуют содержимое реальных popover даты и времени.</summary>
public sealed class ClayPickerDensityTests
{
    /// <summary>Календарь и циферблат в popover находятся внутри масштабируемого контейнера.</summary>
    [Theory]
    [InlineData(true, ".mud-picker-calendar-container")]
    [InlineData(false, ".mud-picker-time-clock")]
    public async Task DensitySelectorMatchesRenderedPickerContent(bool date, string popupChild)
    {
        await using var context = new BunitContext();
        context.Services.AddMudServices();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var provider = context.Render<MudPopoverProvider>();

        if (date)
        {
            var field = context.Render<ClayDatePicker>(parameters => parameters
                .Add(component => component.Value, new DateTime(2026, 12, 8)));
            var picker = field.FindComponent<ClayConfirmedDateInput>();
            await field.InvokeAsync(picker.Instance.OpenAsync);
        }
        else
        {
            var field = context.Render<ClayTime>();
            var picker = field.FindComponent<ClayConfirmedTimeInput>();
            await field.InvokeAsync(picker.Instance.OpenAsync);
        }

        Assert.NotNull(provider.Find($".mud-picker-container {popupChild}"));
        var toolbarClass = date ? "mud-picker-datepicker-toolbar" : "mud-picker-timepicker-toolbar";
        Assert.NotNull(provider.Find($".mud-picker-toolbar.{toolbarClass}:not(.mud-picker-toolbar-landscape)"));
        if (date)
        {
            var days = provider.FindAll(".mud-picker-calendar-transition.mud-picker-slide-transition .mud-picker-calendar > .mud-day");
            Assert.Equal(42, days.Count);
            Assert.Contains("mud-adjacent-month", days[^1].ClassList);
            Assert.DoesNotContain("mud-hidden", days[^1].ClassList);
        }
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Clayzor.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var css = File.ReadAllText(Path.Combine(root.FullName, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "css", "clay.css"));
        Assert.Contains(".mud-picker-calendar-container, .mud-picker-time-clock)", css);
        Assert.Contains("width: var(--clay-picker-panel-width);", css);
        Assert.Contains("height: var(--clay-picker-toolbar-height)", css);
        Assert.Contains("font-size: var(--clay-font-size);", css);
        Assert.Contains("grid-template-columns: repeat(7, var(--clay-picker-day-size));", css);
        Assert.Contains(":nth-child(n+36):not(.mud-adjacent-month)", css);
        Assert.Contains(".mud-day.mud-adjacent-month:not(.mud-selected)", css);
        Assert.Contains("min-height: var(--clay-picker-toolbar-height)", css);
        Assert.DoesNotContain("--clay-calendar-toolbar-height", css);
        Assert.Contains("--clay-picker-toolbar-height: 36px;", css);
        Assert.Contains("--clay-picker-toolbar-height: 30px;", css);
        Assert.Contains("--clay-picker-toolbar-height: 26px;", css);
        Assert.DoesNotContain("zoom: 0.85;", css);
        Assert.DoesNotContain("zoom: 0.75;", css);
    }
}
