using System.Reflection;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.TerritorialEntity;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages.TerritorialEntity;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет вывод ошибок и закрытие карточки телефонного кода.</summary>
public sealed class PhoneCodeEntityNtfTests
{
    /// <summary>Ненайденный код не превращается в создание, закрытие сначала освежает вызывающее окно.</summary>
    [Fact]
    public async Task MissingCodeWarnsAndCloseRefreshesOpener()
    {
        await using var context = CreateContext();
        var editor = context.Render<MissingPhoneCode>();
        var alert = editor.WaitForComponent<MudAlert>();
        Assert.Equal(Severity.Warning, alert.Instance.Severity);
        Assert.Contains("Сообщение", alert.Markup);
        Assert.Contains("Телефонный код 0010 не найден или недоступен!", alert.Markup);
        Assert.Empty(editor.FindAll(".territorial-form-fields"));
        Assert.Empty(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);

        await alert.Find("button").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var calls = context.JSInterop.Invocations.Where(call =>
            call.Identifier is "clayModelEquipmentForm.refreshOpener" or "clayModelEquipmentForm.close");
        Assert.Equal(["clayModelEquipmentForm.refreshOpener", "clayModelEquipmentForm.close"],
            calls.Select(call => call.Identifier));
    }

    /// <summary>Заголовок и итог сводки видны, вопрос удаления имеет исходный контекст.</summary>
    [Theory]
    [InlineData("Да", true)]
    [InlineData("Нет", false)]
    public async Task ValidationSummaryAndDeleteQuestionUseLegacyText(string answer, bool accepted)
    {
        await using var context = CreateContext();
        var dialogs = context.Render<MudDialogProvider>();
        var editor = context.Render<InvalidPhoneCode>();
        var alert = editor.WaitForComponent<MudAlert>();
        Assert.Equal(Severity.Error, alert.Instance.Severity);
        Assert.Contains("Неверно заполнены поля", alert.Markup);
        Assert.Contains("Запись не может быть сохранена.", alert.Markup);

        var confirmDelete = typeof(PhoneCodeEntityForm).GetMethod("ConfirmPhoneCodeDeleteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var result = editor.InvokeAsync(() => (Task<bool>)confirmDelete.Invoke(editor.Instance, null)!);
        var confirm = dialogs.WaitForComponent<ConfirmDialog>();
        Assert.Equal("Сообщение", confirm.Instance.Title);
        Assert.Equal("Вы уверены, что хотите удалить информацию о телефонном коде?", confirm.Instance.Message);
        confirm.FindAll("button").Single(button => button.TextContent.Trim() == answer).Click();
        Assert.Equal(accepted, await result);
    }

    /// <summary>Фокус на первом ошибочном поле учитывает допустимый нулевой тип.</summary>
    [Fact]
    public async Task InvalidLengthRequestsLengthFocus()
    {
        await using var context = CreateContext();
        var editor = context.Render<InvalidPhoneCode>();
        editor.WaitForComponent<MudAlert>();
        var method = typeof(PhoneCodeEntityForm).GetMethod("FocusInvalidFieldAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var input = new PhoneCodeEntityRecord { TerritoryId = 42, Code = "0010", Length = -1, TypeId = 0 };

        await editor.InvokeAsync(() => (Task)method.Invoke(editor.Instance, [input])!);

        Assert.Equal("phone-code.length", Assert.Single(context.JSInterop.Invocations["clayNumPool.focus"]).Arguments[1]);
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        DapperColumnMapper.Initialize();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton<ClayErrorService>();
        context.Services.AddSingleton<ClayFormWindowService>();
        context.Services.AddSingleton<ClaySelectAdvancedSearchService>();
        context.Services.AddScoped<ClayDraftService>();
        context.Services.AddScoped<AuthenticationStateProvider, TestAuthenticationStateProvider>();
        context.Services.AddScoped(_ => new DbManager("Server=fixture", null,
            () => new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(), Script.Rows()]))));
        context.Render<MudPopoverProvider>();
        return context;
    }

    /// <summary>Вызывает штатное чтение с пустым результатом из SQL-фикстуры.</summary>
    public sealed class MissingPhoneCode : PhoneCodeEntityForm
    {
        /// <inheritdoc />
        protected override Task LoadAccessAsync(Employee user, CancellationToken routeToken) => Task.CompletedTask;

        /// <inheritdoc />
        protected override Task<FormState?> LoadCardAsync(CancellationToken routeToken)
        {
            QueryId = "0010";
            return base.LoadCardAsync(routeToken);
        }
    }

    /// <summary>Отображает сводку без редактирования реальной записи.</summary>
    public sealed class InvalidPhoneCode : PhoneCodeEntityForm
    {
        /// <inheritdoc />
        protected override Task LoadAccessAsync(Employee user, CancellationToken routeToken) => Task.CompletedTask;

        /// <inheritdoc />
        protected override Task<FormState?> LoadCardAsync(CancellationToken routeToken)
        {
            Validation = TerritorialEntityRules.Validate(new PhoneCodeEntityRecord { TypeId = -1 });
            return Task.FromResult<FormState?>(null);
        }
    }
}
