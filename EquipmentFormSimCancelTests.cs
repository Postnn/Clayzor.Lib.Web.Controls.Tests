using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Clayzor.Lib.Web.DBSelect.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Сброс SIM открывает свежую версию и принимает PIN только в памяти.</summary>
    [Theory]
    [InlineData("accepted")]
    [InlineData("unavailable")]
    [InlineData("stale")]
    public async Task SimResetKeepsSecretsLocalAndRequiresCurrentRevision(string outcome)
    {
        var fixture = CreateFixture(sim: true);
        await using var context = fixture.Context;
        context.Services.AddSingleton(new MobileContractSelectDataSource(CreateDb()));
        context.Services.AddSingleton(new PersonalDataPersonSelectDataSource(CreateDb()));
        var original = new EquipmentSimCard
        {
            EquipmentId = 7, PhoneNumber = "79000000001", ActivatedAtUtc = new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc),
            EditorVersion = "v1", Secrets = new EquipmentSimSecrets { Pin = "1234" },
        };
        fixture.Service.SimEditorSnapshot = original;
        if (outcome != "unavailable")
            fixture.Service.SimResetSnapshot = new EquipmentSimCard
            {
                EquipmentId = 7, PhoneNumber = original.PhoneNumber, ActivatedAtUtc = original.ActivatedAtUtc.AddHours(1),
                EditorVersion = "v2", Secrets = new EquipmentSimSecrets { Pin = "9876" },
            };
        context.Services.AddSingleton<IJSRuntime>(new SensitiveRuntime(fixture.Js, new SensitiveModule(outcome == "stale")));
        context.JSInterop.Setup<bool>("clayDraftStore.replaceNestedEditorScope", _ => true).SetResult(true);
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        SetPrivate(page.Instance, "_simCards", new List<EquipmentSimCard> { original });
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenSimDialogAsync");
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        dialogs.WaitForAssertion(() => Assert.Single(dialogs.FindComponents<EquipmentSimDialog>()));
        var editor = dialogs.FindComponent<EquipmentSimDialog>();
        editor.WaitForAssertion(() => Assert.Equal("1234", editor.Instance.Secrets.Pin));
        var pin = editor.Find("input[value='1234']");
        Assert.Equal("text", pin.GetAttribute("type"));
        Assert.NotNull(pin.Closest("[data-draft-exclude]"));
        Assert.Null(pin.Closest("[data-draft-key]"));
        await editor.InvokeAsync(() => pin.InputAsync("4567"));
        var cancel = editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
        dialogs.WaitForAssertion(() => Assert.Single(dialogs.FindComponents<ClayEditorCancelDialog>()));
        await dialogs.InvokeAsync(() => dialogs.FindComponent<ClayEditorCancelDialog>().FindAll("button")
            .Single(button => button.TextContent.Trim() == "Отменить мои изменения и загрузить из БД").ClickAsync());
        await cancel.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(outcome == "accepted" ? "9876" : "4567", editor.Instance.Secrets.Pin);
        Assert.Equal(outcome == "accepted" ? "v2" : "v1", editor.Instance.OriginalVersion);
        var replacements = context.JSInterop.Invocations["clayDraftStore.replaceNestedEditorScope"];
        Assert.Equal(outcome == "unavailable" ? 0 : 1, replacements.Count);
        foreach (var item in replacements.Concat(context.JSInterop.Invocations["clayDraftStore.saveTyped"]))
            foreach (var text in item.Arguments.OfType<string>())
            {
                Assert.DoesNotContain("\"Pin\"", text);
                Assert.DoesNotContain("\"Secrets\"", text);
            }
        await dialogs.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
        await opening.WaitAsync(TimeSpan.FromSeconds(4));
    }

    /// <summary>Отмена сразу после успешной загрузки SIM не создаёт ложный пользовательский черновик.</summary>
    [Theory]
    [InlineData("Отмена", false)]
    [InlineData("OK", false)]
    [InlineData("OK", true)]
    public async Task SimWithoutEdits_ClosesWithoutWriting(string action, bool changedPin)
    {
        var fixture = CreateFixture(sim: true);
        await using var context = fixture.Context;
        context.JSInterop.Setup<bool>("clayDraftStore.replaceNestedEditorScope", _ => true).SetResult(true);
        context.Services.AddSingleton(new MobileContractSelectDataSource(CreateDb(
            Script.Rows(Script.Row(("КодДокумента", 10), ("ДоговорНазвание", "CLAY_TEST"), ("ТипЛицаЗаказчика", 0))))));
        context.Services.AddSingleton(new PersonalDataPersonSelectDataSource(CreateDb()));
        var original = new EquipmentSimCard
        {
            EquipmentId = 7, PhoneNumber = "79000000001", ContractId = 10,
            ActivatedAtUtc = new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc),
            EditorVersion = "v1", Secrets = new EquipmentSimSecrets { Pin = "1234" },
        };
        fixture.Service.SimEditorSnapshot = original;
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        SetPrivate(page.Instance, "_simCards", new List<EquipmentSimCard> { original });
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenSimDialogAsync");
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = dialogs.FindComponent<EquipmentSimDialog>();
        editor.WaitForAssertion(() => Assert.Equal("1234", editor.Instance.Secrets.Pin));
        editor.WaitForAssertion(() => Assert.False(editor.FindAll("button")
            .Single(button => button.TextContent.Trim() == "OK").HasAttribute("disabled")));
        editor.WaitForAssertion(() => Assert.False(editor.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Отмена").HasAttribute("disabled")));

        var openingState = (string?)typeof(EquipmentEditorDialogBase<EquipmentSimDialogResult>)
            .GetField("_openingDraftState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(editor.Instance);
        Assert.Equal(openingState, editor.Instance.EditorContext!.CaptureDraftState());

        if (changedPin)
            await editor.InvokeAsync(() => editor.Find("input[value='1234']").InputAsync("4567"));
        await editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == action).ClickAsync());
        Assert.Equal(changedPin ? 1 : 0, fixture.Service.SimWriteCalls);

        Assert.Empty(dialogs.FindComponents<ClayEditorCancelDialog>());
        Assert.Equal(!changedPin, (await reference.Result.WaitAsync(TimeSpan.FromSeconds(3))).Canceled);
        await opening.WaitAsync(TimeSpan.FromSeconds(3));
    }

    /// <summary>Принятая новая SIM меняет режим ADD на EDIT; прежняя SIM не списывается повторно.</summary>
    [Theory]
    [InlineData("update")]
    [InlineData("cancel")]
    [InlineData("delete")]
    [InlineData("decline-delete")]
    [InlineData("stale-delete")]
    public async Task SimApplyUsesSavedVersionForNextAction(string action)
    {
        var fixture = CreateFixture(sim: true);
        await using var context = fixture.Context;
        context.Services.AddSingleton(new Clayzor.Lib.Web.Settings.ClayDraftSettings { Enabled = false });
        context.Services.AddSingleton(new MobileContractSelectDataSource(CreateDb(
            Script.Rows(Script.Row(("КодДокумента", 10), ("ДоговорНазвание", "CLAY_TEST"), ("ТипЛицаЗаказчика", 0))))));
        context.Services.AddSingleton(new PersonalDataPersonSelectDataSource(CreateDb()));
        fixture.Service.TrackNewSimWrites = true;
        fixture.Service.NextSimDuplicate = 77;
        var activation = new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);
        fixture.Service.SimResetSnapshot = new EquipmentSimCard
        {
            EquipmentId = 7, PhoneNumber = "79000000001", ContractId = 10, ActivatedAtUtc = activation,
            EditorVersion = "sim-v2", Secrets = new EquipmentSimSecrets { Pin = "1234" },
        };
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenSimDialogAsync");
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = dialogs.FindComponent<EquipmentSimDialog>();
        editor.WaitForAssertion(() => Assert.False(editor.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Применить").HasAttribute("disabled")));
        Assert.Empty(editor.FindComponents<ClayPresencePanel>());
        Assert.Empty(editor.FindAll("button").Where(button => button.TextContent.Trim() == "Удалить"));
        await editor.InvokeAsync(() =>
        {
            editor.Instance.PhoneNumber = "79000000001";
            editor.Instance.ContractId = 10;
            editor.Instance.ActivatedDate = activation.Date;
            editor.Instance.ActivatedTime = TimeSpan.FromHours(11);
            editor.Instance.Secrets.Pin = "1234";
        });
        var apply = editor.InvokeAsync(() => editor.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Применить").ClickAsync());
        var duplicate = dialogs.WaitForComponent<ConfirmDialog>();
        Assert.Contains("SIM #77", duplicate.Instance.Message);
        await duplicate.InvokeAsync(() => duplicate.FindAll("button").Single(button => button.TextContent.Trim() == "Да").ClickAsync());
        await apply.WaitAsync(TimeSpan.FromSeconds(4));

        Assert.False(reference.Result.IsCompleted);
        Assert.True(editor.Instance.HasExisting);
        Assert.Equal("sim-v2", editor.Instance.OriginalVersion);
        var target = Assert.IsType<ClayPresenceTarget>(editor.FindComponent<ClayPresencePanel>().Instance.Target);
        Assert.Equal(fixture.Service.CreateSimPresence(7)!.Key, target.Key);
        Assert.NotEqual(fixture.Service.CreateSimPresence(8)!.Key, target.Key);
        Assert.Equal("1234", editor.Instance.Secrets.Pin);
        var first = Assert.Single(fixture.Service.SimSubmissions);
        Assert.Equal((EquipmentSimWriteMode.Add, null, (int?)77), (first.Mode, first.Version, first.Duplicate));
        await editor.InvokeAsync(() => editor.Find("input[value='1234']").InputAsync("4321"));

        if (action == "update")
            await editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync());
        else if (action == "cancel")
        {
            await editor.InvokeAsync(() => editor.Instance.ActivatedTime = TimeSpan.FromHours(12));
            var pending = editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
            var prompt = dialogs.WaitForComponent<ClayEditorCancelDialog>();
            await prompt.InvokeAsync(() => prompt.FindAll("button").Single(button => button.TextContent.Trim() == "Закрыть без сохранения").ClickAsync());
            await pending;
        }
        else
        {
            if (action == "stale-delete")
                fixture.Service.SimEditorSnapshot!.EditorVersion = "sim-v3";
            var pending = editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync());
            if (action != "stale-delete")
            {
                var confirm = dialogs.WaitForComponent<ConfirmDialog>();
                await confirm.InvokeAsync(() => confirm.FindAll("button")
                    .Single(button => button.TextContent.Trim() == (action == "delete" ? "Да" : "Нет")).ClickAsync());
            }
            await pending;
            if (action != "delete")
            {
                Assert.False(reference.Result.IsCompleted);
                Assert.Equal("4321", editor.Instance.Secrets.Pin);
                if (action == "stale-delete") Assert.Contains("Сведения SIM изменились", editor.Markup);
                await dialogs.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
            }
        }
        await opening.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Null(await target.AuthorizeAsync((await new TestAuthenticationStateProvider().GetAuthenticationStateAsync()).User, default));
        Assert.Equal(action == "update" ? 2 : 1, fixture.Service.SimSubmissions.Count);
        if (action == "update")
        {
            var second = fixture.Service.SimSubmissions[1];
            Assert.Equal((EquipmentSimWriteMode.Edit, "sim-v2", (int?)null), (second.Mode, second.Version, second.Duplicate));
            Assert.Equal(7, second.Record.EquipmentId);
            Assert.Equal("4321", second.Record.Secrets.Pin);
        }
        if (action == "delete") Assert.Equal((7, "sim-v2"), Assert.Single(fixture.Service.SimDeletes));
        else Assert.Empty(fixture.Service.SimDeletes);
    }

    private sealed partial class FakeEquipmentFormService
    {
        internal EquipmentSimCard? SimResetSnapshot { get; set; }
        internal bool TrackNewSimWrites { get; set; }
        internal int? NextSimDuplicate { get; set; }
        internal List<(EquipmentSimCard Record, EquipmentSimWriteMode Mode, string? Version, int? Duplicate)> SimSubmissions { get; } = [];
        internal List<(int Id, string? Version)> SimDeletes { get; } = [];

        public override Task<(EquipmentSimCard Snapshot, int CustomerType)?> ReadSimEditorResetAsync(
            int equipmentId, bool expectedExisting, int employeeId, CancellationToken ct)
        {
            Assert.Equal((7, true, 4), (equipmentId, expectedExisting, employeeId));
            return Task.FromResult<(EquipmentSimCard Snapshot, int CustomerType)?>(SimResetSnapshot is { } snapshot
                ? (snapshot, 0) : null);
        }
    }
}
