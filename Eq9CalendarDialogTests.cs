using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.DBSelect.Employees;
using Clayzor.Lib.Web.DBSelect.Locations;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки календарной даты и движущегося now в редакторах EQ9-11.</summary>
public sealed class Eq9CalendarDialogTests
{
    /// <summary>Показывает статус только для разрешённого выбранного ID, не отправляя запись автоматически.</summary>
    [Theory]
    [InlineData(0, null)]
    [InlineData(3, "уволен")]
    [InlineData(null, "Сотрудник не доступен")]
    public async Task ResponsibleIssue_ShowsSelectedEmployeeNotice(int? status, string? expectation)
    {
        var entry = status is { } value
            ? Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Тестов А."), ("Состояние", value)))
            : new ScriptEntry { ReaderFactory = () =>
                {
                    var table = new System.Data.DataTable();
                    table.Columns.Add("КодСотрудника", typeof(int));
                    return table.CreateDataReader();
                } };
        await using var context = CreateResponsibleContext(entry);
        var provider = context.Render<MudDialogProvider>();
        await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentResponsibleDialog>(
            "Выдача", new DialogParameters<EquipmentResponsibleDialog>
            {
                { dialog => dialog.Mode, EquipmentResponsibleDialogMode.Issue },
                { dialog => dialog.EmployeeId, 4 },
            });
        var editor = provider.FindComponent<EquipmentResponsibleDialog>();
        if (expectation is null)
            Assert.Empty(editor.FindComponents<MudAlert>());
        else
            editor.WaitForAssertion(() =>
            {
                var alert = Assert.Single(editor.FindComponents<MudAlert>());
                Assert.Contains(expectation, alert.Markup);
                Assert.Equal(Severity.Error, alert.Instance.Severity);
            });
    }

    /// <summary>Изменённая дата показывает рекомендацию в прошлом и ошибку в будущем.</summary>
    [Theory]
    [InlineData(-1, "дата меньше текущей", Severity.Info)]
    [InlineData(1, "дата/время больше текущего", Severity.Error)]
    public async Task ResponsibleIssue_DateNoticeReflectsEditedDate(int offset, string message, Severity severity)
    {
        await using var context = CreateResponsibleContext();
        var provider = context.Render<MudDialogProvider>();
        var now = new DateTime(2026, 12, 8, 12, 0, 0);
        await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentResponsibleDialog>(
            "Выдача", new DialogParameters<EquipmentResponsibleDialog>
            {
                { dialog => dialog.Mode, EquipmentResponsibleDialogMode.Issue },
                { dialog => dialog.Now, now },
                { dialog => dialog.FromDate, now.Date },
                { dialog => dialog.FromTime, now.TimeOfDay },
            });
        var editor = provider.FindComponent<EquipmentResponsibleDialog>();
        Assert.Empty(editor.FindComponents<MudAlert>());
        var picker = editor.FindComponent<ClayDateTime>();
        await editor.InvokeAsync(() => picker.Instance.DateChanged.InvokeAsync(now.Date.AddDays(offset)));
        var alert = Assert.Single(editor.FindComponents<MudAlert>());
        Assert.Contains(message, alert.Markup);
        Assert.Equal(severity, alert.Instance.Severity);
    }

    /// <summary>Выдача сообщает о первом отсутствующем поле и не отправляет запись.</summary>
    [Theory]
    [InlineData("employee", "Не указан новый ответственный сотрудник!")]
    [InlineData("date", "Не указана дата выдачи оборудования!")]
    [InlineData("time", "Не указано время выдачи оборудования!")]
    public async Task ResponsibleIssue_ReportsExactMissingField(string field, string message)
    {
        await using var context = CreateResponsibleContext();
        var provider = context.Render<MudDialogProvider>();
        var now = new DateTime(2026, 12, 8, 12, 0, 0);
        var writes = 0;
        await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentResponsibleDialog>(
            "Выдача оборудования", new DialogParameters<EquipmentResponsibleDialog>
            {
                { dialog => dialog.Mode, EquipmentResponsibleDialogMode.Issue },
                { dialog => dialog.Now, now },
                { dialog => dialog.EmployeeId, field == "employee" ? null : 4 },
                { dialog => dialog.FromDate, field == "date" ? null : now.Date },
                { dialog => dialog.FromTime, field == "time" ? null : TimeSpan.Zero },
                { dialog => dialog.Save, _ =>
                    {
                        writes++;
                        return Task.FromResult(EquipmentEditorSaveResult.Commit());
                    }
                },
            });
        var editor = provider.FindComponent<EquipmentResponsibleDialog>();

        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.Contains(message, editor.Markup);
        Assert.Equal(0, writes);
    }

