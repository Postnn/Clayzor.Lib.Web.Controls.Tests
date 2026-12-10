using Bunit;
using Clayzor.Lib.Web.Controls.Components.Form;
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
    /// <summary>Номер и задержки находятся в общей области, подсветки обязательности и изменения независимы.</summary>
    [Fact]
    public async Task ParallelFieldsShareKeyboardScopeAndRetainChangeMarker()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        var provider = context.Render<MudDialogProvider>();
        var reference = await context.Services.GetRequiredService<IDialogService>()
            .ShowAsync<PhoneParallelCallDialog>("Параллельный вызов", new DialogParameters<PhoneParallelCallDialog>());
        var dialog = provider.WaitForComponent<PhoneParallelCallDialog>();
        var scope = dialog.FindComponent<ClayEditorFocusScope>();
        Assert.True(scope.Instance.Ready);
        Assert.True(scope.Instance.FocusOnReady);
        Assert.True(scope.Instance.AdvanceOnEnter);
        Assert.Equal(new[] { "parallel.number", "parallel.delay-before", "parallel.delay-quick" },
            scope.FindAll("input[data-draft-key]").Select(input => input.GetAttribute("data-draft-key")));
        const string requiredNumber = ".clay-required-editable input[required][data-draft-key='parallel.number']";
        Assert.True(string.IsNullOrEmpty(scope.Find(requiredNumber).GetAttribute("value")));
        Assert.NotNull(scope.Find(requiredNumber).GetAttribute("placeholder"));
        Assert.Empty(scope.FindAll("[data-clay-field-changed]"));

        await scope.InvokeAsync(() => scope.Find("input[data-draft-key='parallel.number']").InputAsync("012345"));

        Assert.Equal("012345", scope.Find(requiredNumber).GetAttribute("value"));
        var changed = Assert.Single(scope.FindAll("[data-clay-field-changed]"));
        Assert.NotNull(changed.QuerySelector("input[data-draft-key='parallel.number']"));
        Assert.False(reference.Result.IsCompleted);
        await dialog.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
    }
}
