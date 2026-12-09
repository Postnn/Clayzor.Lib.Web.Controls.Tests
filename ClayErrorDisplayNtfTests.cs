using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет доступность диагностики SQL без утечек и двойного сообщения.</summary>
public sealed class ClayErrorDisplayNtfTests
{
    /// <summary>SQL и обычные параметры остаются, секретные параметры и строка подключения скрыты.</summary>
    [Fact]
    public async Task ExpandedDetails_RedactsSyntheticSecretsThroughoutTheError()
    {
        await using var context = new BunitContext();
        context.Services.AddMudServices();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        var panel = context.Render<ClayErrorBar>();
        const string connectionSecret = "fixture-connection-only-7";
        const string parameterSecret = "fixture-parameter-only-9";
        var error = SqlExceptionFactory.Create(207, $"diagnostic contains {parameterSecret} and {connectionSecret}");
        await panel.InvokeAsync(() => errors.HandleSqlError(error,
            $"Server=fixture;Database=Inventory;User ID=fixture-user;Password={connectionSecret}",
            "SELECT @EquipmentId, @Password", [("@EquipmentId", 42), ("@Password", parameterSecret)]));

        Assert.DoesNotContain("SELECT @EquipmentId", panel.Markup);
        Assert.DoesNotContain(parameterSecret, panel.Markup);
        panel.Find(".clay-error-details").Click();
        Assert.Contains("SELECT @EquipmentId, @Password", panel.Markup);
        Assert.Contains("42", panel.Markup);
        Assert.DoesNotContain(parameterSecret, panel.Markup);
        Assert.DoesNotContain(connectionSecret, panel.Markup);
    }

    /// <summary>Команды пакета показывают параметры по строкам, не раскрывая PIN.</summary>
    [Fact]
    public async Task DynamicBatchFailure_KeepsParametersAndRedactsSimCodes()
    {
        const string pin = "5948";
        const string command = "UPDATE Fixture SET PIN=@PIN WHERE Id=@Id";
        var error = SqlExceptionFactory.Create(207, $"fixture failure: {pin}");
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Error(error)]));
        var errors = new ClayErrorService();
        using var db = new DbManager("Server=fixture;Database=Inventory", errors, () => connection);

        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            Clayzor.Lib.Entities.DynamicGrid.DynamicSql.ExecuteAsync(db, command,
                new[] { new { Id = 42, PIN = pin }, new { Id = 43, PIN = "2830" } }));

        Assert.Equal(command, Assert.Single(errors.CommandTexts));
        Assert.Contains(errors.Parameters, p => p.Name == "[0].Id" && Equals(p.Value, 42));
        Assert.Contains(errors.Parameters, p => p.Name == "[1].Id" && Equals(p.Value, 43));
        Assert.All(errors.Parameters.Where(p => p.Name.EndsWith(".PIN")), p => Assert.Equal("***", p.Value));
        Assert.DoesNotContain(pin, errors.ErrorMessage);
        Assert.DoesNotContain(pin, errors.ExceptionDetails);
    }

    /// <summary>Повтор загрузки доступен у грида, а SQL и его детали показаны только в общей панели.</summary>
    [Fact]
    public async Task DynamicGridRead_UsesOneErrorSurfaceWithDetails()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton(Options.Create(new ClayGridDynamicSettings()));
        var failure = SqlExceptionFactory.Create(207, "fixture invalid column");
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Error(failure)]));
        context.Services.AddSingleton(_ => new DbManager("Server=test", errors, () => connection));
        context.Services.AddSingleton(sp => new Clayzor.Lib.Web.Controls.Services.ClayFormWindowService(
            sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>()));
        var global = context.Render<ClayErrorBar>();
        var grid = context.Render<ClayGrid<ClayDynamicRow>>(p => p.Add(c => c.Options,
            new ClayGridOptions { Dynamic = true, DynamicGridId = 101 }));

        grid.WaitForAssertion(() => Assert.Contains("Не удалось загрузить данные запроса", grid.Markup));
        Assert.Single(grid.FindAll(".clay-grid-retry"));
        Assert.DoesNotContain("Детали ошибки", grid.Markup);
        Assert.DoesNotContain("fixture invalid column", grid.Markup);
        Assert.Single(global.FindAll(".clay-error-bar"));
        Assert.Contains("fixture invalid column", global.Markup);
        global.Find(".clay-error-details").Click();
        var details = global.Find(".clay-error-details-wrapper").TextContent;
        Assert.Contains("SELECT", details);
        Assert.Contains("101", details);
    }

    /// <summary>Локальный вывод не скрывает другую ошибку, а закрытие не выполняет действие.</summary>
    [Fact]
    public async Task InlineOwnership_DoesNotHideAnUnrelatedFailure()
    {
        await using var context = new BunitContext();
        context.Services.AddMudServices();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        var panel = context.Render<ClayErrorBar>();
        var older = SqlExceptionFactory.Create(207, "first read failure");
        var unrelated = SqlExceptionFactory.Create(207, "other read failure");
        await panel.InvokeAsync(() =>
        {
            errors.HandleSqlError(older, "Server=test", "SELECT Older", []);
            errors.HandleSqlError(unrelated, "Server=test", "SELECT Other", []);
            Assert.Null(errors.PresentInline(older));
            Assert.Null(errors.PresentInline(new InvalidOperationException("wrapper", unrelated)));
            errors.ReportOperationFailure("wrong surface", new InvalidOperationException("wrapper", unrelated));
        });
        Assert.Single(panel.FindAll(".clay-error-bar"));
        Assert.DoesNotContain("SELECT Other", panel.Markup);
        panel.Find(".clay-error-details").Click();
        Assert.Contains("SELECT Other", panel.Markup);
        panel.Find("button[aria-label='Закрыть сообщение об ошибке']").Click();
        Assert.Empty(panel.FindAll(".clay-error-bar"));
        Assert.False(errors.HasError);
    }
}
