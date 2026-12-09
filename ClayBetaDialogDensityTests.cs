using Bunit;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет общую шапку диалога и применение класса многострочного поля.</summary>
public sealed class ClayBetaDialogDensityTests
{
    /// <summary>Окно несохранённых изменений не закрывается крестиком, оставляет три явных действия.</summary>
    [Fact]
    public async Task UnsavedDialogDoesNotRenderCloseControlWhenRequestedByCaller()
    {
        await using var context = new BunitContext();
        context.Services.AddMudServices();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var provider = context.Render<MudDialogProvider>();
        var service = context.Services.GetRequiredService<IDialogService>();
        var reference = await provider.InvokeAsync(() => service.ShowAsync<ClayEditorCancelDialog>(
            "Несохранённые изменения", new DialogOptions { CloseButton = true, BackdropClick = true, CloseOnEscapeKey = true }));

        provider.WaitForAssertion(() =>
        {
            Assert.Contains("Продолжить редактирование", provider.Markup);
            Assert.Contains("Закрыть без сохранения", provider.Markup);
            Assert.Contains("Отменить мои изменения", provider.Markup);
            Assert.Empty(provider.FindAll(".mud-dialog-title > .mud-button-close"));
        });
        Assert.False(reference.Result.IsCompleted);
    }

    /// <summary>Оба режима ClayTextArea используют общую плотность и сохраняют число строк.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TextAreaEnablesSharedInsetsWithoutChangingRows(bool browserManaged)
    {
        await using var context = new BunitContext();
        context.Services.AddMudServices();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var field = context.Render<ClayTextArea>(p => p.Add(x => x.Options, new ClayTextAreaOptions
        {
            BrowserManaged = browserManaged, Lines = 4,
        }).Add(x => x.Value, "Первая\nВторая"));
        var textarea = field.Find("textarea");
        Assert.Equal("4", textarea.GetAttribute("rows"));
        Assert.NotNull(textarea.Closest(".clay-textarea"));
        Assert.True(textarea.ParentElement!.ClassList.Contains("mud-input"));
        Assert.Equal("Первая\nВторая", textarea.TextContent.Trim());
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Clayzor.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var css = File.ReadAllText(Path.Combine(root.FullName, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "css", "clay.css"));
        const string selector = ":is(.clay-textarea .mud-input, .mud-input.clay-textarea) > textarea.mud-input-root {";
        var start = css.IndexOf(selector, StringComparison.Ordinal);
        Assert.True(start >= 0);
        var rule = css[(start + selector.Length)..].Split('}', 2)[0];
        Assert.Contains("mask-image: none;", rule);
        Assert.Contains("margin-block: 0;", rule);
    }
}
