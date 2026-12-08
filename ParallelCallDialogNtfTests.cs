using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Kesco.App.Web.Inventory.Components.Pages.Telefon;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет соответствие диалога редактирования параллельного вызова legacy.</summary>
public sealed class ParallelCallDialogNtfTests
{
    /// <summary>Из редактора существующей связи доступны её поля, действие удаления и отмена.</summary>
    [Fact]
    public async Task EditMode_OffersTheLegacyFieldsAndRemoval()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        var provider = context.Render<MudDialogProvider>();
        var parameters = new DialogParameters<PhoneParallelCallDialog>
        {
            { d => d.IsEdit, true },
            { d => d.DeleteCall, _ => Task.FromResult(true) },
            { d => d.Value, new PhoneParallelCall { CallNumber = "012345", DelayBeforeCall = 4, DelayTooQuickResponse = 2 } },
        };
        var reference = await context.Services.GetRequiredService<IDialogService>()
            .ShowAsync<PhoneParallelCallDialog>("Параллельный вызов", parameters);
        var dialog = provider.FindComponent<PhoneParallelCallDialog>();
        Assert.Contains("Редактировать телефонный номер параллельного вызова", provider.Markup);
        Assert.Contains("Задержка перед вызовом (сек.)", dialog.Markup);
        Assert.Contains("Задержка автоматического ответа (сек.)", dialog.Markup);
        Assert.Contains(dialog.FindAll("button"), button => button.TextContent.Trim() == "Удалить");
        await dialog.InvokeAsync(() => dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
        Assert.True((await reference.Result.WaitAsync(TimeSpan.FromSeconds(3)))?.Canceled);
    }
}
