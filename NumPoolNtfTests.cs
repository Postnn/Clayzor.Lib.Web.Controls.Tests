using Bunit;
using System.Reflection;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages.Telefon;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет сообщения формы номера ТфОП по русским ресурсам legacy.</summary>
public sealed class NumPoolNtfTests
{
    /// <summary>В сводке сохранения перечислены все отсутствующие поля и итог.</summary>
    [Fact]
    public async Task MissingHeaderDisplaysLegacyValidationSummary()
    {
        await using var context = CreateContext();
        var editor = context.Render<NumPoolWithInvalidHeader>();

        var alert = editor.WaitForComponent<MudAlert>();
        Assert.Equal(Severity.Error, alert.Instance.Severity);
        Assert.Equal(
            ["Не заполнено поле «Номерная ёмкость»", "Не заполнено поле «Контроль»", "Не заполнено поле «Номер ТфОП»"],
            alert.FindAll("li").Select(line => line.TextContent));
        Assert.Contains("Неверно заполнены поля", alert.Markup);
        Assert.Contains("Запись не может быть сохранена.", alert.Markup);
    }

    /// <summary>Вопрос удаления номера сохраняет номер с ведущими нулями и отличает Да от Нет.</summary>
    [Theory]
    [InlineData("Да", true)]
    [InlineData("Нет", false)]
    public async Task DeleteQuestionShowsLegacyTextAndButtons(string button, bool accepted)
    {
        await using var context = CreateContext();
        var dialogs = context.Render<MudDialogProvider>();
        var editor = context.Render<NumPoolWithInvalidHeader>();
        var show = typeof(NumPool).GetMethod("ConfirmDeleteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var result = editor.InvokeAsync(() => (Task<bool>)show.Invoke(editor.Instance, ["0018"])!);

        var confirm = dialogs.WaitForComponent<ConfirmDialog>();
        Assert.Equal("Внимание!", confirm.Instance.Title);
        Assert.Equal("Вы уверены, что хотите удалить Номер ТфОП: 0018?", confirm.Instance.Message);
        confirm.FindAll("button").Single(item => item.TextContent.Trim() == button).Click();
        Assert.Equal(accepted, await result);
    }

    /// <summary>Во всех четырёх списках удаление отдельной связи не требует модального подтверждения.</summary>
    [Theory]
    [InlineData(NumPoolKind.Connection)]
    [InlineData(NumPoolKind.Customer)]
    [InlineData(NumPoolKind.Employee)]
    [InlineData(NumPoolKind.Phone)]
    public async Task RemoveLinkDispatchesOnlyTheSelectedId(NumPoolKind kind)
    {
        await using var context = CreateContext();
        var dialogs = context.Render<MudDialogProvider>();
        var removals = new List<int>();
        var section = context.Render<NumPoolUseSection>(parameters => parameters
            .Add(component => component.Kind, kind)
            .Add(component => component.Label, "Использование")
            .Add(component => component.Links, [new NumPoolLink(42, "Строка", 0, 0, null, null)])
            .Add(component => component.Editable, true)
            .Add(component => component.Remove, (int id) => removals.Add(id)));

        section.Find("button[title='Удалить связь'], button[aria-label='Удалить связь']").Click();
        Assert.Equal(42, Assert.Single(removals));
        Assert.Empty(dialogs.FindComponents<ConfirmDialog>());
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        DapperColumnMapper.Initialize();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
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

    /// <summary>Отображает в настоящей форме результат проверки незаполненной шапки.</summary>
    public sealed class NumPoolWithInvalidHeader : NumPool
    {
        /// <inheritdoc />
        protected override Task LoadAccessAsync(Employee user, CancellationToken routeToken) => Task.CompletedTask;

        /// <inheritdoc />
        protected override Task<FormState?> LoadCardAsync(CancellationToken routeToken)
        {
            Validation = NumPoolData.Validate(new NumPoolHeader { Number = "0", Control = null });
            return Task.FromResult<FormState?>(null);
        }
    }
}
