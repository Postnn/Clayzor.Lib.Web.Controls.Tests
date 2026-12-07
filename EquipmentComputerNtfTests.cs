using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки группировки сообщений и записи характеристик компьютера.</summary>
public sealed class EquipmentComputerNtfTests
{
    private static readonly DateTime Today = new(2026, 12, 7);

    /// <summary>Ошибки двух стандартных конфигураций видны одновременно.</summary>
    [Fact]
    public async Task MissingFirstAndFutureSecondDate_ReportBothBeforeWrite()
    {
        await using var context = CreateContext();
        var (dialog, _) = await ShowAsync(context, existing: false, _ => throw new InvalidOperationException("Unexpected save"));
        await dialog.InvokeAsync(() =>
        {
            dialog.Instance.Configuration1Id = 1;
            dialog.Instance.Configuration1Date = null;
            dialog.Instance.Configuration2Id = 2;
            dialog.Instance.Configuration2Date = Today.AddDays(1);
        });

        await OkAsync(dialog);

        var alert = Assert.Single(dialog.FindComponents<MudAlert>());
        Assert.Equal(Severity.Error, alert.Instance.Severity);
        Assert.Contains("Необходимо указать дату Стандартной конфигурации 1!", alert.Markup);
        Assert.Contains("Дата Стандартной конфигурации 2 не может быть больше текущей!", alert.Markup);
        Assert.Contains("Запись не может быть сохранена.", alert.Markup);
    }

    /// <summary>Повторный OK без изменения дневного снимка не вызывает запись.</summary>
    [Theory]
    [InlineData(true, false, 0)]
    [InlineData(true, true, 1)]
    [InlineData(false, false, 1)]
    public async Task OkDistinguishesUnchangedExistingFromEditAndNewDay(bool existing, bool edit, int expectedWrites)
    {
        await using var context = CreateContext();
        var writes = 0;
        var (dialog, reference) = await ShowAsync(context, existing, _ => writes++);
        if (edit)
            await dialog.InvokeAsync(() => dialog.Instance.Ram[0] = 4096);

        await OkAsync(dialog);

        Assert.NotNull(await reference.Result.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(expectedWrites, writes);
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        return context;
    }

    private static async Task<(IRenderedComponent<EquipmentComputerDialog>, IDialogReference)> ShowAsync(
        BunitContext context, bool existing, Action<EquipmentComputerSnapshot> save)
    {
        var provider = context.Render<MudDialogProvider>();
        var reference = await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentComputerDialog>(
            "Computer", new DialogParameters<EquipmentComputerDialog>
            {
                { dialog => dialog.EquipmentId, 7 },
                { dialog => dialog.Date, Today },
                { dialog => dialog.Today, Today },
                { dialog => dialog.ExpectedExisting, existing },
                { dialog => dialog.MemoryBanks, 2 },
                { dialog => dialog.RamDetail, "2048" },
                { dialog => dialog.EditorContext, new EquipmentEditorContext(7, 1, () => true) },
                { dialog => dialog.Save, value =>
                    {
                        save(value);
                        return Task.FromResult(EquipmentEditorSaveResult.Commit());
                    }
                },
            });
        return (provider.FindComponent<EquipmentComputerDialog>(), reference);
    }

    private static Task OkAsync(IRenderedComponent<EquipmentComputerDialog> dialog) =>
        dialog.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
}
