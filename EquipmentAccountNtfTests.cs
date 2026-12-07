using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Неизменённый OK не пишет, а замена только пароля сохраняется.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task AccountOk_WritesOnlyWhenProtectedInputChanges(bool editPassword, int expectedWrites)
    {
        const string openingPassword = "fixture-original";
        const string editedPassword = "fixture-edit";
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        fixture.Service.AccountOpeningSnapshot = new EquipmentAccount
        {
            EquipmentId = 7, Login = "sample", Password = openingPassword, ExpectedVersion = "fixture-version",
        };
        var provider = context.Render<MudDialogProvider>();
        var state = new EquipmentEditorContext(7, 1, () => true);
        var saved = new List<EquipmentAccountDialogResult>();
        var reference = await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentAccountDialog>(
            "Учётная запись", new DialogParameters<EquipmentAccountDialog>
            {
                { dialog => dialog.EquipmentId, 7 },
                { dialog => dialog.Login, "sample" },
                { dialog => dialog.OriginalLogin, "sample" },
                { dialog => dialog.EditorContext, state },
                { dialog => dialog.Save, result =>
                    {
                        saved.Add(result);
                        return Task.FromResult(EquipmentEditorSaveResult.Commit());
                    }
                },
            });
        var editor = provider.FindComponent<EquipmentAccountDialog>();
        editor.WaitForAssertion(() => Assert.Equal("fixture-version", editor.Instance.OriginalVersion));
        if (editPassword)
            await editor.Find("input[type='password']").InputAsync(editedPassword);

        var snapshot = Assert.IsType<string>(state.CaptureDraftState());
        Assert.DoesNotContain(openingPassword, snapshot);
        Assert.DoesNotContain(editedPassword, snapshot);
        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.NotNull(await reference.Result.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(expectedWrites, saved.Count);
        if (editPassword)
            Assert.Equal(editedPassword, Assert.Single(saved).Password);
    }

    /// <summary>Отказ в подтверждении удаления не отправляет запись и не показывает пароль.</summary>
    [Fact]
    public async Task AccountDelete_LegacyConfirmationKeepsSecretOutOfMarkup()
    {
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        const string password = "fixture-delete-read";
        var row = new EquipmentAccount { EquipmentId = 7, Login = "sample", Notes = "old" };
        fixture.Service.StoredAccounts.Add(row);
        fixture.Service.AccountOpeningSnapshot = new EquipmentAccount
        {
            EquipmentId = 7, Login = row.Login, Notes = row.Notes, Password = password, ExpectedVersion = "fixture-version",
        };
        var provider = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var added = TrackNextDialog(context);
        var pending = InvokeHandler(page, "DeleteAccountAsync", row);
        await added.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Contains("Вы уверены, что хотите удалить информацию об учетной записи оборудования?", provider.Markup);
        Assert.DoesNotContain(password, provider.Markup);

        await provider.FindAll("button").Single(button => button.TextContent.Trim() == "Нет").ClickAsync();
        await pending;

        Assert.Null(GetPrivate(page.Instance, "_validationMessage"));
        Assert.Contains(row, fixture.Service.StoredAccounts);
    }
}
