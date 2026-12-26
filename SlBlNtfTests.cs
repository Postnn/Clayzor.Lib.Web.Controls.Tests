using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Services;
using System.Reflection;
using Bunit;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки предупреждений списка без реальной синхронизации.</summary>
public sealed class SlBlNtfTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenerRefreshFailure_StaysVisibleUntilAnswered(bool close)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.JSInterop.Setup<bool?>("clayModelEquipmentForm.refreshOpener").SetResult(false);
        var provider = context.Render<MudDialogProvider>();
        await using var editor = new SlBlForm();
        SetProperty(editor, "JS", context.JSInterop.JSRuntime);
        SetProperty(editor, "Dialogs", context.Services.GetRequiredService<IDialogService>());
        var action = (Task)typeof(SlBlForm).GetMethod("CloseAfterVerifiedAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, [CancellationToken.None])!;
        provider.WaitForAssertion(() =>
            Assert.Contains("Нажмите F5 в родительском окне.", provider.FindComponent<ConfirmDialog>().Markup));
        Assert.Empty(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        await provider.InvokeAsync(() => provider.FindComponent<ConfirmDialog>().FindAll("button")
            .Single(button => button.TextContent.Trim() == (close ? "Да" : "Нет")).ClickAsync());
        await action.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(close ? 1 : 0, context.JSInterop.Invocations["clayModelEquipmentForm.close"].Count);
    }

    [Fact]
    public void MissingSelectionUsesTheLegacyPromptsInOrder()
    {
        var editor = new SlBlForm();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(SlBlForm);
        var notice = type.GetProperty("SelectionNotice", flags)!;
        Assert.Equal("Необходимо указать E-mail адрес.", notice.GetValue(editor));
        type.GetField("_address", flags)!.SetValue(editor, "fixture@example.invalid");
        Assert.Equal("Необходимо выбрать вид списка.", notice.GetValue(editor));
        type.GetField("_kind", flags)!.SetValue(editor, SlBlKind.Safe);
        Assert.Null(notice.GetValue(editor));
    }

    /// <summary>R08. Решения сверки меняют только локальную базу сравнения, без отправки синхронизации.</summary>
    [Theory, InlineData(true),InlineData(false)]
    public async Task ResolveListConflict(bool local)
    {
        await using var b=new BunitContext();
        b.JSInterop.Mode=JSRuntimeMode.Loose;
        b.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam",_=>true).SetResult(new("review",false,1,null));
        b.JSInterop.Setup<ClayDraftRestoreReadiness>("clayDraftStore.getRestoreReadiness",_=>true).SetResult(new(false,[],[]));
        b.JSInterop.Setup<ClayDraftRebaseState>("clayDraftStore.readRebaseState",_=>true).SetResult(new(5,[]));
        b.JSInterop.Setup<bool>("clayDraftStore.rebaseScope",_=>true).SetResult(true);
        var module=b.JSInterop.SetupModule("./js/slblDraftText.js");
        module.Setup<string>("readText",_=>true).SetResult("mine");
        await using var drafts=new ClayDraftService(b.JSInterop.JSRuntime);
        await using var registration=await drafts.RegisterRamHandleAsync("form","7","4",1,".fixture",Guid.NewGuid());
        using var remote=new ScriptedConnection(new([Script.Rows(Script.Row(("NotDeleted","fresh"),("NotSaved","mine"))),Script.Rows(Script.Row(("SafeList","fresh")))]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        await using var editor=new SlBlForm();
        SetProperty(editor,"Db",db);
        SetProperty(editor,"JS",b.JSInterop.JSRuntime);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var type=typeof(SlBlForm);
        FieldInfo Field(string key)=>type.GetField(key,flags)!;
        const string address="test@example.invalid";
        Field("_draft").SetValue(editor,registration);
        Field("_address").SetValue(editor,address);
        Field("_kind").SetValue(editor,SlBlKind.Safe);
        Field("_busy").SetValue(editor,false);
        Field("_needsReview").SetValue(editor,true);
        Field("_text").SetValue(editor,"mine");
        await (Task)type.GetMethod("PrepareComparisonAsync",flags)!.Invoke(editor,
            [new SlBlLists{SafeList="fresh"},address,SlBlKind.Safe,registration,CancellationToken.None])!;
        Assert.NotNull(Field("_comparison").GetValue(editor));
        await (Task)type.GetMethod("ApplyComparisonAsync",flags)!.Invoke(editor,[local])!;
        Assert.Equal("fresh",Field("_original").GetValue(editor));
        Assert.Equal(local?"mine":"fresh",Field("_text").GetValue(editor));
        Assert.Single(b.JSInterop.Invocations["clayDraftStore.rebaseScope"]);
        Assert.Equal(0,remote.CommittedTransactions);
    }

    private static void SetProperty(SlBlForm form, string name, object value) =>
        typeof(SlBlForm).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(form, value);
}
