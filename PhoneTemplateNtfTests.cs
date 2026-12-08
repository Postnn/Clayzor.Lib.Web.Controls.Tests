using System.Reflection;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.JSInterop;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки восстановления шаблона после отказа от очистки.</summary>
public sealed class PhoneTemplateNtfTests
{
    /// <summary>Только текущая и принятая ревизия заменяется свежим сохранённым текстом.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task DeclinedClear_RestoresOnlyAfterExactBrowserAndDraftChecks(bool freezeOk, bool replaceOk)
    {
        DapperColumnMapper.Initialize();
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam", _ => true)
            .SetResult(new ClayDraftRestore("template-ntf", false, 1, null));
        context.JSInterop.Setup<ClayDraftEditorScopeState>("clayDraftStore.readEditorScope", _ => true)
            .SetResult(new ClayDraftEditorScopeState(13, true));
        context.JSInterop.Setup<bool>("clayDraftStore.replaceEditorScope", _ => true).SetResult(replaceOk);
        await using var drafts = new ClayDraftService(context.JSInterop.JSRuntime);
        await using var registration = await drafts.RegisterRamHandleAsync("form", "7", "4", 1, ".fixture", Guid.NewGuid());
        var type = (int)ТипыОборудования.IP_телефон;
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            ModelEquipmentWriteBoundaryTests.Actor(),
            ModelEquipmentWriteBoundaryTests.Roles(Роли.Дежурный_инженер),
            Script.Rows(Script.Row(("КодМоделиОборудования", 7), ("КодТипаОборудования", type), ("ШаблонТелефона", "свежий текст"))),
        ]), emulateEquipmentIdentity: false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var model = new EquipmentModel { Id = 7, EquipmentTypeId = type, PhoneTemplate = string.Empty };
        var editor = new PhoneTemplateForm { Id = 7 };
        var module = new TransitionModule(freezeOk);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        Type form = typeof(PhoneTemplateForm);
        void SetField(string name, object value) => form.GetField(name, flags)!.SetValue(editor, value);
        SetField("_model", model);
        SetField("CurrentUser", new Employee { Id = 4 });
        SetField("_templateJournal", registration);
        SetField("_templateTextModule", module);
        SetField("_editorWatchGeneration", "watch");
        form.GetProperty("Db", flags)!.SetValue(editor, db);
        form.GetProperty("Authentication", flags)!.SetValue(editor, new TestAuthenticationStateProvider());
        var snapshot = Activator.CreateInstance(form.GetNestedType("TemplateTextSnapshot", BindingFlags.NonPublic)!,
            [string.Empty, 17L]);

        await ((Task)form.GetMethod("RestoreDeclinedClearAsync", flags)!.Invoke(editor, [model, 0, snapshot])!);

        var current = Assert.IsType<EquipmentModel>(form.GetField("_model", flags)!.GetValue(editor));
        Assert.Equal(freezeOk && replaceOk ? "свежий текст" : string.Empty, current.PhoneTemplate);
        Assert.Equal(freezeOk ? 1 : 0, context.JSInterop.Invocations["clayDraftStore.replaceEditorScope"].Count);
        Assert.Equal(17L, module.FrozenRevision);
        Assert.DoesNotContain(connection.CommandLog, ModelEquipmentWriteBoundaryTests.IsWrite);
    }

    private sealed class TransitionModule(bool freezeOk) : IJSObjectReference
    {
        internal long? FrozenRevision { get; private set; }

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
            InvokeAsync<T>(identifier, default, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier != "freezeTemplateInput") return new(default(T)!);
            FrozenRevision = (long)args![2]!;
            return new((T)(object)freezeOk);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
