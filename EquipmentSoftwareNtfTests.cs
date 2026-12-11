using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки уведомлений редактора установленного ПО.</summary>
public sealed class EquipmentSoftwareNtfTests
{
    private static readonly DateTime Day = new(2026, 12, 7);

    /// <summary>Неизменённая историческая запись закрывается без подтверждения и записи.</summary>
    [Fact]
    public async Task UnchangedHistoricalInstallationClosesWithoutWriting()
    {
        await using var context = CreateContext();
        var saved = new List<EquipmentSoftwareInstallation>();
        var (provider, editor, reference) = await OpenAsync(context, ValidInstallation(), saved);

        await ClickAsync(editor, "OK");

        Assert.NotNull(await reference.Result.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Empty(saved);
        Assert.Empty(provider.FindComponents<ConfirmDialog>());
    }

    /// <summary>Примечание поддерживает предел legacy и не обрезается при сохранении другого поля.</summary>
    [Theory]
    [InlineData(301)]
    [InlineData(1000)]
    public async Task LongNotesRoundTripWhenAnotherFieldChanges(int length)
    {
        await using var context = CreateContext();
        var saved = new List<EquipmentSoftwareInstallation>();
        var value = ValidInstallation();
        value.UninstalledAt = null;
        value.Notes = new string('Я', length);
        var (_, editor, _) = await OpenAsync(context, value, saved);

        var notes = editor.Find("textarea");
        Assert.Equal("1000", notes.GetAttribute("maxlength"));
        Assert.Equal(value.Notes, notes.TextContent);
        await editor.InvokeAsync(() => editor.Instance.Value.Distribution = "Новый дистрибутив");
        await ClickAsync(editor, "OK");

        Assert.Equal(new string('Я', length), Assert.Single(saved).Notes);
    }

    /// <summary>Отказ и изменение после открытия вопроса не отправляют запись.</summary>
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(true, true, 0)]
    public async Task UninstallRequiresConfirmationOfCurrentInput(bool confirm, bool editWhileWaiting, int expectedWrites)
    {
        await using var context = CreateContext();
        var saved = new List<EquipmentSoftwareInstallation>();
        var (provider, editor, _) = await OpenAsync(context, ValidInstallation(), saved);
        await editor.InvokeAsync(() => editor.Instance.Value.Notes = "новое значение");

        var pending = ClickAsync(editor, "OK");
        provider.WaitForAssertion(() => Assert.Contains("Вы уверены, что полностью удалили это ПО с оборудования?", provider.Markup));
        Assert.Empty(saved);
        if (editWhileWaiting)
            await editor.InvokeAsync(() => editor.Instance.Value.Notes = "значение изменилось после вопроса");
        await ClickAsync(provider.FindComponent<ConfirmDialog>(), confirm ? "Да, полностью удалено" : "Нет, не удалено");
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(expectedWrites, saved.Count);
        if (editWhileWaiting)
            Assert.Contains("Данные установки изменились", editor.Markup);
    }

    /// <summary>Ошибки предшествуют подтверждению и показываются вместе.</summary>
    [Fact]
    public async Task InvalidInstallationShowsAllErrorsBeforeConfirmation()
    {
        await using var context = CreateContext();
        var saved = new List<EquipmentSoftwareInstallation>();
        var (provider, editor, _) = await OpenAsync(context, new EquipmentSoftwareInstallation { UninstalledAt = Day }, saved);

        await ClickAsync(editor, "OK");

        Assert.Equal("Необходимо указать дату установки ПО!", editor.Find("[data-software-error-field='InstalledAt']").TextContent);
        Assert.Equal("Необходимо указать какое ПО установлено!", editor.Find("[data-software-error-field='SoftwareId']").TextContent);
        Assert.Equal("Необходимо указать где находится дистрибутив!", editor.Find("[data-software-error-field='Distribution']").TextContent);
        Assert.Equal(3, editor.FindAll(".equipment-ins-row .clay-field-change > [data-software-error-field]").Count);
        Assert.Empty(editor.FindAll(".mud-alert [data-software-error-field]"));
        var selector = editor.FindComponent<ClaySelect<SoftwareEquipmentLookup, int?>>();
        await selector.InvokeAsync(() => selector.Instance.ValidateAsync());
        Assert.True(selector.Instance.HasErrors);
        Assert.Empty(selector.FindAll(".clay-select-validation:not(.clay-select-read-error)"));
        Assert.Empty(provider.FindComponents<ConfirmDialog>());
        Assert.Empty(saved);
    }

    private static EquipmentSoftwareInstallation ValidInstallation() => new()
    {
        Id = 17, EquipmentId = 7, SoftwareId = 1, Installed = "Тестовое ПО",
        Distribution = "Тестовый дистрибутив", InstalledAt = Day.AddDays(-1), UninstalledAt = Day,
    };

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(),
            () => new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()])));
        context.Services.AddSingleton(new SoftwareEquipmentSelectDataSource(db));
        return context;
    }

    private static async Task<(IRenderedComponent<MudDialogProvider>, IRenderedComponent<EquipmentSoftwareDialog>, IDialogReference)>
        OpenAsync(BunitContext context, EquipmentSoftwareInstallation value, ICollection<EquipmentSoftwareInstallation> saved)
    {
        var provider = context.Render<MudDialogProvider>();
        var reference = await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentSoftwareDialog>(
            "Установленное ПО", new DialogParameters<EquipmentSoftwareDialog>
            {
                { item => item.Value, value },
                { item => item.EditorContext, new EquipmentEditorContext(7, 1, () => true) },
                { item => item.Save, draft =>
                    {
                        saved.Add(draft);
                        return Task.FromResult(EquipmentEditorSaveResult.Commit());
                    }
                },
            });
        return (provider, provider.FindComponent<EquipmentSoftwareDialog>(), reference);
    }

    private static Task ClickAsync<T>(IRenderedComponent<T> component, string text)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        component.FindAll("button").Single(button => button.TextContent.Trim() == text).ClickAsync();
}
