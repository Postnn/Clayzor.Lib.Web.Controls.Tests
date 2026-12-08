using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки NTF редактора лицензии.</summary>
public sealed class EquipmentLicenseNtfTests
{
    /// <summary>Ошибки независимых полей видны одновременно и не отправляют запись.</summary>
    [Fact]
    public async Task LicenseApply_ShowsEveryApplicableError()
    {
        await using var context = CreateContext();
        var saved = new List<EquipmentLicense>();
        var (editor, _) = await ShowAsync(context, new EquipmentLicense { EquipmentId = 7, LicenseTypeId = 4 }, saved);

        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.Contains("Необходимо указать номер лицензиата!", editor.Markup);
        Assert.Contains("Необходимо указать дату начала действия лицензии!", editor.Markup);
        Assert.Contains("Необходимо указать дату окончания действия лицензии!", editor.Markup);
        Assert.Contains("Необходимо указать количество серверов!", editor.Markup);
        Assert.Contains("Необходимо указать количество клиентов!", editor.Markup);
        Assert.Empty(saved);
    }

    /// <summary>Неизменённый OK не пишет, изменение числа клиентов сохраняется.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task LicenseApply_WritesOnlyWhenExistingValuesChange(bool edit, int writes)
    {
        await using var context = CreateContext();
        var saved = new List<EquipmentLicense>();
        var value = new EquipmentLicense
        {
            EquipmentId = 7, ExpectedExisting = true, LicenseTypeId = 4, LicenseeNumber = "123", ServerCount = 0,
            ClientCount = 1, DateFrom = new DateTime(2026, 12, 8), DateTo = new DateTime(2027, 12, 8),
        };
        var (editor, reference) = await ShowAsync(context, value, saved);
        if (edit)
            await editor.InvokeAsync(() => editor.Instance.Value.ClientCount = 2);

        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.NotNull(await reference.Result.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(writes, saved.Count);
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        return context;
    }

    private static async Task<(IRenderedComponent<EquipmentLicenseDialog>, IDialogReference)> ShowAsync(
        BunitContext context, EquipmentLicense value, ICollection<EquipmentLicense> saved)
    {
        var provider = context.Render<MudDialogProvider>();
        var reference = await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentLicenseDialog>(
            "Лицензия", new DialogParameters<EquipmentLicenseDialog>
            {
                { dialog => dialog.Value, value },
                { dialog => dialog.Types, new LicenseType[] { new() { Id = 4, Temporary = 1 } } },
                { dialog => dialog.EditorContext, new EquipmentEditorContext(7, 1, () => true) },
                { dialog => dialog.Save, draft =>
                    {
                        saved.Add(draft);
                        return Task.FromResult(EquipmentEditorSaveResult.Commit());
                    }
                },
            });
        return (provider.FindComponent<EquipmentLicenseDialog>(), reference);
    }
}