    /// <summary>SIM UI использует business Today и после исправления даты сохраняет тот же черновик.</summary>
    [Fact]
    public async Task SimServiceApply_UsesBusinessTodayInsteadOfServerToday()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        var businessToday = new DateTime(2099, 2, 28);
        var value = new EquipmentSimService
        {
            EquipmentId = 7,
            PhoneNumber = "79000000001",
            ServiceTypeId = "_TEST",
            ServiceName = "Test",
            DateFrom = businessToday.AddDays(1),
        };
        EquipmentSimService? saved = null;
        var provider = context.Render<MudDialogProvider>();
        await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentSimServiceDialog>(
            "SIM service", new DialogParameters<EquipmentSimServiceDialog>
            {
                { dialog => dialog.Value, value },
                { dialog => dialog.Today, businessToday },
                { dialog => dialog.Save, draft =>
                {
                    saved = draft;
                    return Task.FromResult(EquipmentEditorSaveResult.Commit());
                } },
            });
        var dialog = provider.FindComponent<EquipmentSimServiceDialog>();

        await dialog.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Contains("Дата подключения или отключения услуги не может быть в будущем!", dialog.Markup);
        Assert.Null(saved);

        dialog.Instance.Value.DateFrom = businessToday.AddHours(12);
        await dialog.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.Same(value, saved);
    }

    /// <summary>Открытый пять минут Responsible Editor получает новое now и принимает ввод, ставший текущим.</summary>
    [Fact]
    public async Task ResponsibleApply_AfterFiveMinutes_UsesCurrentClientNow()
    {
        await using var context = CreateResponsibleContext();
        var openedAt = new DateTime(2099, 2, 28, 10, 0, 0);
        var appliedAt = openedAt.AddMinutes(5);
        var getNowCalls = 0;
        EquipmentResponsibleDialogResult? saved = null;
        var provider = context.Render<MudDialogProvider>();
        await context.Services.GetRequiredService<IDialogService>().ShowAsync<EquipmentResponsibleDialog>(
            "Responsible", new DialogParameters<EquipmentResponsibleDialog>
            {
                { dialog => dialog.Mode, EquipmentResponsibleDialogMode.Issue },
                { dialog => dialog.Now, openedAt },
                { dialog => dialog.GetNow, () =>
                {
                    getNowCalls++;
                    return Task.FromResult(appliedAt);
                } },
                { dialog => dialog.EmployeeId, 4 },
                { dialog => dialog.FromDate, openedAt.Date },
                { dialog => dialog.FromTime, openedAt.AddMinutes(3).TimeOfDay },
                { dialog => dialog.ReturnDate, openedAt.Date },
                { dialog => dialog.Save, draft =>
                {
                    saved = draft;
                    return Task.FromResult(EquipmentEditorSaveResult.Commit());
                } },
            });
        var dialog = provider.FindComponent<EquipmentResponsibleDialog>();

        await dialog.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.Equal(1, getNowCalls);
        Assert.NotNull(saved);
        Assert.Equal(openedAt.AddMinutes(3), saved.FromLocal);
        Assert.Equal(openedAt.Date, saved.ReturnDate);
    }

    private static BunitContext CreateResponsibleContext(ScriptEntry? entry = null)
    {
        DapperColumnMapper.Initialize();
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        EquipmentPeriodDialogHelpTests.AddAppearance(context);
        context.Services.AddSingleton<IConfiguration>(new ConfigurationManager());
        context.Services.AddSingleton(new EmployeeSelectDataSource(CreateDb(entry ?? Script.Rows(
            Script.Row(("КодСотрудника", 4), ("Сотрудник", "Тестов А."), ("Employee", "Test A."))))));
        context.Services.AddSingleton(new LocationSelectDataSource(CreateDb()));
        return context;
    }

    private static DbManager CreateDb(params ScriptEntry[] entries) =>
        new("Server=test", new FakeSqlErrorHandler(), () => new ScriptedConnection(new Queue<ScriptEntry>(entries)));
}
