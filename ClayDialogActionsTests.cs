extern alias MedicalHost;
using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Entities.MedicalTests;
using MedicalHost::Clayzor.App.Web.MedicalTests.Components;
using MedicalHost::Clayzor.App.Web.MedicalTests.Components.Pages;
using Clayzor.Lib.DALC;
using Kesco.App.Web.Residences.Components.Pages;
using Bunit;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Microsoft.AspNetCore.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет видимые команды, их порядок и фактическую доставку.</summary>
public sealed class ClayDialogActionsTests
{
    /// <summary>В тесте используются настоящие ClayToolbarButton.</summary>
    private static BunitContext Create()
    {
        var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        return ctx;
    }

    /// <summary>Редактор сам определяет доступные операции, порядок задаёт общая панель.</summary>
    [Fact]
    public async Task OrderAndCallbacks()
    {
        await using var ctx = Create();
        List<string> received = [];
        var actions = ctx.Render<ClayDialogActions>(p => p
            .Add(x => x.OnCancel, () => received.Add("cancel"))
            .Add(x => x.OnRefresh, () => received.Add("refresh"))
            .Add(x => x.OnApply, () => received.Add("apply"))
            .Add(x => x.OnConfirm, () => received.Add("ok"))
            .Add(x => x.Leading, b => b.AddContent(0, "Удалить")));
        Assert.Equal("Удалить", actions.Find(".clay-dialog-actions > div").TextContent.Trim());
        var buttons = actions.FindAll("button");
        Assert.Equal(new[] { "OK", "Применить", "Обновить", "Отмена" }, buttons.Select(x => x.TextContent.Trim()));
        Assert.All(buttons, b => Assert.NotNull(b.QuerySelector("svg")));
        for (var i = 0; i < buttons.Count; i++)
            await actions.FindAll("button")[i].ClickAsync(new MouseEventArgs());
        Assert.Equal(new[] { "ok", "apply", "refresh", "cancel" }, received);
    }

    /// <summary>У простого просмотра только закрытие, у редактора без перечитывания нет пустой команды.</summary>
    [Fact]
    public async Task NoUnassignedCommands()
    {
        await using var ctx = Create();
        var close = ctx.Render<ClayDialogActions>(p => p.Add(x => x.OnCancel, () => { }).Add(x => x.CancelText, "Закрыть"));
        Assert.Equal("Закрыть", Assert.Single(close.FindAll("button")).TextContent.Trim());
        var confirm = ctx.Render<ClayDialogActions>(p => p.Add(x => x.OnConfirm, () => { })
            .Add(x => x.ConfirmDisabled, true).Add(x => x.OnCancel, () => { }));
        Assert.True(confirm.FindAll("button")[0].HasAttribute("disabled"));
        Assert.False(confirm.FindAll("button")[1].HasAttribute("disabled"));
        var hidden = ctx.Render<ClayDialogActions>(p => p.Add(x => x.OnConfirm, () => { })
            .Add(x => x.ShowConfirm, false).Add(x => x.OnCancel, () => { }));
        Assert.Equal("Отмена", Assert.Single(hidden.FindAll("button")).TextContent.Trim());
    }

