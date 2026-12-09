using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Clayzor.Lib.Web.DBSelect.Equipment;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Без свежей версии поля трёх остальных редакторов и повтор записи блокируются.</summary>
    [Theory]
    [InlineData("computer")]
    [InlineData("ups")]
    [InlineData("sim")]
    public async Task CommittedWithoutBaselineLocksComputerUpsAndSim(string kind)
    {
        var fixture = CreateFixture(computer: kind == "computer", sim: kind == "sim");
        await using var context = fixture.Context;
        context.Services.AddSingleton(new ClayDraftSettings { Enabled = false });
        var day = new DateTime(2026, 11, 21, 8, 0, 0, DateTimeKind.Utc);
        if (kind == "sim")
        {
            context.Services.AddSingleton(new MobileContractSelectDataSource(CreateDb(
                Script.Rows(Script.Row(("КодДокумента", 10), ("ДоговорНазвание", "CLAY_TEST"), ("ТипЛицаЗаказчика", 0))))));
            context.Services.AddSingleton(new PersonalDataPersonSelectDataSource(CreateDb()));
            fixture.Service.SimEditorSnapshot = new EquipmentSimCard
            {
                EquipmentId = 7, PhoneNumber = "79000000001", ContractId = 10, ActivatedAtUtc = day,
                EditorVersion = "sim-v1", Secrets = new EquipmentSimSecrets { Pin = "1234" },
            };
        }
        if (kind == "ups")
            fixture.Service.StoredUpsServers.Add(new UpsServerLink { UpsEquipmentId = 42, ServerEquipmentId = 7 });
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        if (kind == "ups") SetPrivate(page.Instance, "_canManageUps", true);
        if (kind == "sim") SetPrivate(page.Instance, "_simCards", new List<EquipmentSimCard> { fixture.Service.SimEditorSnapshot! });
        var added = TrackNextDialog(context);
        var opening = kind switch
        {
            "computer" => InvokeHandler(page, "OpenComputerDialogAsync"),
            "ups" => InvokeHandler(page, "OpenUpsDialogAsync", new UpsServerLink { UpsEquipmentId = 42, ServerEquipmentId = 7 }),
            _ => InvokeHandler(page, "OpenSimDialogAsync"),
        };
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (kind == "computer")
        {
            var editor = dialogs.FindComponent<EquipmentComputerDialog>();
            await editor.InvokeAsync(() => editor.Find("textarea[data-draft-key='computer.notes']").InputAsync("Ввод"));
            await ApplyAndCheckLockAsync(editor);
        }
        else if (kind == "ups")
        {
            var editor = dialogs.FindComponent<EquipmentUpsDialog>();
            await editor.InvokeAsync(() => editor.Instance.Tests.Add(new UpsTest { UpsEquipmentId = 42, TestedAt = day, BatteryTime = 20 }));
            await ApplyAndCheckLockAsync(editor);
        }
        else
        {
            var editor = dialogs.FindComponent<EquipmentSimDialog>();
            editor.WaitForAssertion(() => Assert.Equal("1234", editor.Instance.Secrets.Pin));
            await editor.InvokeAsync(() => editor.Find("input[value='1234']").InputAsync("4321"));
            await ApplyAndCheckLockAsync(editor);
        }

        Assert.True((await reference.Result.WaitAsync(TimeSpan.FromSeconds(3))).Canceled);
        await opening.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, fixture.Service.ComputerSaveCalls + fixture.Service.UpsWriteCalls + fixture.Service.SimWriteCalls);
    }

    private static async Task ApplyAndCheckLockAsync<T>(IRenderedComponent<T> editor) where T : IComponent
    {
        await editor.InvokeAsync(() => editor.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Применить").ClickAsync());
        var notice = Assert.Single(editor.FindAll(".mud-alert").Where(item => item.TextContent.Contains("Запись сохранена")));
        Assert.Null(notice.Closest("[inert]"));
        Assert.NotEmpty(editor.FindAll("[data-clay-edit-scope][inert]"));
        Assert.All(editor.FindAll("button").Where(button => button.TextContent.Trim() is "OK" or "Применить" or "Удалить"),
            button => Assert.True(button.HasAttribute("disabled")));
        await editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
    }
}
