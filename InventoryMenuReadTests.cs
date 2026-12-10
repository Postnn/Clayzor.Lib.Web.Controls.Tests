using Kesco.App.Web.Inventory.Services;
using Microsoft.Extensions.Configuration;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет различимость пустого меню и отказа чтения.</summary>
public sealed class InventoryMenuReadTests
{
    /// <summary>Сетевой отказ относится к своему чтению, а не превращается в пустое меню.</summary>
    [Fact]
    public async Task MenuConnectivityFailure_IsNotASuccessfulEmptyResult()
    {
        var failure = SqlExceptionFactory.Create(53, "connection unavailable");
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Error(failure)]));
        using var db = new DbManager("Server=test", null, () => connection);

        Assert.Same(failure, await Assert.ThrowsAsync<SqlException>(() => InventoryMenuData.LoadAsync(db, null)));
    }

    /// <summary>Пустые группы и отсутствие запрошенной строки сами по себе не ошибка.</summary>
    [Fact]
    public async Task SuccessfulEmptyMenu_HasNoCurrentQuery()
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(), Script.Rows()]));
        using var db = new DbManager("Server=test", null, () => connection);

        var result = await InventoryMenuData.LoadAsync(db, 101);

        Assert.Empty(result.Items);
        Assert.Null(result.CurrentQuery);
    }

    /// <summary>Непустой ответ сохраняет конфигурацию контекстного отчёта.</summary>
    [Fact]
    public async Task MenuRows_KeepTheContextReportMetadata()
    {
        var menuRow = Script.Row(("КодЗапроса", 101), ("Запрос", "Группа"), ("ТипЗапроса", 2),
            ("ПунктМенюОтчета", "Личный отчёт"), ("ФормаОтчета", "@not_configured"));
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(menuRow)]));
        using var db = new DbManager("Server=test", null, () => connection);

        var result = await InventoryMenuData.LoadAsync(db, 101);

        Assert.Same(Assert.Single(result.Items), result.CurrentQuery);
        Assert.Equal(2, result.CurrentQuery!.QueryType);
        Assert.Equal("Личный отчёт", result.CurrentQuery.ReportMenuItem);
        Assert.Equal("@not_configured", result.CurrentQuery.ReportForm);
    }

    /// <summary>Ошибка необязательного чтения отчёта сохраняет уже полученные разделы.</summary>
    [Fact]
    public async Task ContextQueryFailure_PreservesTheMainMenu()
    {
        var menuRow = Script.Row(("КодЗапроса", 101), ("Запрос", "Группа"), ("ТипЗапроса", 2));
        var failure = SqlExceptionFactory.Create(53, "connection unavailable");
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(menuRow), Script.Error(failure)]));
        using var db = new DbManager("Server=test", null, () => connection);

        var result = await InventoryMenuData.LoadAsync(db, 102);

        Assert.Equal(101, Assert.Single(result.Items).Id);
        Assert.Null(result.CurrentQuery);
        Assert.True(result.ContextQueryLoadFailed);
    }

    /// <summary>Неисправная ссылка отчёта сообщает причину при активации и не открывает URL.</summary>
    [Theory]
    [InlineData("", "В настройках запроса не указана форма отчёта.")]
    [InlineData("@not_configured", "Не найден параметр конфигурации «not_configured».")]
    public async Task BrokenContextReport_ActivationExplainsTheFailure(string form, string expected)
    {
        var data = new InventoryMenuLoadResult
        {
            Items = [],
            CurrentQuery = new InventoryMenuQuery { Id = 101, ReportMenuItem = "Отчёт", ReportForm = form },
        };
        string? message = null;
        var items = InventoryMainMenuComposer.Build(data, 101, new ConfigurationBuilder().Build(),
            "https://inventory/", canOpenSettings: false, onReportError: error =>
            {
                message = error;
                return Task.CompletedTask;
            });
        var report = Assert.Single(items, item => item.Id == "context-report");

        Assert.False(report.Disabled);
        Assert.Null(report.Href);
        Assert.Null(message);
        Assert.NotNull(report.OnActivate);
        await report.OnActivate();
        Assert.Equal(expected, message);
    }
}