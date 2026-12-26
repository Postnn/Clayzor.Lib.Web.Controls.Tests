using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>PE-027: первое открытие формы использует actor текущей загрузки.</summary>
public sealed class WorkplaceFormP27Tests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public WorkplaceFormP27Tests() => DapperColumnMapper.Initialize();

    /// <summary>Actor 4 доходит до проверки доступа, затем состояние загружается один раз.</summary>
    [Fact]
    public async Task FirstLoadUsesResolvedActor()
    {
        const string state = "<State><Employee>Иванов</Employee><PlaceType>1</PlaceType></State>";
        using var connection = new ScriptedConnection(new([
            Employee(), Script.Rows(Script.Row(("Value", 1))), Script.Rows(Script.Row(("Value", state)))
        ]), false);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/Location.aspx?id=42");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => connection));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddSingleton(new Clayzor.Lib.Web.DBSelect.Locations.LocationSelectDataSource(
            new DbManager("Server=locations", errors, () => new ScriptedConnection(new(), false))) { AllOpen = true });
        var page = ctx.Render<Workplace>();
        page.WaitForAssertion(() => Assert.True(page.Markup.Contains("Иванов"), page.Markup));
        var access = connection.ParameterLog[connection.CommandLog.IndexOf(SQLQueries.SELECT_WorkplaceAccess)];
        Assert.Equal(4, access["ActorId"]);
        Assert.Equal(42, access["EmployeeId"]);
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.SELECT_WorkplaceState));
    }

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
}
