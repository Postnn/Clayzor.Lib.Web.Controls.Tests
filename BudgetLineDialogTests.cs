using Bunit;
using Clayzor.Lib.Entities.BudgetLines;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.BudgetLines.Components.Pages;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки компактного редактора статьи из меню дерева.</summary>
public sealed class BudgetLineDialogTests
{
    private static BunitContext Create()
    {
        var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        return ctx;
    }

    [Fact]
    public async Task RenameHasOneFieldAndCommitsTrimmedName()
    {
        await using var ctx = Create();
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        var received = "";
        var reference = await provider.InvokeAsync(() => dialogs.ShowAsync<BudgetLineDialog>("Редактирование",
            new DialogParameters<BudgetLineDialog>
            {
                { x => x.Row, new BudgetLine { Id = 7, Name = "Было" } },
                { x => x.Action, BudgetLineAction.Edit },
                { x => x.Apply, (Func<string, Task>)(name => { received = name.Trim(); return Task.CompletedTask; }) }
            }));
        var actions = provider.WaitForComponent<ClayDialogActions>();
        Assert.Equal(["OK", "Отмена"], actions.FindAll("button").Select(x => x.TextContent.Trim()));
        Assert.Single(provider.FindAll("input"));
        Assert.Empty(provider.FindComponents<ClayEditorToolbar>());
        Assert.True(actions.FindAll("button")[0].HasAttribute("disabled"));
        await provider.Find("input").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "  Стало  " });
        Assert.False(actions.FindAll("button")[0].HasAttribute("disabled"));
        await actions.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        Assert.Equal("Стало", received);
        Assert.True((await reference.Result.WaitAsync(TimeSpan.FromSeconds(4)))!.Data is true);
    }

    [Fact]
    public async Task UnknownOutcomePreventsDuplicateAndDeleteUsesSafeCommands()
    {
        await using var ctx = Create();
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        var calls = 0;
        var reference = await provider.InvokeAsync(() => dialogs.ShowAsync<BudgetLineDialog>("Редактирование",
            new DialogParameters<BudgetLineDialog>
            {
                { x => x.Row, new BudgetLine { Id = 7, Name = "Было" } },
                { x => x.Action, BudgetLineAction.Edit },
                { x => x.Apply, (Func<string, Task>)(_ => { calls++; throw SqlExceptionFactory.Create(-2); }) }
            }));
        var actions = provider.WaitForComponent<ClayDialogActions>();
        await provider.Find("input").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Стало" });
        await actions.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        Assert.Equal(1, calls);
        Assert.True(reference.Result.IsCompleted == false);
        Assert.True(actions.Instance.ConfirmDisabled);
        await provider.InvokeAsync(() => actions.Instance.OnConfirm.InvokeAsync());
        Assert.Equal(1, calls);
        await provider.InvokeAsync(() => reference.Close(DialogResult.Cancel()));

        reference = await provider.InvokeAsync(() => dialogs.ShowAsync<BudgetLineDialog>("Удаление",
            new DialogParameters<BudgetLineDialog>
            {
                { x => x.Row, new BudgetLine { Id = 8, Name = "Удаляемая" } },
                { x => x.Action, BudgetLineAction.Delete },
                { x => x.Apply, (Func<string, Task>)(_ => Task.CompletedTask) }
            }));
        actions = provider.WaitForComponent<ClayDialogActions>();
        Assert.Empty(provider.FindAll("input"));
        Assert.Equal(["Удалить", "Отмена"], actions.FindAll("button").Select(x => x.TextContent.Trim()));
        await actions.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        Assert.True((await reference.Result.WaitAsync(TimeSpan.FromSeconds(4)))!.Data is true);
    }

    [Fact]
    public async Task ConfirmedSqlErrorAllowsCorrectionAndRetry()
    {
        await using var ctx = Create();
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        var calls = 0;
        var reference = await provider.InvokeAsync(() => dialogs.ShowAsync<BudgetLineDialog>("Редактирование",
            new DialogParameters<BudgetLineDialog>
            {
                { x => x.Row, new BudgetLine { Id = 7, Name = "Было" } },
                { x => x.Action, BudgetLineAction.Edit },
                { x => x.Apply, (Func<string, Task>)(_ => ++calls == 1 ? throw SqlExceptionFactory.Create(50000) : Task.CompletedTask) }
            }));
        var actions = provider.WaitForComponent<ClayDialogActions>();
        await provider.Find("input").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Стало" });
        await actions.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        Assert.Equal(1, calls);
        Assert.False(reference.Result.IsCompleted);
        Assert.False(actions.Instance.ConfirmDisabled);
        await actions.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        Assert.Equal(2, calls);
        Assert.True((await reference.Result.WaitAsync(TimeSpan.FromSeconds(4)))!.Data is true);
    }

    [Fact]
    public async Task RevocationKeepsInputAndCancelAvailable()
    {
        await using var ctx = Create();
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        var reference = await provider.InvokeAsync(() => dialogs.ShowAsync<BudgetLineDialog>("Редактирование",
            new DialogParameters<BudgetLineDialog>
            {
                { x => x.Row, new BudgetLine { Id = 7, Name = "Было" } },
                { x => x.Action, BudgetLineAction.Edit },
                { x => x.Apply, (Func<string, Task>)(_ => throw new UnauthorizedAccessException("Право отозвано.")) }
            }));
        var actions = provider.WaitForComponent<ClayDialogActions>();
        await provider.Find("input").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Стало" });
        await actions.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        Assert.False(reference.Result.IsCompleted);
        Assert.Equal("Стало", provider.Find("input").GetAttribute("value"));
        Assert.Contains("Право отозвано.", provider.Markup);
        await actions.FindAll("button")[1].ClickAsync(new MouseEventArgs());
        Assert.True((await reference.Result.WaitAsync(TimeSpan.FromSeconds(4)))!.Canceled);
    }
}
