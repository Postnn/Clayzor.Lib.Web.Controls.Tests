using Bunit;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Web.Controls.Components;
using Microsoft.Extensions.DependencyInjection;
using Clayzor.Lib.Entities.Inventory;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Сбой истории отображается в диалоге, а повтор получает свежий снимок.</summary>
    [Fact]
    public async Task NetworkNameHistory_DistinguishesReadFailureAndRetriesInDialog()
    {
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var bar = context.Render<ClayErrorBar>();
        var calls = 0;
        fixture.Service.ReadNetworkHistory = id =>
        {
            Assert.Equal(7, id);
            if (++calls == 1)
            {
                var error = SqlExceptionFactory.Create(53, "history read failed");
                context.Services.GetRequiredService<ClayErrorService>().HandleSqlError(error,
                    "Server=test", SQLQueries.SELECT_ОборудованиеСетевыеИмена, [("EquipmentId", id)]);
                throw error;
            }
            return Task.FromResult<IReadOnlyList<EquipmentNetworkNameHistory>>(
                [new() { NetworkName = "fresh-host", ChangedById = 4, ChangedByName = "Тестовый сотрудник" }]);
        };

        await InvokeHandler(page, "OpenNetworkNameHistoryAsync");
        dialogs.WaitForAssertion(() => Assert.Contains("history read failed", dialogs.Markup));
        var dialog = dialogs.FindComponent<EquipmentNetworkNameHistoryDialog>();
        Assert.DoesNotContain("old-host", dialog.Markup);
        Assert.Contains("history read failed", dialog.Markup);
        Assert.Single(dialog.FindAll(".clay-error-details"));
        Assert.Single(dialog.FindAll(".clay-error-bar"));
        Assert.Empty(bar.FindAll(".clay-error-bar"));
        Assert.DoesNotContain("history read failed", bar.Markup);
        Assert.DoesNotContain("Нет данных об изменении сетевого имени", dialog.Markup);
        await dialog.InvokeAsync(() => dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить").ClickAsync());
        dialog.WaitForAssertion(() => Assert.Contains("fresh-host", dialog.Markup));
        Assert.Empty(dialog.FindAll(".clay-error-bar"));
        Assert.Contains("Начиная с", dialog.Markup);
        Assert.Contains(dialog.FindAll("a"), link => link.GetAttribute("href") == "http://localhost/user?id=4");
        Assert.Equal(2, calls);
    }

    /// <summary>Успешная пустая история не показывает ошибку и не предлагает повтор.</summary>
    [Fact]
    public async Task NetworkNameHistory_EmptyReadUsesLegacyText()
    {
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        fixture.Service.ReadNetworkHistory = _ => Task.FromResult<IReadOnlyList<EquipmentNetworkNameHistory>>([]);
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");

        await InvokeHandler(page, "OpenNetworkNameHistoryAsync");
        var dialog = dialogs.FindComponent<EquipmentNetworkNameHistoryDialog>();
        dialog.WaitForAssertion(() => Assert.Contains("Нет данных об изменении сетевого имени", dialog.Markup));
        Assert.DoesNotContain("Не удалось загрузить историю сетевых имён", dialog.Markup);
        Assert.DoesNotContain("Повторить", dialog.Markup);
    }

    /// <summary>Закрытие во время чтения не позволяет его позднему результату вернуть старый диалог.</summary>
    [Fact]
    public async Task NetworkNameHistory_ClosedDialogIgnoresLateRows()
    {
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        var result = new TaskCompletionSource<IReadOnlyList<EquipmentNetworkNameHistory>>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Service.ReadNetworkHistory = _ => result.Task;
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");

        var opening = InvokeHandler(page, "OpenNetworkNameHistoryAsync");
        dialogs.WaitForAssertion(() => Assert.Contains("Идёт загрузка данных", dialogs.Markup));
        var dialog = dialogs.FindComponent<EquipmentNetworkNameHistoryDialog>();
        await dialog.InvokeAsync(() => dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Закрыть").ClickAsync());
        result.SetResult([new() { NetworkName = "late-host" }]);
        await opening.WaitAsync(TimeSpan.FromSeconds(3));
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindComponents<EquipmentNetworkNameHistoryDialog>()));
        Assert.DoesNotContain("late-host", dialogs.Markup);
    }

    private sealed partial class FakeEquipmentFormService
    {
        public Func<int, Task<IReadOnlyList<EquipmentNetworkNameHistory>>>? ReadNetworkHistory { get; set; }
    }
}
