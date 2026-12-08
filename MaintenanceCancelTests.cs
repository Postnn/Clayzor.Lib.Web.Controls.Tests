using Bunit;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Inventory.Components.Pages.Maintenance;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using Xunit;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class MaintenanceTests
{
    [Theory]
    [InlineData("continue")]
    [InlineData("close")]
    [InlineData("reset")]
    public async Task RecoveredUnsentQuestionSupportsThreeCancelChoices(string choice)
    {
        await using var context = CreateContext(out var db, restoredConfirmation: 17);
        SetConfirmationCancelRevision(context);
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<MaintenancePage>();
        page.WaitForAssertion(() => Assert.Contains("Отменить вопрос", page.Markup));
        var readsBefore = db.ListFilters.Count;
        await SelectConfirmationCancelAsync(dialogs, page, choice);

        Assert.Equal(choice == "reset" ? readsBefore + 1 : readsBefore, db.ListFilters.Count);
        Assert.Equal(choice == "continue", page.Markup.Contains("Отменить вопрос", StringComparison.Ordinal));
        var replacements = context.JSInterop.Invocations["clayDraftStore.replaceEditorScope"];
        if (choice == "continue") Assert.Empty(replacements);
        else
        {
            var replace = Assert.Single(replacements);
            Assert.Equal("confirmation", replace.Arguments[1]);
            Assert.Equal(29L, replace.Arguments[2]);
            Assert.Null(replace.Arguments[3]);
        }
        await AssertNoCancellationWriteAsync(db, context);
    }

    [Theory]
    [InlineData("role")]
    [InlineData("owner")]
    [InlineData("missing")]
    [InlineData("read-failure")]
    [InlineData("late")]
    public async Task RecoveredQuestionResetRequiresFreshPermissionWorkAndMatchingRevision(string mode)
    {
        await using var context = CreateContext(out var db, restoredConfirmation: 17);
        SetConfirmationCancelRevision(context, mode != "late");
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<MaintenancePage>();
        page.WaitForAssertion(() => Assert.Contains("Отменить вопрос", page.Markup));
        db.HasRole = mode != "role";
        db.EmployeeId = mode == "owner" ? 8 : 4;
        db.HidePendingWork = mode == "missing";
        db.FailListRead = mode == "read-failure";

        await SelectConfirmationCancelAsync(dialogs, page, "reset");

        Assert.Contains("Отменить вопрос", page.Markup);
        Assert.Equal(mode == "late" ? 1 : 0, context.JSInterop.Invocations["clayDraftStore.replaceEditorScope"].Count);
        await AssertNoCancellationWriteAsync(db, context);
    }

    [Theory]
    [InlineData("continue", false)]
    [InlineData("close", true)]
    [InlineData("reset", false)]
    public async Task MaintenanceNavigationUsesConfirmationScopeWithoutForcingAReload(string choice, bool leaves)
    {
        var navigation = new MaintenanceGuardNavigation();
        await using var context = CreateContext(out var db, restoredConfirmation: 17, navigation: navigation);
        SetConfirmationCancelRevision(context);
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<MaintenancePage>();
        page.WaitForAssertion(() => Assert.Contains("Отменить вопрос", page.Markup));
        var navigating = page.InvokeAsync(() => navigation.CanNavigateAsync("http://localhost/Inventory"));
        await PickConfirmationCancelAsync(dialogs, choice, leaving: true);

        Assert.Equal(leaves, await navigating.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("http://localhost/Maintenance", navigation.Uri);
        Assert.Equal(choice == "continue" ? 0 : 1, context.JSInterop.Invocations["clayDraftStore.replaceEditorScope"].Count);
        Assert.Equal(leaves ? 1 : 0, context.JSInterop.Invocations["clayDraftStore.closeRam"].Count);
        await AssertNoCancellationWriteAsync(db, context);
    }

    [Fact]
    public async Task MaintenanceStaysOnPageUntilDraftDeletionIsConfirmed()
    {
        var navigation = new MaintenanceGuardNavigation();
        await using var context = CreateContext(out var db, navigation: navigation);
        var allowDelete = false;
        context.JSInterop.SetupVoid("clayDraftStore.closeRam", _ => !allowDelete)
            .SetException(new Microsoft.JSInterop.JSException("delete transaction aborted"));
        context.JSInterop.SetupVoid("clayDraftStore.closeRam", _ => allowDelete).SetVoidResult();
        var page = context.Render<MaintenancePage>();
        page.WaitForAssertion(() => Assert.False(Action(page).Instance.Disabled));

        Assert.False(await page.InvokeAsync(() => navigation.CanNavigateAsync("http://localhost/Inventory")));
        Assert.Contains("Повторите переход", page.Markup);
        Assert.True(Action(page).Instance.Disabled);

        allowDelete = true;
        Assert.True(await page.InvokeAsync(() => navigation.CanNavigateAsync("http://localhost/Inventory")));
        Assert.Equal(2, context.JSInterop.Invocations["clayDraftStore.closeRam"].Count);
        Assert.Equal(0, db.InsertCount);
    }

    [Fact]
    public async Task DiscardedQuestionScopeCanBeOpenedForNextConfirmation()
    {
        await using var context = CreateContext(out var db, restoredConfirmation: 17);
        SetConfirmationCancelRevision(context);
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<MaintenancePage>();
        page.WaitForAssertion(() => Assert.Contains("Отменить вопрос", page.Markup));
        await SelectConfirmationCancelAsync(dialogs, page, "close");

        var opening = ClickConfirmation(page);
        dialogs.WaitForAssertion(() => Assert.Contains("Нет", dialogs.Markup));
        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Нет").ClickAsync());
        await opening.WaitAsync(TimeSpan.FromSeconds(5));

        var open = Assert.Single(context.JSInterop.Invocations["clayDraftStore.openScope"]);
        Assert.Equal("confirmation", open.Arguments[1]);
        await AssertNoCancellationWriteAsync(db, context, allowQuestionSave: true);
    }

    private static void SetConfirmationCancelRevision(BunitContext context, bool accepts = true)
    {
        context.JSInterop.Setup<ClayDraftEditorScopeState>("clayDraftStore.readEditorScope", _ => true)
            .SetResult(new ClayDraftEditorScopeState(29, false));
        context.JSInterop.Setup<bool>("clayDraftStore.replaceEditorScope", _ => true).SetResult(accepts);
    }

    private static async Task SelectConfirmationCancelAsync(IRenderedComponent<MudDialogProvider> dialogs,
        IRenderedComponent<MaintenancePage> page, string choice)
    {
        var cancel = page.InvokeAsync(() => RecoveryButton(page, "Отменить вопрос").ClickAsync(new MouseEventArgs()));
        await PickConfirmationCancelAsync(dialogs, choice);
        await cancel.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static Task PickConfirmationCancelAsync(IRenderedComponent<MudDialogProvider> dialogs, string choice, bool leaving = false)
    {
        var label = choice == "continue" ? "Оставить вопрос" :
            choice == "close" ? (leaving ? "Отменить вопрос и уйти" : "Отменить вопрос") : "Отменить вопрос и обновить список";
        dialogs.WaitForAssertion(() =>
        {
            Assert.Contains(label, dialogs.Markup);
            Assert.Contains("Подтверждение выполнения ещё не отправлено", dialogs.Markup);
            Assert.DoesNotContain("Изменения ещё не сохранены", dialogs.Markup);
        });
        return dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(button => button.TextContent.Trim() == label).ClickAsync());
    }

    private static Task AssertNoCancellationWriteAsync(MaintenanceConnection db, BunitContext context, bool allowQuestionSave = false) =>
        context.Renderer.Dispatcher.InvokeAsync(() =>
        {
            Assert.Equal(0, db.InsertCount);
            Assert.DoesNotContain(context.JSInterop.Invocations, call => call.Identifier is
                "clayDraftStore.discardScope" or "clayDraftStore.discard");
            Assert.DoesNotContain(context.JSInterop.Invocations["clayDraftStore.saveTypedScope"],
                call => !allowQuestionSave || !Equals(call.Arguments[1], "confirmation"));
        });

    private sealed class MaintenanceGuardNavigation : NavigationManager
    {
        public MaintenanceGuardNavigation() => Initialize("http://localhost/", "http://localhost/Maintenance");

        protected override void SetNavigationLockState(bool value) { }

        public Task<bool> CanNavigateAsync(string target) =>
            NotifyLocationChangingAsync(target, null, false).AsTask();
    }
}
