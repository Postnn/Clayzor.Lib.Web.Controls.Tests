using System.Reflection;
using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки предупреждений списка без реальной синхронизации.</summary>
public sealed class SlBlNtfTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenerRefreshFailure_StaysVisibleUntilAnswered(bool close)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.JSInterop.Setup<bool?>("clayModelEquipmentForm.refreshOpener").SetResult(false);
        var provider = context.Render<MudDialogProvider>();
        await using var editor = new SlBlForm();
        SetProperty(editor, "JS", context.JSInterop.JSRuntime);
        SetProperty(editor, "Dialogs", context.Services.GetRequiredService<IDialogService>());
        var action = (Task)typeof(SlBlForm).GetMethod("CloseAfterVerifiedAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, [CancellationToken.None])!;
        provider.WaitForAssertion(() =>
            Assert.Contains("Нажмите F5 в родительском окне.", provider.FindComponent<ConfirmDialog>().Markup));
        Assert.Empty(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        await provider.InvokeAsync(() => provider.FindComponent<ConfirmDialog>().FindAll("button")
            .Single(button => button.TextContent.Trim() == (close ? "Да" : "Нет")).ClickAsync());
        await action.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(close ? 1 : 0, context.JSInterop.Invocations["clayModelEquipmentForm.close"].Count);
    }

    [Fact]
    public void MissingSelectionUsesTheLegacyPromptsInOrder()
    {
        var editor = new SlBlForm();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(SlBlForm);
        var notice = type.GetProperty("SelectionNotice", flags)!;
        Assert.Equal("Необходимо указать E-mail адрес.", notice.GetValue(editor));
        type.GetField("_address", flags)!.SetValue(editor, "fixture@example.invalid");
        Assert.Equal("Необходимо выбрать вид списка.", notice.GetValue(editor));
        type.GetField("_kind", flags)!.SetValue(editor, SlBlKind.Safe);
        Assert.Null(notice.GetValue(editor));
    }

    private static void SetProperty(SlBlForm form, string name, object value) =>
        typeof(SlBlForm).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(form, value);
}
