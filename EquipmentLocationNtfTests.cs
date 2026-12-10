using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Прежнее примечание по умолчанию не переносится.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task LocationNew_PreviousNoteRequiresConsent(bool copy, bool changedWhileOpen)
    {
        var fixture = CreateFixture();
        await using var context = fixture.Context;
        context.JSInterop.Setup<bool>("clayDraftStore.replaceNestedEditorScope", _ => true).SetResult(true);
        var provider = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        const string note = "Примечание прежнего перемещения";
        var previous = new EquipmentLocationPeriod { EquipmentId = 7, LocationId = 12, FromUtc = new DateTime(2026, 12, 1), Notes = note };
        SetPrivate(page.Instance, "_locations", new List<EquipmentLocationPeriod> { previous });

        var opening = InvokeHandler(page, "OpenLocationDialogAsync", (object?)null);
        provider.WaitForAssertion(() => Assert.Contains(note, provider.FindComponent<ConfirmDialog>().Markup));
        if (changedWhileOpen)
            await page.InvokeAsync(() => previous.Notes = "Обновлённое примечание");
        await provider.FindComponent<ConfirmDialog>().FindAll("button")
            .Single(button => button.TextContent.Trim() == (copy ? "Да" : "Нет")).ClickAsync();

        provider.WaitForAssertion(() => Assert.Equal(copy && !changedWhileOpen ? note : string.Empty,
            provider.FindComponent<EquipmentLocationDialog>().Instance.Notes));
        Assert.Empty(fixture.Service.LocationSaves);
        await provider.FindComponent<EquipmentLocationDialog>().FindAll("button")
            .Single(button => button.TextContent.Trim() == "Отмена").ClickAsync();
        await opening.WaitAsync(TimeSpan.FromSeconds(3));
    }

    /// <summary>Каждому пустому полю соответствует своё сообщение и ни одной записи.</summary>
    [Theory]
    [InlineData("date", "Не указана дата перемещения оборудования!")]
    [InlineData("time", "Не указано время выдачи оборудования!")]
    [InlineData("location", "Не указано расположение!")]
    public async Task NewLocation_ReportsExactMissingField(string field, string message)
    {
        var fixture = CreateFixture();
        await using var context = fixture.Context;
        var provider = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenLocationDialogAsync", (object?)null);
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var editor = provider.FindComponent<EquipmentLocationDialog>();
        await editor.InvokeAsync(() =>
        {
            editor.Instance.FromDate = field == "date" ? null : DateTime.Today.AddDays(-1);
            editor.Instance.FromTime = field == "time" ? null : TimeSpan.Zero;
            editor.Instance.LocationId = field == "location" ? null : 14;
        });

        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.Contains(message, editor.Markup);
        Assert.Empty(fixture.Service.LocationSaves);
        await provider.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
        await opening;
    }
}
