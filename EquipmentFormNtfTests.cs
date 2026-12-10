using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Kesco.App.Web.Inventory.Services;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Конфигурация показывает все применимые ошибки и не открывает окно при отказе.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PhoneConfigPreview_UsesLegacyBlockingMessages(bool dirty)
    {
        var fixture = CreateFixture(phoneConfig: true);
        fixture.Service.Roles.Add(102);
        await using var context = fixture.Context;
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var model = Assert.IsType<EquipmentModel>(GetPrivate(page.Instance, "_selectedModel"));
        model.PhoneTemplate = string.Empty;
        if (dirty)
            FindSn(page).Input("CLAY_TEST_PHONE_DRAFT");

        await InvokeHandler(page, "OpenPhoneConfigAsync");
        var message = Assert.IsType<string>(GetPrivate(page.Instance, "_validationMessage"));

        if (dirty)
            Assert.Equal("Данные на форме были изменены, сохраните оборудование перед просмотром конфигурации.", message);
        else
        {
            Assert.Contains("Не выбран пул телефона.", message);
            Assert.Contains("Для модели оборудования не задан шаблон конфигурации.", message);
        }
        Assert.DoesNotContain(context.JSInterop.Invocations, invocation => invocation.Identifier == "clayOpen");
    }

    /// <summary>Ошибки сохранения называют каждый неверно заполненный адрес отдельно.</summary>
    [Fact]
    public async Task EquipmentValidation_ReportsEachMalformedMac()
    {
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var type = Assert.IsType<EquipmentType>(GetPrivate(page.Instance, "_selectedType"));
        type.MacAddressCount = 3;
        var equipment = CurrentModel(page.Instance);
        equipment.MacAddress = "100";
        equipment.MacAddress2 = "200";
        equipment.MacAddressIlo = "300";

        Assert.False(ValidateBusinessRules(page.Instance));
        var message = Assert.IsType<string>(GetPrivate(page.Instance, "_validationMessage"));
        Assert.Contains("MAC1 адрес указан неверно.", message);
        Assert.Contains("MAC2 адрес указан неверно.", message);
        Assert.Contains("MAC iLO адрес указан неверно.", message);
    }

    /// <summary>Недоступное защищённое значение даёт предупреждение и не раскрывает детали отказа.</summary>
    [Fact]
    public async Task AccountPasswordUnavailable_ShowsLegacyWarning()
    {
        var fixture = CreateFixture();
        var account = new EquipmentAccount { Login = "fixture" };
        fixture.Service.StoredAccounts.Add(account);
        await using var context = fixture.Context;
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        SetPrivate(page.Instance, "_accounts", new List<EquipmentAccount> { account });
        fixture.Service.AccountPasswordFailure = new UnauthorizedAccessException("fixture internal reason");

        await InvokeHandler(page, "ToggleAccountPasswordAsync", account);

        Assert.Contains(context.Services.GetRequiredService<ISnackbar>().ShownSnackbars,
            item => item.Message == "Невозможно получить пароль по указанным параметрам.");
        Assert.Null(GetPrivate(page.Instance, "_validationMessage"));
    }

    /// <summary>Исчезнувшая SIM не считается просто изменённой и не отправляется на удаление.</summary>
    [Fact]
    public async Task DeleteMissingSim_ReportsUnavailableAndDoesNotWrite()
    {
        var fixture = CreateFixture(sim: true);
        await using var context = fixture.Context;
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        SetPrivate(page.Instance, "_canEditSim", true);
        SetPrivate(page.Instance, "_selectedType", new EquipmentType { Id = 27, HasSimCharacteristics = 1 });
        SetPrivate(page.Instance, "_simCards", new List<EquipmentSimCard> { EquipmentSimConcurrencyTests.Source() });

        await InvokeHandler(page, "DeleteSimAsync");

        Assert.Equal("Не удалось получить информацию о sim-карте!", GetPrivate(page.Instance, "_validationMessage"));
        Assert.Equal(0, fixture.Service.DeleteSimCalls);
    }

    /// <summary>Устаревшая строка срока возврата сообщает об отказе и не меняет связь.</summary>
    [Fact]
    public async Task OpenStalePhoneReturn_ShowsMissingPhone()
    {
        var fixture = CreateFixture(phones: true);
        await using var context = fixture.Context;
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var stale = new EquipmentPhoneLink { EquipmentId = 7, PhoneId = 32767 };
        await InvokeHandler(page, "EditPhoneReturnAsync", stale);

        Assert.Equal("Не удалось найти телефонный номер в списке. Обновите карточку оборудования.",
            GetPrivate(page.Instance, "_validationMessage"));
        Assert.Null(stale.ReturnDate);
    }

    /// <summary>Отказ в подтверждении отключения оставляет связь и не запускает запись.</summary>
    [Fact]
    public async Task NetworkDetach_UsesLegacyConfirmationAndHonoursNo()
    {
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        var provider = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        SetPrivate(page.Instance, "_canChangeNetwork", true);
        SetPrivate(page.Instance, "_networkAttachmentCount", 1);
        var added = TrackNextDialog(context);

        var pending = InvokeHandler(page, "SetNetworkAttachmentAsync", false);
        await added.Task.WaitAsync(TimeSpan.FromSeconds(2));
        provider.WaitForAssertion(() => Assert.Contains(
            "Вы действительно хотите отсоединить данное оборудование от рабочей сети?", provider.Markup));
        await provider.FindAll("button").Single(button => button.TextContent.Trim() == "Нет").ClickAsync();
        await pending;

        Assert.Equal(1, GetPrivate(page.Instance, "_networkAttachmentCount"));
        Assert.Equal(0, fixture.Service.UpdateCalls);
        Assert.Equal(0, fixture.Service.AttachNetworkCalls);
    }

    /// <summary>После успешной синхронизации «Применить» различает подтверждение от предупреждения.</summary>
    [Fact]
    public async Task ApplyWithPhones_ReportsSuccessfulSynchronization()
    {
        var fixture = CreateFixture(phones: true);
        fixture.Service.SyncResults = [new PhoneSyncResult(new PhoneSyncOperation(PhoneSyncKind.Ccm, "9"), null)];
        await using var context = fixture.Context;
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        await InvokeHandler(page, "OnPhoneToAddChangedAsync", 11);

        await InvokeSave(page, false);

        Assert.Contains(context.Services.GetRequiredService<ISnackbar>().ShownSnackbars,
            item => item.Message == "Основные данные и телефонные связи сохранены. Синхронизация выполнена: оборудование №9.");
        Assert.Equal(1, fixture.Service.UpdateWithPhonesCalls);
        Assert.Equal(1, fixture.Service.SyncCalls);
    }
}