    /// <summary>Пока обновляется путь, ввод не теряется даже после возврата к исходному тексту.</summary>
    [Fact]
    public async Task EditWhileRefreshing()
    {
        await using var ctx = Create();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<(string?, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialogs = ctx.Render<MudDialogProvider>();
        var service = ctx.Services.GetRequiredService<IDialogService>();
        var reference = await dialogs.InvokeAsync(() => service.ShowAsync<ClayTreeNodeEditDialog>("Узел",
            new DialogParameters<ClayTreeNodeEditDialog>
            {
                { x => x.InitialValue, "Было" },
                { x => x.OnRefresh, () => { started.SetResult(); return release.Task; } }
            }));
        dialogs.WaitForElement(".clay-dialog-actions");
        var commands = dialogs.FindComponent<ClayDialogActions>();
        Assert.Equal(new[] { "OK", "Обновить", "Отмена" },
            commands.FindAll("button").Select(b => b.TextContent.Trim()));
        var pending = commands.FindAll("button")[1].ClickAsync(new MouseEventArgs());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        commands.WaitForAssertion(() => Assert.True(commands.FindAll("button")[1].HasAttribute("disabled")));
        Assert.True(commands.FindAll("button")[0].HasAttribute("disabled"));
        await dialogs.Find("input").InputAsync(new ChangeEventArgs { Value = "Новое" });
        await dialogs.Find("input").InputAsync(new ChangeEventArgs { Value = "Было" });
        release.SetResult(("Запоздало", "Путь"));
        await pending;
        await commands.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        Assert.Equal("Было", (await reference.Result.WaitAsync(TimeSpan.FromSeconds(4)))!.Data);
    }

    /// <summary>После отмены и нового открытия выполняется SELECT вместо повторной вставки.</summary>
    [Fact]
    public async Task MedicalReopenAfterLostReply()
    {
        await using var ctx=Create();
        var errors=new ClayErrorService();
        int accepted=0;
        var remote=new ScriptedConnection(new([Script.Rows(Script.Row(("Id",1),("Name","Тип"))), new ScriptEntry
        {
            SetNonQueryOutputs = _ => { accepted++; throw SqlExceptionFactory.Create(-2); }
        },Script.Rows(),Script.Rows(Script.Row(("Id",79)))]),false);
        ctx.Services.AddSingleton(errors);
        EquipmentPeriodDialogHelpTests.AddAppearance(ctx);
        ctx.Services.AddMudExtensions();
        ctx.Services.AddScoped<MedicalInsertReview>();
        ctx.Services.AddSingleton(new DbManager("Server=fixture",errors,()=>remote));
        ctx.Render<MudPopoverProvider>();
        var provider=ctx.Render<MudDialogProvider>();
        var dialogs=ctx.Services.GetRequiredService<IDialogService>();
        async Task<IDialogReference> Open() => await provider.InvokeAsync(()=>dialogs.ShowExAsync<MedicalTestEditDialog>("Создать",
            new DialogParameters<MedicalTestEditDialog> { { x=>x.Model, new MedicalTest { Name="Контроль",TestTypeId=1 } } },
            new DialogOptionsEx { DragMode=MudDialogDragMode.Simple }));
        var first=await Open();
        var form=provider.WaitForComponent<ClayEditForm<MedicalTest>>();
        var actions=form.FindComponent<ClayDialogActions>();
        await form.InvokeAsync(()=>actions.Instance.OnConfirm.InvokeAsync());
        Assert.Equal(1,accepted);
        Assert.Equal("Контроль",form.Instance.Model.Name);
        await form.InvokeAsync(()=>actions.Instance.OnCancel.InvokeAsync());
        Assert.True((await first.Result)!.Canceled);
        var second=await Open();
        provider.WaitForAssertion(()=>Assert.Contains("79",provider.Find(".mud-dialog").TextContent));
        Assert.Single(remote.CommandLog.Where(x=>x.Contains("INSERT INTO")));
        Assert.Contains("SELECT",remote.CommandLog.Last());
        Assert.Empty(provider.FindComponents<ClayEditForm<MedicalTest>>());
        await provider.InvokeAsync(()=>provider.FindComponent<ClayDialogActions>().Instance.OnConfirm.InvokeAsync());
        Assert.Empty(provider.WaitForComponent<ClayEditForm<MedicalTest>>().Instance.Model.Name);
        Assert.Equal(1,accepted);
        await provider.InvokeAsync(()=>second.Close(DialogResult.Cancel()));
    }

    /// <summary>Потерянный результат INSERT не разрешает вторую команду даже через старый callback.</summary>
    [Theory]
    [InlineData(-2, true)]
    [InlineData(229, false)]
    [InlineData(230, false)]
    public async Task MedicalInsertOutcome(int number, bool unknown)
    {
        await using var ctx = Create();
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        var dialogs = ctx.Render<MudDialogProvider>();
        var service = ctx.Services.GetRequiredService<IDialogService>();
        var model = new Clayzor.Lib.Entities.MedicalTests.MedicalTest { Name = "Контроль" };
        var accepted = 0;
        var failure = SqlExceptionFactory.Create(number);
        var entry = unknown ? new ScriptEntry { SetNonQueryOutputs = _ => { accepted++; throw failure; } } : Script.Error(failure);
        var connection = new ScriptedConnection(new([entry, Script.NonQuery()]), false);
        using var db = new Clayzor.Lib.DALC.DbManager("Server=fixture", errors, () => connection);
        var reference = await dialogs.InvokeAsync(() => service.ShowAsync<ClayEditForm<Clayzor.Lib.Entities.MedicalTests.MedicalTest>>("Правка",
            new DialogParameters<ClayEditForm<Clayzor.Lib.Entities.MedicalTests.MedicalTest>>
            {
                { x => x.Model, model },
                { x => x.OnSave, EventCallback.Factory.Create<Clayzor.Lib.Entities.MedicalTests.MedicalTest>(this, item => item.InsertAsync(db)) }
            }));
        var actions = dialogs.WaitForComponent<ClayDialogActions>();
        var save = actions.Instance.OnConfirm;
        await dialogs.InvokeAsync(() => save.InvokeAsync());
        Assert.False(reference.Result.IsCompleted);
        Assert.Equal("Контроль", model.Name);
        Assert.Equal(unknown, actions.Instance.ConfirmDisabled);
        Assert.Single(connection.CommandLog);
        Assert.Contains("INSERT", connection.CommandLog[0], StringComparison.OrdinalIgnoreCase);
        await dialogs.InvokeAsync(() => save.InvokeAsync());
        Assert.Equal(unknown ? 1 : 0, accepted);
        Assert.Equal(unknown ? 1 : 2, connection.CommandLog.Count);
        Assert.Equal(!unknown, reference.Result.IsCompleted);
    }

    /// <summary>Повторные события удаления и сохранения исключены до завершения записи.</summary>
    [Fact]
    public async Task SavingExcludesDeleteAndSecondSave()
    {
        await using var ctx = Create();
        int saves = 0, deletes = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Services.AddScoped<ClayErrorService>();
        var dialogs = ctx.Render<MudDialogProvider>();
        var service = ctx.Services.GetRequiredService<IDialogService>();
        var reference = await dialogs.InvokeAsync(() => service.ShowAsync<ClayEditForm<object>>("Правка",
            new DialogParameters<ClayEditForm<object>>
            {
                { x => x.Model, new object() },
                { x => x.OnDelete, EventCallback.Factory.Create<object>(this, _ => { deletes++; }) },
                { x => x.OnSave, EventCallback.Factory.Create<object>(this, async _ =>
                    { saves++; started.TrySetResult(); await release.Task; }) }
            }));
        var form = dialogs.WaitForComponent<ClayEditForm<object>>();
        var actions = form.FindComponent<ClayDialogActions>();
        var save = actions.Instance.OnConfirm;
        var delete = actions.FindComponents<ClayToolbarButton>().Single(x => x.Instance.Options!.Text == "Удалить").Instance.OnClick;
        var pending = form.InvokeAsync(() => save.InvokeAsync());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        actions.WaitForAssertion(() => Assert.All(actions.FindAll("button"), b => Assert.True(b.HasAttribute("disabled"))));
        await form.InvokeAsync(() => delete.InvokeAsync());
        await form.InvokeAsync(() => save.InvokeAsync());
        release.SetResult();
        await pending;
        Assert.False((await reference.Result.WaitAsync(TimeSpan.FromSeconds(4)))!.Canceled);
        Assert.Equal(1, saves);
        Assert.Equal(0, deletes);
    }

    /// <summary>Отказ SQL виден один раз в редакторе. Отмена не требует новой записи.</summary>
    [Theory]
    [InlineData(229, "The UPDATE permission was denied")]
    [InlineData(50000, "[SQL 229] The UPDATE permission was denied")]
    public async Task DeniedUpdateStaysInDialog(int number, string message)
    {
        await using var ctx = Create();
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        var page = ctx.Render<ClayErrorBar>();
        var dialogs = ctx.Render<MudDialogProvider>();
        var service = ctx.Services.GetRequiredService<IDialogService>();
        var writes = 0;
        Task Change(string name)
        {
            writes++;
            var error = SqlExceptionFactory.Create(number, message);
            errors.HandleSqlError(error, "Server=fixture", "UPDATE Fixture SET Name=@Name", [("Name", name)]);
            throw error;
        }
        var reference = await dialogs.InvokeAsync(() => service.ShowAsync<ResidenceDialog>("Правка",
            new DialogParameters<ResidenceDialog>
            {
                { x => x.Row, new Residence { Id = 7, Name = "Исходное" } },
                { x => x.Action, ResidenceAction.Rename },
                { x => x.Apply, (Func<string, Task>)Change }
            }));
        var field = dialogs.WaitForElement("input");
        await field.InputAsync(new ChangeEventArgs { Value = "Правка" });
        var buttons = dialogs.FindAll(".mud-dialog-actions button");
        await buttons[0].ClickAsync(new MouseEventArgs());
        Assert.False(reference.Result.IsCompleted);
        Assert.Empty(page.FindAll(".clay-error-bar"));
        Assert.Single(dialogs.FindAll(".clay-error-bar"));
        Assert.Contains("Недостаточно прав", dialogs.Markup);
        Assert.DoesNotContain("перед повтором", dialogs.Markup);
        Assert.Equal("Правка", dialogs.Find("input").GetAttribute("value"));
        dialogs.Find(".clay-error-details").Click();
        Assert.Contains("UPDATE Fixture", dialogs.Markup);
        Assert.Equal("OK", dialogs.FindAll(".mud-dialog-actions button")[0].TextContent.Trim());
        Assert.False(dialogs.FindAll(".mud-dialog-actions button")[0].HasAttribute("disabled"));
        await dialogs.FindAll(".mud-dialog-actions button")[1].ClickAsync(new MouseEventArgs());
        Assert.True((await reference.Result.WaitAsync(TimeSpan.FromSeconds(4)))!.Canceled);
        Assert.Equal(1, writes);
    }

    /// <summary>Одна и та же панель передаёт показ текущему окну и возвращает предыдущему.</summary>
    [Fact]
    public async Task NestedDialogErrorOwnership()
    {
        await using var ctx = Create();
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        var page = ctx.Render<ClayErrorBar>();
        var dialogs = ctx.Render<MudDialogProvider>();
        var service = ctx.Services.GetRequiredService<IDialogService>();
        var first = await dialogs.InvokeAsync(() => service.ShowAsync<ConfirmDialog>("Первое"));
        dialogs.WaitForComponent<ConfirmDialog>();
        var second = await dialogs.InvokeAsync(() => service.ShowAsync<ConfirmDialog>("Второе"));
        dialogs.WaitForAssertion(() => Assert.Equal(2, dialogs.FindComponents<ConfirmDialog>().Count));
        void Report() => errors.HandleSqlError(SqlExceptionFactory.Create(229), "Server=fixture", "UPDATE Fixture", []);
        await dialogs.InvokeAsync(Report);
        var owners = dialogs.FindComponents<ConfirmDialog>();
        Assert.Empty(page.FindAll(".clay-error-bar"));
        Assert.Empty(owners[0].FindAll(".clay-error-bar"));
        Assert.Single(owners[1].FindAll(".clay-error-bar"));
        await dialogs.InvokeAsync(() => second.Close());
        dialogs.WaitForAssertion(() => Assert.Single(dialogs.FindComponents<ConfirmDialog>()));
        dialogs.WaitForAssertion(() => Assert.Single(dialogs.FindAll(".clay-error-bar")));
        dialogs.Find(".clay-error-bar__close").Click();
        Assert.False(errors.HasError);
        await dialogs.InvokeAsync(() => first.Close());
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindComponents<ConfirmDialog>()));
        await page.InvokeAsync(Report);
        page.WaitForElement(".clay-error-bar");
        Assert.Empty(dialogs.FindAll(".clay-error-bar"));
    }
}
