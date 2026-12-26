using System.Reflection;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.TerritorialEntity;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages.TerritorialEntity;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет результат настоящих обработчиков F32/F33 после подтверждённой записи.</summary>
public sealed class TerritoryPostWriteParentTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly DateTime Stamp = new(2026, 12, 9, 12, 0, 0);
    private static readonly TerritorialEntityRecord OriginalTerritory = new()
    {
        Id = 42, Type = ТипыТерриитории.Области_Штаты, Name = "Область",
        CountryCode = "7", Direction = "Север", ChangedAt = Stamp,
    };
    private static readonly PhoneCodeEntityRecord OriginalPhone = new()
    {
        Code = "0010", TerritoryId = 42, Length = 2, TypeId = 0, Comment = "До", ChangedAt = Stamp,
    };

    /// <summary>R07. В режиме конфликта на обеих панелях есть отдельная команда сверки без повторной записи.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task CompareCommandWhenDirty(bool phone)
    {
        var connection=new ScriptedConnection(new([Actor(),Roles(),Rights()]),false);
        await using var context=CreateContext(connection);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(phone
            ? "/TerritorialEntity/PhoneCodeEntity_form?id=0010" : "/TerritorialEntity/TerritorialEntity_form?id=42");
        async Task Check<T>(IRenderedComponent<T> form,Func<Task> change) where T:class,IComponent
        {
            await form.InvokeAsync(change);
            var parent=typeof(T).BaseType!.BaseType!;
            parent.GetField("_baselineConflict",Hidden)!.SetValue(form.Instance,true);
            parent.GetProperty("StorageBlocked",Hidden)!.SetValue(form.Instance,true);
            form.Render();
            var before=connection.CommandLog.Count;
            await Click(form,"Обновить");
            Assert.Equal(before,connection.CommandLog.Count);
            var action=form.FindAll("button").Single(x=>x.TextContent.Trim()=="Сверить изменения");
            Assert.False(action.HasAttribute("disabled"));
            Assert.True(form.FindAll("button").Single(x=>x.TextContent.Trim()=="Применить").HasAttribute("disabled"));
            Assert.Equal(0,CountWrites(connection));
        }
        if (phone)
        {
            var form=context.Render<LoadedPhone>();
            form.WaitForAssertion(()=>Assert.Contains("0010",form.Markup));
            await Check(form,form.Instance.ChangeComment);
        }
        else
        {
            var form=context.Render<LoadedTerritory>();
            form.WaitForAssertion(()=>Assert.Contains("Область",form.Markup));
            await Check(form,form.Instance.ChangeName);
        }
    }

    /// <summary>Родитель подтверждается либо его отказ остаётся видимым без повторного UPDATE/DELETE.</summary>
    [Theory]
    [InlineData("territory", false, "refused")]
    [InlineData("phone", false, "refused")]
    [InlineData("phone", true, "refused")]
    [InlineData("territory", false, "late-error")]
    [InlineData("phone", false, "late-error")]
    [InlineData("phone", true, "late-error")]
    [InlineData("territory", false, "acknowledged")]
    [InlineData("phone", false, "acknowledged")]
    [InlineData("phone", true, "acknowledged")]
    [InlineData("territory", false, "standalone")]
    [InlineData("phone", false, "standalone")]
    public async Task ParentResultControlsClosingAndOnlyNotificationCanBeRetried(string card, bool deleting, string outcome)
    {
        var phoneCard = card == "phone";
        var script = new Queue<ScriptEntry>([Actor(), Roles(), Rights()]);
        var connection = new ScriptedConnection(script, emulateEquipmentIdentity: false) { AllowTransactions = true };
        await using var context = CreateContext(connection);
        var dialogs = context.Render<MudDialogProvider>();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(phoneCard ? "/TerritorialEntity/PhoneCodeEntity_form?id=0010" : "/TerritorialEntity/TerritorialEntity_form?id=42");
        var retrying = false;
        var refresh = context.JSInterop.Setup<bool?>("clayModelEquipmentForm.refreshOpener", _ => !retrying);
        Task completion;
        Func<string> markup;
        Func<string, Task> click;
        if (phoneCard)
        {
            var form = context.Render<LoadedPhone>();
            form.WaitForAssertion(() => Assert.Contains("0010", form.Markup));
            if (!deleting)
                await form.InvokeAsync(form.Instance.ChangeComment);
            form.Render();
            AddPhoneWrite(script, deleting);
            click = text => Click(form, text);
            completion = click(deleting ? "Удалить" : "OK");
            markup = () => form.Markup;
        }
        else
        {
            var form = context.Render<LoadedTerritory>();
            form.WaitForAssertion(() => Assert.Contains("Область", form.Markup));
            await form.InvokeAsync(form.Instance.ChangeName);
            form.Render();
            AddTerritoryWrite(script);
            click = text => Click(form, text);
            completion = click("OK");
            markup = () => form.Markup;
        }
        if (deleting)
        {
            var dialog = dialogs.WaitForComponent<ConfirmDialog>();
            await dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Да").ClickAsync();
        }
        // Родитель отвечает только после выдачи SQL-подтверждения.
        if (refresh.Invocations.Count == 0)
            Assert.False(completion.IsCompleted, $"Handler did not reach opener after {connection.CommandLog.Count} commands. {markup()}");
        dialogs.WaitForAssertion(() => Assert.Single(refresh.Invocations));
        Assert.Equal(1, connection.CommittedTransactions);
        Assert.Empty(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        if (outcome == "late-error")
            refresh.SetException(new Microsoft.JSInterop.JSException("Отклонено после ответа SQL"));
        else
            refresh.SetResult(outcome switch { "standalone" => null, "acknowledged" => true, _ => false });
        await completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, CountWrites(connection));
        if (outcome is "standalone" or "acknowledged")
        {
            Assert.Single(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
            return;
        }

        Assert.Empty(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        Assert.Contains(deleting ? "Запись удалена" : "Запись сохранена", markup());
        Assert.Contains("родительский список не обновлён", markup());
        var commandsAfterWrite = connection.CommandLog.Count;
        // Даже после ошибки доставки повтор не должен использовать сохранение чистой записи.
        {
            retrying = true;
            var retry = context.JSInterop.Setup<bool?>("clayModelEquipmentForm.refreshOpener", _ => retrying);
            retry.SetResult(true);
            await click("Повторить обновление списка");
            Assert.Single(retry.Invocations);
        }
        Assert.Single(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        Assert.Equal(commandsAfterWrite, connection.CommandLog.Count);
        Assert.Equal(1, CountWrites(connection));
        Assert.Equal(1, connection.CommittedTransactions);
    }

    private static Task Click<T>(IRenderedComponent<T> component, string text)
        where T : IComponent => component.InvokeAsync(() => component.FindAll("button")
            .Single(button => button.TextContent.Trim() == text)
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));

    private static int CountWrites(ScriptedConnection connection) => connection.CommandLog.Count(sql =>
        sql.StartsWith("UPDATE dbo.ТелефонныеКоды", StringComparison.Ordinal) ||
        sql.StartsWith("DELETE dbo.ТелефонныеКоды", StringComparison.Ordinal) ||
        sql.StartsWith("UPDATE dbo.Территории", StringComparison.Ordinal));

    private static BunitContext CreateContext(ScriptedConnection connection)
    {
        DapperColumnMapper.Initialize();
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton(new ClayDraftSettings { Enabled = false });
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton<ClayErrorService>();
        context.Services.AddSingleton<ClayFormWindowService>();
        context.Services.AddSingleton<ClaySelectAdvancedSearchService>();
        context.Services.AddScoped<ClayDraftService>();
        context.Services.AddScoped<AuthenticationStateProvider, TestAuthenticationStateProvider>();
        context.Services.AddScoped(_ => new DbManager("Server=fixture", null, () => connection));
        context.Services.AddOptions<ClayGridDynamicSettings>();
        context.ComponentFactories.Add(new EmptyGridFactory());
        context.Render<MudPopoverProvider>();
        return context;
    }

    private static ScriptEntry Actor() => Script.Rows(Script.Row(("Id", 4), ("FullName", "Fixture")));
    private static ScriptEntry Roles() => Script.Rows(Script.Row(("RoleId", (int)Роли.Администратор_тарифов_связи), ("PersonId", 0)));
    private static ScriptEntry Rights() => Script.Rows(Script.Row(("TerritoryUpdate", true), ("PhoneUpdate", true), ("PhoneDelete", true)));
    private static ScriptEntry One() => Script.Rows(Script.Row(("result", 1)));

    private static ScriptEntry Phone(PhoneCodeEntityRecord record) => Script.Rows(Script.Row(
        ("Code", record.Code), ("TerritoryId", record.TerritoryId), ("Length", record.Length), ("TypeId", record.TypeId),
        ("Comment", record.Comment), ("ChangedAt", record.ChangedAt)));

    private static ScriptEntry Territory(TerritorialEntityRecord record) => Script.Rows(Script.Row(
        ("Id", record.Id), ("Type", (int)record.Type), ("Name", record.Name), ("CountryCode", record.CountryCode),
        ("Direction", record.Direction), ("ChangedAt", record.ChangedAt)));

    private static void AddPhoneWrite(Queue<ScriptEntry> script, bool deleting)
    {
        foreach (var entered in new[] { Actor(), Roles(), Rights(), Phone(OriginalPhone) })
            script.Enqueue(entered);
        if (!deleting) { script.Enqueue(One()); script.Enqueue(One()); }
        foreach (var entered in new[] { Actor(), Roles(), Rights(), Phone(OriginalPhone) })
            script.Enqueue(entered);
        if (!deleting) { script.Enqueue(One()); script.Enqueue(One()); }
        script.Enqueue(Script.NonQuery());
        script.Enqueue(deleting ? Script.Rows() : Phone(OriginalPhone with { Comment = "После", ChangedAt = Stamp.AddSeconds(1) }));
    }

    private static void AddTerritoryWrite(Queue<ScriptEntry> script)
    {
        foreach (var entered in new[] { Actor(), Rights(), Actor(), Rights(), Territory(OriginalTerritory), Script.NonQuery(),
            Territory(OriginalTerritory with { Name = "Новая область", ChangedAt = Stamp.AddSeconds(1) }) })
            script.Enqueue(entered);
    }

    private static void SetPrivate(Type owner, object instance, string name, object value) =>
        owner.GetField(name, Hidden)!.SetValue(instance, value);

    /// <summary>Подставляет исходную строку, оставляя обработчики сохранения и удаления настоящими.</summary>
    public sealed class LoadedPhone : PhoneCodeEntityForm
    {
        /// <inheritdoc />
        protected override Task<FormState?> LoadCardAsync(CancellationToken routeToken)
        {
            SetPrivate(typeof(PhoneCodeEntityForm), this, "_original", OriginalPhone);
            return Task.FromResult<FormState?>(new(42, "0010", "2", 0, "До"));
        }

        /// <summary>Имитирует изменение комментария сотрудником.</summary>
        public Task ChangeComment() => UpdateDraftAsync(new(42, "0010", "2", 0, "После"));
    }

    /// <summary>Подставляет исходную территорию, не обходя SQL сохранения.</summary>
    public sealed class LoadedTerritory : TerritorialEntityForm
    {
        /// <inheritdoc />
        protected override Task<FormState?> LoadCardAsync(CancellationToken routeToken)
        {
            SetPrivate(typeof(TerritorialEntityForm), this, "_id", 42);
            SetPrivate(typeof(TerritorialEntityForm), this, "_recordAvailable", true);
            return Task.FromResult<FormState?>(new(OriginalTerritory, null));
        }

        /// <summary>Имитирует изменение названия сотрудником.</summary>
        public Task ChangeName() => UpdateDraftAsync(new(OriginalTerritory with { Name = "Новая область" }, null));
    }

    private sealed class EmptyGridFactory : IComponentFactory
    {
        public bool CanCreate(Type type) => type == typeof(ClayGrid<IClayGridRow>);
        public IComponent Create(Type type) => new EmptyGrid();
    }

    private sealed class EmptyGrid : ClayGrid<IClayGridRow>
    {
        public override Task SetParametersAsync(ParameterView parameters) => Task.CompletedTask;
    }
}
