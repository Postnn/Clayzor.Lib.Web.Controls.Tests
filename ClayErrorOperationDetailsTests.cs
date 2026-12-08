using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Раскрываемые сведения ошибки операции в общей панели.</summary>
public sealed class ClayErrorOperationDetailsTests
{
    /// <summary>Исключение и его стек доступны только в раскрытой панели.</summary>
    [Fact]
    public void OperationExceptionIsRenderedOnlyInExpandedDetails()
    {
        using var context = new BunitContext();
        context.Services.AddMudServices();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        var error = Assert.Throws<InvalidOperationException>(ThrowJournalFailure);
        errors.ReportOperationFailure("Не удалось проверить журнал", error);
        var panel = context.Render<ClayErrorBar>();

        Assert.Contains("Не удалось проверить журнал", panel.Markup);
        Assert.DoesNotContain("Journal check failed", panel.Markup);
        panel.Find(".clay-error-details").Click();
        var details = panel.Find(".clay-error-details-wrapper").TextContent;
        Assert.Contains("Journal check failed", details);
        Assert.Contains(nameof(ThrowJournalFailure), details);

        panel.InvokeAsync(() => errors.ReportOperationFailure("Повторная проверка", error)).GetAwaiter().GetResult();
        Assert.DoesNotContain("Journal check failed", panel.Markup);
    }

    /// <summary>Панель использует контрастный вариант текущей темы и доступный переключатель.</summary>
    [Fact]
    public void ErrorPanelUsesOutlinedSurfaceAndKeyboardAccessibleToggle()
    {
        using var context = new BunitContext();
        context.Services.AddMudServices();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        errors.ReportOperationFailure("Ошибка операции", new InvalidOperationException("Failure"));
        var panel = context.Render<ClayErrorBar>();

        var alert = panel.Find(".clay-error-bar");
        Assert.Contains("mud-alert-outlined-error", alert.ClassList);
        Assert.DoesNotContain("mud-alert-filled-error", alert.ClassList);
        var toggle = panel.Find(".clay-error-details");
        Assert.Equal("BUTTON", toggle.TagName);
        Assert.Equal("false", toggle.GetAttribute("aria-expanded"));

        toggle.Click();
        Assert.Equal("true", panel.Find(".clay-error-details").GetAttribute("aria-expanded"));
    }

    /// <summary>Штатный DbManager передаёт в панель полный утверждённый состав SQL-ошибки.</summary>
    [Fact]
    public async Task DbManagerFailureRendersConnectionQueryParametersAndStack()
    {
        using var context = new BunitContext();
        context.Services.AddMudServices();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        var sql = SqlExceptionFactory.Create(50000, "trigger detail");
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Error(sql)]));
        using var db = new DbManager("Server=test;Database=Inventory", errors, () => connection);

        await Assert.ThrowsAsync<SqlException>(async () =>
            await db.QueryRequiredAsync<int>("SELECT @Value", new { Value = 42 }));
        var panel = context.Render<ClayErrorBar>();

        Assert.Contains("trigger detail", panel.Markup);
        panel.Find(".clay-error-details").Click();
        var details = panel.Find(".clay-error-details-wrapper").TextContent;
        Assert.Contains("Server=test;Database=Inventory", details);
        Assert.Contains("SELECT @Value", details);
        Assert.Contains("@Value", details);
        Assert.Contains("42", details);
        Assert.Contains(nameof(SqlException), details);
    }

    /// <summary>Прямой SQL batch через RunAsync также передаёт запрос, параметры, подключение и исключение.</summary>
    [Fact]
    public async Task DirectBatchFailureRendersFullSqlDetails()
    {
        using var context = new BunitContext();
        context.Services.AddMudServices();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        var sql = SqlExceptionFactory.Create(207, "Invalid column name 'BGP'");
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>());
        using var db = new DbManager("Server=test;Database=Inventory", errors, () => connection);

        await Assert.ThrowsAsync<SqlException>(() => db.RunDbAsync<int>(
            "SELECT BGP FROM Equipment WHERE Id=@EquipmentId",
            new { EquipmentId = 3 },
            _ => throw sql));
        var panel = context.Render<ClayErrorBar>();
        panel.Find(".clay-error-details").Click();

        var details = panel.Find(".clay-error-details-wrapper").TextContent;
        Assert.Contains("Server=test;Database=Inventory", details);
        Assert.Contains("SELECT BGP FROM Equipment WHERE Id=@EquipmentId", details);
        Assert.Contains("@EquipmentId", details);
        Assert.Contains("3", details);
        Assert.Contains(nameof(SqlException), details);
        Assert.Equal("Invalid column name 'BGP'", panel.Find(".clay-error-bar__message").TextContent);
        Assert.Contains("Invalid column name 'BGP'", details);
    }

    private static void ThrowJournalFailure() => throw new InvalidOperationException("Journal check failed");
}
