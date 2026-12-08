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

    /// <summary>Отказ инициализации грида виден у грида, а не второй раз в общей панели.</summary>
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
        Assert.Contains("Детали ошибки", grid.Markup);
        Assert.Empty(global.FindAll(".clay-error-bar"));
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
            Assert.Contains("first read failure", errors.PresentInline(older));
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
