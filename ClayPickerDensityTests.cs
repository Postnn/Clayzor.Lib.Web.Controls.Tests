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
            var field = context.Render<ClayDatePicker>();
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
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Clayzor.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var css = File.ReadAllText(Path.Combine(root.FullName, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "css", "clay.css"));
        Assert.Contains(
            ":root[data-density=\"compact\"] .mud-picker-container:has(.mud-picker-calendar-container, .mud-picker-time-clock)",
            css);
        Assert.Contains(
            ":root[data-density=\"extra-compact\"] .mud-picker-container:has(.mud-picker-calendar-container, .mud-picker-time-clock)",
            css);
    }
}
