using System.Reflection;
using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Фикстура существующего завершения после подтверждённой записи, без выполнения записи.</summary>
public sealed class SimFmtnParentDiagnosticTests
{
    /// <summary>После подтверждённой операции совместимое окно обновляется и с legacy-параметрами.</summary>
    [Theory]
    [InlineData("save", false)]
    [InlineData("save", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    [InlineData("rename", false)]
    [InlineData("rename", true)]
    [InlineData("applyRename", true)]
    public async Task CompletionRefreshesCompatibleOpener(string outcome, bool parentContext)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.Setup<bool?>("clayModelEquipmentForm.refreshOpener", call =>
            parentContext ? call.Arguments.Count == 1 && Equals(call.Arguments[0], true) : call.Arguments.Count == 0)
            .SetResult(true);
        var navigation = new FakeNavigationManager();
        const string existing = "00123456789";
        const string replacement = "00123456790";
        var parent = parentContext ? "&parentidp=page-proof-absent&parentId=7&parentName=inventory" : "";
        navigation.NavigateTo($"http://localhost/Equipment/SIM_FMTN?id={existing}{parent}");
        var page = new SimFmtnForm { Id = existing };
        try
        {
            if (parentContext)
            {
                page.ParentPage = "page-proof-absent";
                page.ParentId = "7";
                page.ParentName = "inventory";
            }
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(SimFmtnForm);
            type.GetProperty("JS", flags)!.SetValue(page, context.JSInterop.JSRuntime);
            type.GetProperty("Navigation", flags)!.SetValue(page, navigation);
            if (outcome != "delete")
                type.GetField("_original", flags)!.SetValue(page,
                    new SimFmtn { Prefix = outcome is "rename" or "applyRename" ? replacement : existing });

            var method = outcome == "delete" ? "CompleteAsync" : outcome == "applyRename" ? "ApplyAndReloadAsync" : "CompleteSaveAsync";
            await (Task)type.GetMethod(method, flags)!.Invoke(page, null)!;

            var refresh = Assert.Single(context.JSInterop.Invocations["clayModelEquipmentForm.refreshOpener"]);
            Assert.Equal(parentContext ? new object[] { true } : [], refresh.Arguments);
            Assert.Equal(outcome is "rename" or "applyRename" ? 0 : 1, context.JSInterop.Invocations["clayModelEquipmentForm.close"].Count);
            if (outcome is "rename" or "applyRename")
            {
                Assert.Equal(outcome=="rename",type.GetField("_closeAfterNavigation",flags)!.GetValue(page));
                var query = QueryHelpers.ParseQuery(new Uri(navigation.Uri).Query);
                Assert.Equal(replacement, query["id"].ToString());
                if (parentContext) Assert.Equal("page-proof-absent", query["parentidp"].ToString());
            }
        }
        finally { await page.DisposeAsync(); }
    }

    /// <summary>Нет совместимого родителя — подтверждённая запись не скрывает предупреждение закрытием.</summary>
    [Fact]
    public async Task LegacyParentWithoutRefreshCanStayOnTheResult()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.Setup<bool?>("clayModelEquipmentForm.refreshOpener",
            call => call.Arguments.Count == 1 && Equals(call.Arguments[0], true)).SetResult(null);
        context.Services.AddMudServices();
        var provider = context.Render<MudDialogProvider>();
        await using var page = new SimFmtnForm { ParentPage = "legacy", Id = "00123456789" };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(SimFmtnForm);
        type.GetProperty("JS", flags)!.SetValue(page, context.JSInterop.JSRuntime);
        type.GetProperty("Dialogs", flags)!.SetValue(page, context.Services.GetRequiredService<IDialogService>());
        var action = (Task)type.GetMethod("CompleteAsync", flags)!.Invoke(page, null)!;
        provider.WaitForAssertion(() => Assert.Contains("Обновите его вручную.", provider.FindComponent<ConfirmDialog>().Markup));
        await provider.InvokeAsync(() => provider.FindComponent<ConfirmDialog>().FindAll("button")
            .Single(button => button.TextContent.Trim() == "Нет").ClickAsync());
        await action.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
    }

    /// <summary>Смена карточки во время подтверждения удаление не отправляет.</summary>
    [Fact]
    public async Task DeleteConfirmationDoesNotOutliveItsCard()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        var provider = context.Render<MudDialogProvider>();
        context.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam", _ => true)
            .SetResult(new ClayDraftRestore("fmtn-test", false, 1, null));
        await using var drafts = new ClayDraftService(context.JSInterop.JSRuntime);
        await using var registration = await drafts.RegisterRamHandleAsync("form", "7", "4", 1, ".fixture", Guid.NewGuid());
        var page = new SimFmtnForm { Id = "00123456789" };
        try
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Type type = typeof(SimFmtnForm);
            type.GetProperty("Dialogs", flags)!.SetValue(page, context.Services.GetRequiredService<IDialogService>());
            type.GetProperty("JS", flags)!.SetValue(page, context.JSInterop.JSRuntime);
            type.BaseType!.GetProperty("Loading", flags)!.SetValue(page, false);
            type.BaseType.GetField("_registration", flags)!.SetValue(page, registration);
            type.GetField("_access", flags)!.SetValue(page, new SimFmtnAccess { CanDelete = true });
            type.GetField("_original", flags)!.SetValue(page, new SimFmtn { Prefix = page.Id, ShortNumber = "5101" });
            var action = (Task)type.GetMethod("DeleteAsync", flags)!.Invoke(page, null)!;
            provider.WaitForAssertion(() => Assert.Contains("Вы уверены, что хотите удалить информацию о FMTN?", provider.FindComponent<ConfirmDialog>().Markup));
            page.Id = "00123456790";
            await provider.InvokeAsync(() => provider.FindComponent<ConfirmDialog>().FindAll("button")
                .Single(button => button.TextContent.Trim() == "Да").ClickAsync());
            await action.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Empty(context.JSInterop.Invocations["clayDraftStore.getRestoreReadiness"]);
        }
        finally { await page.DisposeAsync(); }
    }
}
