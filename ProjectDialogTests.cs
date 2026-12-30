using Bunit;
using Clayzor.Lib.Entities.BProjects;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.BProjects.Components.Pages;
using Kesco.App.Web.BProjects.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки полной карточки бизнес-проекта в диалоге дерева.</summary>
public sealed class ProjectDialogTests
{
    [Fact]
    public async Task ModalKeepsStandardEditorAndCommitsThroughCard()
    {
        await using var ctx = new BunitContext();
        var data = new BProjectFixture();
        ctx.Services.AddSingleton<ProjectDirectory>(data);
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        var row = (await data.Read(7, ProjectArea.Full, ProjectRead.Selected, default, ids: [10])).Single();
        var entry = new ProjectEntry(0, 10, 0, null, false, false, [], "", false, ProjectArea.Full,
            ProjectAction.Edit, null, "");
        var changed = 0;
        var reference = await provider.InvokeAsync(() => dialogs.ShowAsync<ProjectDialog>("Редактирование",
            new DialogParameters<ProjectDialog>
            {
                { x => x.Row, row },
                { x => x.Actor, 7 },
                { x => x.Entry, entry },
                { x => x.Rights, new ProjectRights { Browse = true, Inspect = true, Edit = true, Create = true } },
                { x => x.Changed, (Func<int, int?, Task>)((id, parent) => { changed++; return Task.CompletedTask; }) }
            }));
        var card = provider.WaitForComponent<ProjectCard>();
        Assert.True(card.Instance.Modal);
        var toolbar = provider.WaitForComponent<ClayEditorToolbar>();
        Assert.Equal(["OK", "Применить", "Обновить", "Отмена"], toolbar.FindAll("button").Select(x => x.TextContent.Trim()));
        await provider.Find("input[maxlength='50']").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Новое имя" });
        await toolbar.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        var result = await reference.Result.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(new ProjectDialog.Outcome(10, false), result!.Data);
        Assert.Equal(1, changed);
        var saved = (await data.Read(7, ProjectArea.Full, ProjectRead.Selected, default, ids: [10])).Single();
        Assert.Equal("Новое имя", saved.Name);
    }

    [Fact]
    public async Task ReadFailureAfterCommitClosesForTreeRecoveryWithoutSecondWrite()
    {
        await using var ctx = new BunitContext();
        var data = new BProjectFixture { FailReadsAfterWrite = true };
        ctx.Services.AddSingleton<ProjectDirectory>(data);
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        var row = (await data.Read(7, ProjectArea.Full, ProjectRead.Selected, default, ids: [10])).Single();
        var entry = new ProjectEntry(0, 10, 0, null, false, false, [], "", false, ProjectArea.Full,
            ProjectAction.Edit, null, "");
        var changed = 0;
        var reference = await provider.InvokeAsync(() => dialogs.ShowAsync<ProjectDialog>("Редактирование",
            new DialogParameters<ProjectDialog>
            {
                { x => x.Row, row },
                { x => x.Actor, 7 },
                { x => x.Entry, entry },
                { x => x.Rights, new ProjectRights { Browse = true, Inspect = true, Edit = true } },
                { x => x.Changed, (Func<int, int?, Task>)((id, parent) => { changed++; return Task.CompletedTask; }) }
            }));
        var toolbar = provider.WaitForComponent<ClayEditorToolbar>();
        await provider.Find("input[maxlength='50']").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Записано" });
        await toolbar.FindAll("button")[0].ClickAsync(new MouseEventArgs());
        var result = await reference.Result.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(new ProjectDialog.Outcome(10, false, true), result!.Data);
        Assert.Equal(0, changed);
        Assert.Equal(1, data.Writes);
        data.FailReadsAfterWrite = false;
        Assert.Equal("Записано", (await data.Read(7, ProjectArea.Full, ProjectRead.Selected, default, ids: [10])).Single().Name);
    }
}
