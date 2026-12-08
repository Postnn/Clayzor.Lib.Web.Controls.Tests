using System.Reflection;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages.Telefon.Beeline;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Сверяет условия и расположение сообщений BeelineParams на отображаемой карточке.</summary>
public sealed class BeelineParamsNtfTests
{
    /// <summary>Незаполненные Time Zone и Email дают исходный заголовок, строки и итог ошибки.</summary>
    [Fact]
    public async Task MissingParametersUseLegacyValidationSummary()
    {
        await using var context = CreateContext();
        var editor = context.Render<BeelineWithValidation>();
        var alert = editor.WaitForComponent<MudAlert>();

        Assert.Equal(Severity.Error, alert.Instance.Severity);
        Assert.Equal(["Необходимо указать Time Zone!", "Необходимо указать Email менеджера!"],
            alert.FindAll("li").Select(line => line.TextContent));
        Assert.Contains("Неверно заполнены поля", alert.Markup);
        Assert.Contains("Запись не может быть сохранена.", alert.Markup);
    }

    /// <summary>У договора мобильного бюджета без оборудования команда выдаёт информацию и не открывает окно.</summary>
    [Fact]
    public async Task MissingEquipmentUsesLegacyInformation()
    {
        await using var context = CreateContext();
        var editor = context.Render<BeelineWithValidation>();
        editor.WaitForComponent<MudAlert>();
        var link = editor.FindAll("a").Single(item => item.TextContent.Trim() == "Номер телефона МБ:");
        await link.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var alert = editor.FindComponents<MudAlert>().Single(item => item.Markup.Contains("код оборудования"));
        Assert.Equal(Severity.Info, alert.Instance.Severity);
        Assert.Contains("Сообщение", alert.Markup);
        Assert.Contains("не удалось определить код оборудования по номеру телефона мобильного бюджета.", alert.Markup);
        Assert.Empty(context.JSInterop.Invocations["clayFormWindow.open"]);
    }

    /// <summary>Отказ собственно записи показывается как Error и не закрывает редактор.</summary>
    [Fact]
    public async Task RejectedWriteUsesErrorAndDoesNotCloseEditor()
    {
        await using var context = CreateContext();
        var editor = context.Render<BeelineWithDraftStorage>();
        editor.WaitForComponent<MudAlert>();
        var write = typeof(BeelineParamsForm).GetMethod("ExecuteBeelineWriteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        const string failure = "База отклонила изменение параметров договора.";
        Func<string?, Task> reject = _ => Task.FromException(new BeelineRejectedException(failure));
        var applied = await editor.InvokeAsync(() => (Task<bool>)write.Invoke(editor.Instance, [reject])!);
        editor.Render();

        Assert.False(applied);
        var alert = editor.FindComponents<MudAlert>().Single(item => item.Markup.Contains(failure));
        Assert.Equal(Severity.Error, alert.Instance.Severity);
        Assert.Empty(context.JSInterop.Invocations["clayFormWindow.close"]);
    }

    /// <summary>Сохранение выделяет первое ошибочное поле и не отправляет SQL при неверном вводе.</summary>
    [Theory]
    [InlineData("", "not an address", "beeline.zone", "zone", "Необходимо указать Time Zone!")]
    [InlineData("Russian Standard Time", "not an address", "beeline.email", "email", "Email менеджера указан некорректно!")]
    public async Task SaveValidationFocusesFirstIncorrectField(
        string timeZone, string email, string focusKey, string field, string message)
    {
        await using var context = CreateContext();
        var editor = context.Render<BeelineWithDraftStorage>();
        editor.WaitForComponent<MudAlert>();
        await editor.InvokeAsync(() => editor.Instance.EditAsync(timeZone, email));
        editor.Render();
        var save = editor.FindAll("button").Single(item => item.TextContent.Trim() == "Сохранить");
        Assert.False(save.HasAttribute("disabled"));
        await save.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Equal(message, editor.Find($"[data-beeline-field-error='{field}']").TextContent);
        Assert.Equal(focusKey, Assert.Single(context.JSInterop.Invocations["clayNumPool.focus"]).Arguments[1]);
        Assert.DoesNotContain("База отклонила", editor.Markup);
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        DapperColumnMapper.Initialize();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.Setup<ClayDraftRestore?>("clayDraftStore.registerRam", _ => true)
            .SetResult(new ClayDraftRestore("beeline-fixture", false, 0, null));
        context.JSInterop.Setup<ClayDraftRestoreReadiness>("clayDraftStore.getRestoreReadiness", _ => true)
            .SetResult(new ClayDraftRestoreReadiness(true, [], []));
        context.JSInterop.Setup<long>("clayDraftStore.saveTypedScope", _ => true).SetResult(1);
        context.Services.AddMudServices();
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton<ClayErrorService>();
        context.Services.AddSingleton<ClayFormWindowService>();
        context.Services.AddScoped<ClayDraftService>();
        context.Services.AddScoped<AuthenticationStateProvider, TestAuthenticationStateProvider>();
        context.Services.AddScoped(_ => new DbManager("Server=fixture", null,
            () => new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()]))));
        context.Render<MudPopoverProvider>();
        return context;
    }

    /// <summary>Подставляет безопасную карточку для проверки реальной Razor-разметки без БД.</summary>
    public class BeelineWithValidation : BeelineParamsForm
    {
        /// <inheritdoc />
        protected override Task<BeelineDraft?> LoadCardAsync(CancellationToken routeToken)
        {
            var contract = new BeelineContract("008", "008", "010", "100", null, null, "",
                DateTime.UnixEpoch, "", "", false, 0, DateTime.UnixEpoch, null);
            typeof(BeelineParamsForm).GetField("_contract", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(this, contract);
            Validation = BeelineRules.Validate(new BeelineDraft("", ""), ["Russian Standard Time"]);
            return Task.FromResult<BeelineDraft?>(new("", ""));
        }
    }

    /// <summary>Подключает редакторское хранилище для проверки ветки записи.</summary>
    public sealed class BeelineWithDraftStorage : BeelineWithValidation
    {
        /// <inheritdoc />
        protected override bool CanRegisterDraft => true;

        /// <inheritdoc />
        protected override bool Editable => true;

        /// <inheritdoc />
        protected override async Task<BeelineDraft?> LoadCardAsync(CancellationToken routeToken)
        {
            await base.LoadCardAsync(routeToken);
            typeof(BeelineParamsForm).GetField("_zones", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(this, new[] { "Russian Standard Time" });
            return new BeelineDraft("Russian Standard Time", "help@example.test");
        }

        /// <summary>Готовит редактируемое значение для штатной кнопки сохранения.</summary>
        public Task EditAsync(string timeZone, string email) => UpdateDraftAsync(new BeelineDraft(timeZone, email));
    }
}
