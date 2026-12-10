using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.TerritorialEntity;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages.TerritorialEntity;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using System.Reflection;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки русских сообщений карточки территории в настоящей разметке.</summary>
public sealed class TerritorialEntityNtfTests
{
    /// <summary>Три исходные ошибки обязательности идут в порядке legacy, с заголовком и итогом.</summary>
    [Fact]
    public async Task RequiredTerritoryFieldsUseLegacySummary()
    {
        await using var context = CreateContext();
        var editor = context.Render<TerritoryWithInvalidFields>();
        var alert = editor.WaitForComponent<MudAlert>();

        Assert.Equal(Severity.Error, alert.Instance.Severity);
        Assert.Equal(
            ["Не заполнено поле «Название территории на русском языке»", "Не заполнено поле «Тел. код страны»", "Не заполнено поле «Направление»"],
            alert.FindAll("li").Select(line => line.TextContent));
        Assert.Contains("Неверно заполнены поля", alert.Markup);
        Assert.Contains("Запись не может быть сохранена.", alert.Markup);
    }

    /// <summary>Удаление территории использует точный вопрос и разные результаты для Да и Нет.</summary>
    [Theory]
    [InlineData("Да", true)]
    [InlineData("Нет", false)]
    public async Task DeleteQuestionUsesLegacyTitleAndText(string answer, bool accepted)
    {
        await using var context = CreateContext();
        var dialogs = context.Render<MudDialogProvider>();
        var editor = context.Render<TerritoryWithInvalidFields>();
        editor.WaitForComponent<MudAlert>();
        var confirmDelete = typeof(TerritorialEntityForm).GetMethod("ConfirmTerritoryDeleteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var result = editor.InvokeAsync(() => (Task<bool>)confirmDelete.Invoke(editor.Instance, null)!);

        var dialog = dialogs.WaitForComponent<ConfirmDialog>();
        Assert.Equal("Сообщение", dialog.Instance.Title);
        Assert.Equal("Вы уверены, что хотите удалить информацию о территории?", dialog.Instance.Message);
        dialog.FindAll("button").Single(button => button.TextContent.Trim() == answer).Click();
        Assert.Equal(accepted, await result);
    }

    /// <summary>Отказ доменной записи показывается как Error, не закрывая карточку.</summary>
    [Fact]
    public async Task WriteRejectionDoesNotLookLikeAReadNotice()
    {
        await using var context = CreateContext();
        var editor = context.Render<TerritoryWithDraftStorage>();
        editor.WaitForComponent<MudAlert>();
        var execute = typeof(TerritorialEntityForm).GetMethod("ExecuteTerritoryWriteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        const string failure = "База не подтвердила удаление территории.";
        Func<string?, Task> reject = _ => Task.FromException(new TerritorialEntityRuleException(failure));

        var saved = await editor.InvokeAsync(() => (Task<bool>)execute.Invoke(editor.Instance, ["territory.delete", reject])!);
        editor.Render();

        Assert.False(saved);
        Assert.Equal(Severity.Error, editor.FindComponents<MudAlert>().Single(alert => alert.Markup.Contains(failure)).Instance.Severity);
        Assert.Empty(context.JSInterop.Invocations["clayFormWindow.close"]);
    }

    /// <summary>Экспорт по тестовому адресу открыт в диалоге, не в отдельном окне.</summary>
    [Fact]
    public async Task Export_UsesEmbeddedFrameWithoutOpeningBrowserWindow()
    {
        var actor = Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Fixture")));
        var script = new Queue<ScriptEntry>([actor, Script.Rows(), actor, Script.Rows(Script.Row(("Id", 7)))]);
        await using var context = CreateContext(script, "https://export.example.invalid/territories?fixture=1");
        var dialogs = context.Render<MudDialogProvider>();
        var editor = context.Render<TerritoryWithExport>();
        editor.WaitForAssertion(() => Assert.Contains(editor.FindAll("button"),
            b => b.TextContent.Trim() == "Экспорт в 1С" && !b.HasAttribute("disabled")));
        var opening = editor.InvokeAsync(() => editor.FindAll("button").Single(b => b.TextContent.Trim() == "Экспорт в 1С").ClickAsync());
        dialogs.WaitForAssertion(() => Assert.Contains("Выполнить экспорт в 1С", dialogs.Markup));
        var frame = dialogs.Find("iframe");
        var src = frame.GetAttribute("src")!;
        Assert.StartsWith("https://export.example.invalid/territories?", src);
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(src).Query);
        Assert.Equal("7", query["id"]);
        Assert.Equal("15", query["DirOU"]);
        Assert.Empty(context.JSInterop.Invocations["clayFormWindow.open"]);
        await dialogs.FindAll("button").Single(b => b.TextContent.Trim() == "Закрыть").ClickAsync();
        await opening.WaitAsync(TimeSpan.FromSeconds(3));
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("iframe")));
    }

    /// <summary>Справка и тема работают в самом экспорте и не меняют выбранную территорию.</summary>
    [Fact]
    public async Task ExportDialogHelpAndThemePreserveFrame()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        var popovers = context.Render<MudPopoverProvider>();
        var dialogs = context.Render<MudDialogProvider>();
        const string source = "https://export.example.invalid/territories?id=7&DirOU=15";
        var handle = await context.Services.GetRequiredService<IDialogService>().ShowAsync<TerritoryExportDialog>(
            "Экспорт", new DialogParameters<TerritoryExportDialog> { { item => item.Url, source } });
        var modal = dialogs.FindComponent<TerritoryExportDialog>();

        var actions = modal.FindComponent<ClayFormActions>();
        var help = actions.Find("a[aria-label='Документация']");
        var theme = actions.Find("button[aria-label='Тема оформления']");
        Assert.Equal("https://docs.example/wiki?topic=Inventory%2FTerritorialEntity%2FTerritorialEntity_form.aspx",
            help.GetAttribute("href"));
        Assert.NotEqual("-1", help.GetAttribute("tabindex"));
        Assert.NotEqual("-1", theme.GetAttribute("tabindex"));
        Assert.False(theme.HasAttribute("disabled"));

        await theme.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await popovers.WaitForElement("[data-clay-theme-option='modern:light']")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Equal(Clayzor.Lib.Web.Controls.Themes.ClayThemePreference.ModernLight,
            context.Services.GetRequiredService<Clayzor.Lib.Web.Controls.Themes.ClayThemeState>().Preference);
        Assert.Equal(source, modal.Find("iframe").GetAttribute("src"));
        Assert.False(handle.Result.IsCompleted);
        await modal.InvokeAsync(() => handle.Close(DialogResult.Cancel()));
    }

    /// <summary>Тестовая загруженная территория, без сохранения и реального экспорта.</summary>
    public sealed class TerritoryWithExport : TerritoryWithInvalidFields
    {
        /// <inheritdoc />
        protected override Task<FormState?> LoadCardAsync(CancellationToken routeToken) => Task.FromResult<FormState?>(
            new(new TerritorialEntityRecord { Id = 7, Type = ТипыТерриитории.Страны }, null));
    }

    private static BunitContext CreateContext(Queue<ScriptEntry>? script = null, string? export = null)
    {
        var context = new BunitContext();
        DapperColumnMapper.Initialize();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.Setup<ClayDraftRestore?>("clayDraftStore.registerRam", _ => true)
            .SetResult(new ClayDraftRestore("territory-fixture", false, 0, null));
        context.JSInterop.Setup<ClayDraftRestoreReadiness>("clayDraftStore.getRestoreReadiness", _ => true)
            .SetResult(new ClayDraftRestoreReadiness(true, [], []));
        context.JSInterop.Setup<long>("clayDraftStore.saveTypedScope", _ => true).SetResult(1);
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayAppSettings());
        EquipmentPeriodDialogHelpTests.AddThemeState(context);
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["URI_export_dir"] = export }).Build());
        context.Services.AddSingleton<ClayErrorService>();
        context.Services.AddSingleton<ClayFormWindowService>();
        context.Services.AddScoped<ClayDraftService>();
        context.Services.AddScoped<AuthenticationStateProvider, TestAuthenticationStateProvider>();
        context.Services.AddScoped(_ => new DbManager("Server=fixture", null,
            () => new ScriptedConnection(script ?? new Queue<ScriptEntry>([Script.Rows()]))));
        context.Render<MudPopoverProvider>();
        return context;
    }

    /// <summary>Тестовая загрузка выводит ошибки без соединения с БД.</summary>
    public class TerritoryWithInvalidFields : TerritorialEntityForm
    {
        /// <inheritdoc />
        protected override Task LoadAccessAsync(Employee user, CancellationToken routeToken) => Task.CompletedTask;

        /// <inheritdoc />
        protected override Task<FormState?> LoadCardAsync(CancellationToken routeToken)
        {
            Validation = TerritorialEntityRules.Validate(new TerritorialEntityRecord { Type = ТипыТерриитории.Страны });
            return Task.FromResult<FormState?>(null);
        }
    }

    /// <summary>Подключает редакторское хранилище для теста прямого отказа.</summary>
    public sealed class TerritoryWithDraftStorage : TerritoryWithInvalidFields
    {
        /// <inheritdoc />
        protected override bool CanRegisterDraft => true;

        /// <inheritdoc />
        protected override async Task<FormState?> LoadCardAsync(CancellationToken routeToken)
        {
            await base.LoadCardAsync(routeToken);
            return new FormState(new TerritorialEntityRecord { Type = ТипыТерриитории.Страны }, null);
        }
    }
}
