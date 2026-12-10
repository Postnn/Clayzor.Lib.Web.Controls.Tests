using System.Reflection;
using Bunit;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет доступные действия при отмене просмотра неизменяемого шаблона.</summary>
public sealed class EditorCancelReachabilityTests
{
    /// <summary>Сброс не предлагается, если обработчик может лишь отменить переход или закрыть форму.</summary>
    [Fact]
    public async Task ReadOnlyTemplate_DoesNotOfferUnreachableReset()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam", _ => true)
            .SetResult(new ClayDraftRestore("template-cancel", false, 1, null));
        context.JSInterop.Setup<ClayDraftEditorScopeState>("clayDraftStore.readEditorScope", _ => true)
            .SetResult(new ClayDraftEditorScopeState(7, true));
        await using var drafts = new ClayDraftService(context.JSInterop.JSRuntime);
        await using var journal = await drafts.RegisterRamHandleAsync("form", "7", "4", 1, ".fixture", Guid.NewGuid());
        var provider = context.Render<MudDialogProvider>();
        var editor = new PhoneTemplateForm { Id = 7 };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PhoneTemplateForm).GetField("_templateJournal", flags)!.SetValue(editor, journal);
        typeof(PhoneTemplateForm).GetProperty("DialogService", flags)!.SetValue(editor, context.Services.GetRequiredService<IDialogService>());
        var transition = (Task)typeof(PhoneTemplateForm).GetMethod("CloseReadOnlyTemplateAsync", flags)!
            .Invoke(editor, [journal, true, null, CancellationToken.None])!;
        provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<ClayEditorCancelDialog>()));
        var prompt = provider.FindComponent<ClayEditorCancelDialog>();
        Assert.DoesNotContain("Отменить мои изменения и загрузить из БД", prompt.Markup);
        await prompt.InvokeAsync(() => prompt.FindAll("button").Single(button =>
            button.TextContent.Trim() == "Продолжить редактирование").ClickAsync());
        await transition.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(context.JSInterop.Invocations["clayDraftStore.replaceEditorScope"]);
    }

    /// <summary>Кнопки выбора и закрытие окна не работают с хранилищем сами по себе.</summary>
    [Theory]
    [InlineData("Продолжить редактирование", ClayEditorCancelChoice.Continue)]
    [InlineData("Закрыть без сохранения", ClayEditorCancelChoice.CloseWithoutSaving)]
    [InlineData("Отменить мои изменения и загрузить из БД", ClayEditorCancelChoice.ResetAndStay)]
    [InlineData(null, null)]
    public async Task EditorCancelDialog_ReportsOnlyTheUserChoice(string? button, ClayEditorCancelChoice? expected)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        var provider = context.Render<MudDialogProvider>();
        var reference = await context.Services.GetRequiredService<IDialogService>()
            .ShowAsync<ClayEditorCancelDialog>("Отмена изменений");
        if (button is not null)
        {
            var dialog = provider.FindComponent<ClayEditorCancelDialog>();
            await dialog.InvokeAsync(() => dialog.FindAll("button").Single(item => item.TextContent.Trim() == button).ClickAsync());
        }
        else await provider.InvokeAsync(() => reference.Close(DialogResult.Cancel()));

        var result = await reference.Result.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.NotNull(result);
        Assert.Equal(expected is null, result.Canceled);
        Assert.Equal(expected, result.Data);
        Assert.DoesNotContain(context.JSInterop.Invocations, call => call.Identifier.StartsWith("clayDraftStore.", StringComparison.Ordinal));
    }
}
