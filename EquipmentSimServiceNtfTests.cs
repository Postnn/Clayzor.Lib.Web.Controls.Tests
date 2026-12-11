using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки уведомлений и сохранения дополнительных услуг SIM.</summary>
public sealed class EquipmentSimServiceNtfTests
{
    private static readonly DateTime Today = new(2026, 12, 7);

    /// <summary>Показывает все нарушения одной группой и не вызывает сохранение.</summary>
    [Fact]
    public async Task InvalidInputShowsAllApplicableErrorsWithoutSaving()
    {
        await using var context = CreateContext();
        var value = new EquipmentSimService { Id = 17, DateFrom = Today.AddDays(2), DateTo = Today.AddDays(1) };
        var saves = 0;
        var (dialog, _) = await ShowAsync(context, value, [], _ => saves++);

        await OkAsync(dialog);

        var alert = Assert.Single(dialog.FindComponents<MudAlert>());
        Assert.Equal(Severity.Error, alert.Instance.Severity);
        Assert.Contains("Дата подключения услуги не может быть больше даты ее отключения!", alert.Markup);
        Assert.Contains("Дата подключения или отключения услуги не может быть в будущем!", alert.Markup);
        Assert.Contains("Не указан тип услуги!", alert.Markup);
        Assert.Contains("Запись не может быть сохранена.", alert.Markup);
        Assert.Equal(0, saves);
    }

    /// <summary>Выбор каталожного типа подставляет название и цены в отправляемое значение.</summary>
    [Fact]
    public async Task CatalogSelectionDefaultsDateAndSubmitsCatalogValues()
    {
        await using var context = CreateContext();
        var value = new EquipmentSimService();
        var type = new SimServiceType { Id = "_F03", Name = "Каталожная услуга", ActivationCost = 9, DailyCost = 2, MonthlyCost = 55 };
        EquipmentSimService? saved = null;
        var (dialog, _) = await ShowAsync(context, value, [type], draft => saved = draft);
        Assert.Equal(Today, value.DateFrom);

        var select = dialog.FindComponent<ClayDropDownList<SimServiceType, string>>();
        await dialog.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(type.Id));
        Assert.True(dialog.FindComponent<ClayTextBox>().Instance.Options!.ReadOnly);
        await OkAsync(dialog);

        Assert.NotNull(saved);
        Assert.Equal((type.Id, type.Name, type.ActivationCost, type.DailyCost, type.MonthlyCost),
            (saved.ServiceTypeId, saved.ServiceName, saved.ActivationCost, saved.DailyCost, saved.MonthlyCost));
    }

    /// <summary>Неизменённое действующее значение закрывается без записи.</summary>
    [Fact]
    public async Task ExistingUnchangedClosesWithoutWriting()
    {
        await using var context = CreateContext();
        var value = new EquipmentSimService { Id = 17, DateFrom = Today, ServiceName = "Разовая услуга" };
        var saves = 0;
        var (dialog, reference) = await ShowAsync(context, value, [], _ => saves++, new EquipmentEditorContext(7, 1, () => true));

        await OkAsync(dialog);

        Assert.NotNull(await reference.Result.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(0, saves);
    }

    /// <summary>Как в legacy, название произвольной услуги вводится при создании и защищено при редактировании.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(17, true)]
    public async Task CustomServiceNameIsEditableOnlyForNewService(int id, bool readOnly)
    {
        await using var context = CreateContext();
        var (dialog, _) = await ShowAsync(context,
            new EquipmentSimService { Id = id, DateFrom = Today, ServiceName = "Разовая услуга" }, [], _ => { });

        Assert.Equal(readOnly, dialog.FindComponent<ClayTextBox>().Instance.Options!.ReadOnly);
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        return context;
    }

    private static async Task<(IRenderedComponent<EquipmentSimServiceDialog>, IDialogReference)> ShowAsync(
        BunitContext context, EquipmentSimService value, IReadOnlyList<SimServiceType> types,
        Action<EquipmentSimService> onSave, EquipmentEditorContext? editorContext = null)
    {
        var provider = context.Render<MudDialogProvider>();
        var reference = await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentSimServiceDialog>(
            "SIM service", new DialogParameters<EquipmentSimServiceDialog>
            {
                { dialog => dialog.Value, value },
                { dialog => dialog.Types, types },
                { dialog => dialog.Today, Today },
                { dialog => dialog.EditorContext, editorContext },
                { dialog => dialog.Save, draft =>
                    {
                        onSave(draft);
                        return Task.FromResult(EquipmentEditorSaveResult.Commit());
                    }
                },
            });
        return (provider.FindComponent<EquipmentSimServiceDialog>(), reference);
    }

    private static Task OkAsync(IRenderedComponent<EquipmentSimServiceDialog> dialog) =>
        dialog.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
}
