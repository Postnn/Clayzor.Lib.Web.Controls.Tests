using System.Reflection;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессия отказа списания оборудования на уровне SQL Server.</summary>
public sealed class ClayTriggerErrorTests
{
    /// <summary>Причина системного SQL-отказа тоже видна в сводке, без учётных данных.</summary>
    [Fact]
    public void OrdinarySqlFailureShowsReasonWithoutCredentials()
    {
        const string password = "RegressionSecret123";
        var errors = new ClayErrorService();
        var error = SqlExceptionFactory.Create(547, $"Запись связана с другой записью ({password}).");
        errors.HandleSqlError(error, $"Server=test;Password={password}", "UPDATE T SET Value=@Value", [("Value", 4)]);
        Assert.Equal("Запись связана с другой записью (***).", errors.ErrorMessage);
        Assert.DoesNotContain(password, errors.ConnectionString);
        Assert.DoesNotContain(password, errors.ExceptionDetails);
        Assert.Single(errors.CommandTexts);
    }

    /// <summary>Причина отказа видна один раз, обёртки остаются в деталях, баннер закрывается.</summary>
    [Theory]
    [InlineData("The transaction ended in the trigger. The batch has been aborted.")]
    [InlineData("Транзакция завершилась в триггере. Пакет прерван.")]
    public async Task PostingBeforeReceiptShowsOneDismissibleSqlError(string rollbackNotice)
    {
        const string reason = "Оборудование не может быть списано этой датой, т.к. оно находилось на бухгалтерском учёте на эту дату.";
        const string password = "RegressionSecret123";
        using var context = new BunitContext();
        context.Services.AddMudServices();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        var sql = SqlExceptionFactory.Create(3609, rollbackNotice);
        var add = typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var trigger = SqlExceptionFactory.Create(50000, reason).Errors[0];
        add.Invoke(sql.Errors, [trigger]);
        add.Invoke(sql.Errors, [trigger]);

        using var connection = new ScriptedConnection(new Queue<ScriptEntry>());
        using var db = new DbManager($"Server=test;Database=Inventory;User ID=user;Password={password}", errors, () => connection);
        await Assert.ThrowsAsync<SqlException>(() => db.RunDbAsync<int>(
            "UPDATE Equipment SET WrittenOff=@WrittenOff WHERE Id=@Id",
            new { WrittenOff = new DateTime(2026, 12, 1), Id = 42 },
            _ => throw sql));

        var panel = context.Render<ClayErrorBar>();
        var message = panel.Find(".clay-error-bar__message").TextContent;
        Assert.Equal(reason, message);
        Assert.DoesNotContain(rollbackNotice, panel.Markup);

        panel.Find(".clay-error-details").Click();
        var details = panel.FindAll(".clay-error-details-wrapper details");
        Assert.Equal(["Строка подключения", "Запрос", "Параметры", "Исключение и стек"],
            details.Select(block => block.QuerySelector("summary")!.TextContent));
        Assert.All(details, block => Assert.False(block.HasAttribute("open")));
        Assert.Contains("Database=Inventory", details[0].TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UPDATE Equipment SET WrittenOff", details[1].TextContent);
        Assert.Contains("WrittenOff", details[2].TextContent);
        Assert.Contains(rollbackNotice, details[3].TextContent);
        Assert.Contains(nameof(PostingBeforeReceiptShowsOneDismissibleSqlError), details[3].TextContent);
        Assert.DoesNotContain(password, panel.Markup);

        panel.Find("[aria-label='Закрыть сообщение об ошибке']").Click();
        Assert.Empty(panel.FindAll(".clay-error-bar"));
        Assert.False(errors.HasError);
    }
}
