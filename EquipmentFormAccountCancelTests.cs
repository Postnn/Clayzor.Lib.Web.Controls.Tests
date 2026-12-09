using System.Text.Json;
using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Изменение только пароля требует решения и защищает поздний ввод без сериализации секрета.</summary>
    [Theory]
    [InlineData("accepted")]
    [InlineData("denied")]
    [InlineData("stale")]
    public async Task AccountResetAdoptsCredentialOnlyWithCurrentSecureRevision(string outcome)
    {
        const string originalPassword = "fixture-opening-password";
        const string editedPassword = "fixture-local-password";
        const string freshPassword = "fixture-fresh-password";
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        var row = new EquipmentAccount { EquipmentId = 7, Login = "editor", Notes = "old" };
        fixture.Service.StoredAccounts.Add(row);
        fixture.Service.AccountOpeningSnapshot = new() { EquipmentId = 7, Login = "editor", Notes = "old", Password = originalPassword, ExpectedVersion = "v1" };
        fixture.Service.AccountFreshSnapshot = new() { EquipmentId = 7, Login = "editor", Notes = "fresh", Password = freshPassword, ExpectedVersion = "v2" };
        fixture.Service.DenyAccountReset = outcome == "denied";
        var metadata = new SensitiveModule(outcome == "stale");
        context.Services.AddSingleton<IJSRuntime>(new SensitiveRuntime(fixture.Js, metadata));
        context.JSInterop.Setup<bool>("clayDraftStore.replaceNestedEditorScope", _ => true).SetResult(true);
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenAccountDialogAsync", row);
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = dialogs.FindComponent<EquipmentAccountDialog>();
        editor.WaitForAssertion(() => Assert.Equal(originalPassword, editor.Instance.Password));
        await editor.InvokeAsync(() => editor.Find("input[type='password']").InputAsync(editedPassword));
        var cancel = editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
        dialogs.WaitForAssertion(() => Assert.Single(dialogs.FindComponents<ClayEditorCancelDialog>()));
        await dialogs.InvokeAsync(() => dialogs.FindComponent<ClayEditorCancelDialog>().FindAll("button")
            .Single(button => button.TextContent.Trim() == "Отменить мои изменения и загрузить из БД").ClickAsync());
        await cancel.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(outcome == "accepted" ? freshPassword : editedPassword, editor.Instance.Password);
        Assert.Equal(outcome == "accepted" ? "v2" : "v1", editor.Instance.OriginalVersion);
        var replacements = context.JSInterop.Invocations["clayDraftStore.replaceNestedEditorScope"];
        Assert.Equal(outcome == "denied" ? 0 : 1, replacements.Count);
        foreach (var call in replacements.Concat(context.JSInterop.Invocations["clayDraftStore.saveTyped"]))
            foreach (var value in call.Arguments.OfType<string>())
            {
                Assert.DoesNotContain(originalPassword, value);
                Assert.DoesNotContain(editedPassword, value);
                Assert.DoesNotContain(freshPassword, value);
            }
        await dialogs.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
        await opening.WaitAsync(TimeSpan.FromSeconds(4));
    }

    /// <summary>Принятая новая учётная запись после «Применить» редактируется и удаляется по сохранённому логину.</summary>
    [Theory]
    [InlineData("update")]
    [InlineData("cancel")]
    [InlineData("delete")]
    [InlineData("decline-delete")]
    [InlineData("stale-delete")]
    public async Task AccountApplyUsesSavedLoginForNextAction(string action)
    {
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        context.Services.AddSingleton(new Clayzor.Lib.Web.Settings.ClayDraftSettings { Enabled = false });
        fixture.Service.TrackNewAccountWrites = true;
        var presenceKey = TestAccountPresenceKey();
        context.Services.GetRequiredService<IConfiguration>()[Kesco.App.Web.Inventory.Services.EquipmentFormService.AccountPresenceKeySetting] = presenceKey;
        fixture.Service.AccountFreshSnapshot = new()
        {
            EquipmentId = 7, Login = "editor", Password = "fixture-secret", Notes = "первая", ExpectedVersion = "v2",
        };
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenAccountDialogAsync", (object?)null);
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = dialogs.FindComponent<EquipmentAccountDialog>();
        const string notes = "textarea[data-draft-key='account.notes']";
        Assert.Empty(editor.FindComponents<ClayPresencePanel>());
        Assert.Empty(editor.FindAll("button").Where(button => button.TextContent.Trim() == "Удалить"));
        await editor.InvokeAsync(() => editor.Find("input[data-draft-key='account.login']").InputAsync("editor"));
        await editor.InvokeAsync(() => editor.Find(notes).InputAsync("первая"));

        await editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Применить").ClickAsync());

        Assert.False(reference.Result.IsCompleted);
        Assert.Equal(1, fixture.Service.AddAccountCalls);
        Assert.Equal("editor", editor.Instance.OriginalLogin);
        Assert.Equal("v2", editor.Instance.OriginalVersion);
        var target = Assert.IsType<ClayPresenceTarget>(editor.FindComponent<ClayPresencePanel>().Instance.Target);
        Assert.Equal(fixture.Service.CreateAccountPresence(7, "editor", presenceKey)!.Key, target.Key);
        Assert.NotEqual(fixture.Service.CreateAccountPresence(7, "another", presenceKey)!.Key, target.Key);
        Assert.DoesNotContain("Не удалось получить сведения о присутствии", editor.Markup);
        Assert.True(editor.Find("input[data-draft-key='account.login']").HasAttribute("readonly"));
        await editor.InvokeAsync(() => editor.Find(notes).InputAsync("вторая"));
        if (action == "update")
            await editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync());
        else if (action == "cancel")
        {
            var pending = editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
            var prompt = dialogs.WaitForComponent<ClayEditorCancelDialog>();
            await prompt.InvokeAsync(() => prompt.FindAll("button").Single(button => button.TextContent.Trim() == "Закрыть без сохранения").ClickAsync());
            await pending;
        }
        else
        {
            fixture.Service.AccountOpeningSnapshot = action == "stale-delete"
                ? new EquipmentAccount { EquipmentId = 7, Login = "editor", ExpectedVersion = "v3" }
                : fixture.Service.AccountFreshSnapshot;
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
                Assert.Equal("вторая", editor.Instance.Notes);
                if (action == "stale-delete") Assert.Contains("Учётная запись изменилась", editor.Markup);
                await dialogs.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
            }
        }
        await opening.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Null(await target.AuthorizeAsync((await new TestAuthenticationStateProvider().GetAuthenticationStateAsync()).User, default));
        Assert.Equal(1, fixture.Service.AddAccountCalls);
        if (action == "update")
        {
            var updated = Assert.Single(fixture.Service.AccountUpdates);
            Assert.Equal((7, "editor", "v2", "вторая"), (updated.EquipmentId, updated.Login, updated.ExpectedVersion, updated.Notes));
        }
        else Assert.Empty(fixture.Service.AccountUpdates);
        if (action == "delete")
        {
            var removed = Assert.Single(fixture.Service.AccountDeletes);
            Assert.Equal((7, "editor", "v2"), (removed.EquipmentId, removed.Login, removed.ExpectedVersion));
            Assert.Empty(fixture.Service.StoredAccounts);
        }
        else
        {
            Assert.Empty(fixture.Service.AccountDeletes);
            Assert.Equal(action == "update" ? "вторая" : "первая", Assert.Single(fixture.Service.StoredAccounts).Notes);
        }
    }

    /// <summary>Сбой перечитывания не оставляет активный ввод и не отбрасывает уже доставленное позднее поле.</summary>
    [Theory]
    [InlineData("none")]
    [InlineData("sql")]
    [InlineData("reread")]
    [InlineData("secret")]
    public async Task AccountCommittedWithoutBaselineProtectsLateInput(string late)
    {
        var fixture = CreateFixture(network: true);
        await using var context = fixture.Context;
        context.Services.AddSingleton(new Clayzor.Lib.Web.Settings.ClayDraftSettings { Enabled = false });
        fixture.Service.TrackNewAccountWrites = true;
        fixture.Service.WaitAfterAccountInsert = late is "sql" or "secret"
            ? new(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        fixture.Service.WaitDuringAccountReread = late == "reread"
            ? new(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenAccountDialogAsync", (object?)null);
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = dialogs.FindComponent<EquipmentAccountDialog>();
        const string notes = "textarea[data-draft-key='account.notes']";
        await editor.InvokeAsync(() => editor.Find("input[data-draft-key='account.login']").InputAsync("editor"));
        await editor.InvokeAsync(() => editor.Find(notes).InputAsync("отправленный ввод"));
        var apply = editor.InvokeAsync(() => editor.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Применить").ClickAsync());
        if (fixture.Service.WaitAfterAccountInsert is { } sql)
        {
            await fixture.Service.AccountInsertStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            if (late == "secret")
                await editor.InvokeAsync(() => editor.Find("input[type='password']").InputAsync("fixture-late-password"));
            else
                await editor.InvokeAsync(() => editor.Find(notes).InputAsync("поздний ввод"));
            sql.TrySetResult();
        }
        else if (fixture.Service.WaitDuringAccountReread is { } read)
        {
            await fixture.Service.AccountRereadStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await editor.InvokeAsync(() => editor.Instance.Notes = "поздний ввод");
            read.TrySetResult();
        }
        await apply.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Contains("Запись сохранена", editor.Markup);
        Assert.NotNull(editor.Find(notes).Closest("[inert]"));
        Assert.All(editor.FindAll("button").Where(button => button.TextContent.Trim() is "OK" or "Применить" or "Удалить"),
            button => Assert.True(button.HasAttribute("disabled")));
        Assert.False(reference.Result.IsCompleted);
        Assert.Equal(1, fixture.Service.AddAccountCalls);
        if (late == "none")
            await editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
        else
        {
            var pending = editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
            var prompt = dialogs.WaitForComponent<ClayEditorCancelDialog>();
            Assert.False(prompt.Instance.AllowReset);
            await prompt.InvokeAsync(() => prompt.FindAll("button").Single(button => button.TextContent.Trim() == "Оставить окно открытым").ClickAsync());
            await pending;
            Assert.False(reference.Result.IsCompleted);
            if (late == "secret") Assert.Equal("fixture-late-password", editor.Instance.Password);
            else Assert.Equal("поздний ввод", editor.Instance.Notes);

            var close = editor.InvokeAsync(() => editor.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
            var discard = dialogs.WaitForComponent<ClayEditorCancelDialog>();
            await discard.InvokeAsync(() => discard.FindAll("button").Single(button => button.TextContent.Trim() == "Закрыть без сохранения").ClickAsync());
            await close;
        }

        await opening.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, fixture.Service.AddAccountCalls);
        Assert.Empty(fixture.Service.AccountUpdates);
        Assert.Empty(fixture.Service.AccountDeletes);
        Assert.Equal("отправленный ввод", Assert.Single(fixture.Service.StoredAccounts).Notes);
    }

    private sealed partial class FakeEquipmentFormService
    {
        internal EquipmentAccount? AccountOpeningSnapshot { get; set; }
        internal EquipmentAccount? AccountFreshSnapshot { get; set; }
        internal bool DenyAccountReset { get; set; }
        internal bool TrackNewAccountWrites { get; set; }
        internal TaskCompletionSource? WaitAfterAccountInsert { get; set; }
        internal TaskCompletionSource? WaitDuringAccountReread { get; set; }
        internal TaskCompletionSource AccountInsertStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource AccountRereadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal List<EquipmentAccount> AccountUpdates { get; } = [];
        internal List<EquipmentAccount> AccountDeletes { get; } = [];

        public override Task UpdateAccountAsync(EquipmentAccount account)
        {
            if (!TrackNewAccountWrites) return base.UpdateAccountAsync(account);
            AccountUpdates.Add(account);
            StoredAccounts.RemoveAll(row => row.Login == account.Login);
            StoredAccounts.Add(account);
            return Task.CompletedTask;
        }

        public override Task DeleteAccountAsync(EquipmentAccount account)
        {
            if (!TrackNewAccountWrites) return base.DeleteAccountAsync(account);
            AccountDeletes.Add(account);
            StoredAccounts.RemoveAll(row => row.Login == account.Login);
            return Task.CompletedTask;
        }

        public override Task<EquipmentAccount> GetAccountEditSnapshotAsync(int equipmentId, string login) =>
            AccountOpeningSnapshot is { } snapshot ? Task.FromResult(snapshot) : base.GetAccountEditSnapshotAsync(equipmentId, login);

        public override async Task<EquipmentAccount?> ReadAccountEditorResetAsync(int equipmentId, string? originalLogin, int employeeId, CancellationToken ct)
        {
            Assert.Equal((7, "editor", 4), (equipmentId, originalLogin, employeeId));
            if (DenyAccountReset) throw new UnauthorizedAccessException("fixture");
            AccountRereadStarted.TrySetResult();
            if (WaitDuringAccountReread is { } pending) await pending.Task.WaitAsync(ct);
            return AccountFreshSnapshot;
        }
    }

    private sealed class SensitiveModule(bool becomesStale) : IJSObjectReference
    {
        private int _checks;

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, default, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            var json = identifier switch
            {
                "watchTransientSensitiveInputs" => "true",
                "readTransientSensitiveInputs" => """{"Revision":1,"Dirty":true,"Composing":false}""",
                "freezeTransientSensitiveInputs" => "1",
                "transientSensitiveFreezeIsCurrent" => ++_checks == 1 || !becomesStale ? "true" : "false",
                _ => null,
            };
            return new(json is null ? default! : JsonSerializer.Deserialize<T>(json)!);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SensitiveRuntime(IJSRuntime inner, IJSObjectReference module) : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, default, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            identifier == "import" && args is { Length: 1 } &&
            Equals(args[0], "./_content/Clayzor/js/clayTransientSensitiveInputs.js")
                ? new((T)(object)module)
                : inner.InvokeAsync<T>(identifier, cancellationToken, args);
    }
}
