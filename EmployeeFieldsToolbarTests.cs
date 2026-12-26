using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Settings;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Controls.Themes;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Clayzor.Lib.Web.DBSelect.Persons;
using Kesco.App.Web.Users.Components.Pages;
using Kesco.App.Web.Users.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor.Services;
using MudBlazor.Extensions;
using Clayzor.Lib.Web.Controls.Components.Form;
using System.Security.Claims;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Переходы панели команд редактора на уровне компонентов.</summary>
public sealed class EmployeeFieldsToolbarTests
{
    private sealed class Operator(bool privileged) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "operator"), new Claim(ClaimTypes.Role, privileged ? @"TEST\Programists" : "Reader")], "Test"))));
    }

    /// <summary>Возврат исходного значения снимает изменения. Применить перечитывает запись, ОК закрывает окно.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 1, true, true)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 0, false)]
    [InlineData(false, 0, false)]
    public async Task ToolbarFollowsActualChanges(bool close, int affected, bool privileged = true, bool failRead = false)
    {
        DapperColumnMapper.Initialize();
        var commands = new Queue<ScriptEntry>();
        void Actor()
        {
            commands.Enqueue(Script.Rows(Script.Row(("КодСотрудника", 7), ("Сотрудник", "Оператор"))));
            commands.Enqueue(Script.Rows());
        }
        void Load(string notes)
        {
            Actor();
            commands.Enqueue(Script.Rows(Script.Row(("Id", 42), ("Status", 0), ("Login", "test"), ("Notes", notes))));
        }
        if (failRead) commands.Enqueue(Script.Error(SqlExceptionFactory.Create(547,"initial read")));
        Load("Исходное");
        Actor();
        if (privileged) commands.Enqueue(Script.Scalar(affected));
        if (!close && affected == 1) Load("Правка");

        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var errors = new ClayErrorService();
        var config = new ConfigurationBuilder().Build();
        var connection = new ScriptedConnection(commands, emulateEquipmentIdentity: false);
        var db = new DbManager("Server=test", errors, () => connection);
        var doc = new DbManager("Server=test", errors, () => connection);
        var services = ctx.Services;
        services.AddMudServices();
        services.AddMudExtensions();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<AuthenticationStateProvider>(new Operator(privileged));
        services.AddSingleton(new ClayAppSettings());
        services.AddSingleton(errors);
        services.AddSingleton<ISqlErrorHandler>(errors);
        services.AddSingleton(db);
        services.AddKeyedSingleton<DbManager>("DS_doc",doc);
        services.AddSingleton(new PersonSelectDataSource(new DbManager("Server=test", errors, () => connection)));
        services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        services.AddSingleton<ClayThemeState>();
        services.AddSingleton<ClayDensityState>();
        services.AddSingleton<UsersCircuit>();
        services.AddSingleton<EmployeeAccount>();
        services.AddSingleton(TimeProvider.System);
        var page = ctx.Render<EmployeeFieldsEditor>(p => p.Add(x => x.EmployeeId, 42));
        const string selector = ".clay-entity-form-toolbar .clay-form-toolbar-button";
        const string notes = ".users-ext-wide input";
        bool Disabled() => page.FindAll(selector)[1].HasAttribute("disabled");
        if (failRead)
        {
            page.WaitForElement(selector);
            await page.FindAll(selector).Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync();
        }
        page.WaitForAssertion(() => Assert.Equal(6, page.FindAll(selector).Count));
        Assert.Equal("OK", page.FindAll(selector)[0].TextContent.Trim());
        Assert.Equal("Применить", page.FindAll(selector)[1].TextContent.Trim());
        Assert.True(page.FindAll(selector)[0].HasAttribute("disabled"));
        Assert.False(page.FindComponent<ClayDropDownList<string, int?>>().Instance.Options!.ReadOnly);
        Assert.False(page.FindComponent<ClayDropDownList<string, string>>().Instance.Options!.ReadOnly);
        Assert.Empty(page.FindAll(".users-ext .clay-text input[readonly], .users-ext .clay-select-input[readonly], .users-ext .clay-checkbox--disabled"));
        Assert.True(Disabled());
        void Input(string value) => page.FindAll(notes).Last().Input(value);
        Input("Правка");
        page.WaitForAssertion(() => Assert.False(Disabled()));
        Input("Исходное");
        page.WaitForAssertion(() => Assert.True(Disabled()));
        Input("Правка");
        page.WaitForAssertion(() => Assert.False(Disabled()));
        page.FindAll(selector)[close ? 0 : 1].Click();
        page.WaitForAssertion(() => Assert.Empty(commands));
        page.WaitForAssertion(() => Assert.Equal(affected == 1, Disabled()));
        Assert.Equal("Правка", page.FindAll(notes).Last().GetAttribute("value"));
        Assert.Equal(close && affected == 1 ? 1 : 0, ctx.JSInterop.Invocations.Count(x => x.Identifier == "window.close"));
        var writes = connection.CommandLog.Where(x => x.Contains("UPDATE dbo.Сотрудники"));
        if (privileged) Assert.Single(writes);
        else
        {
            Assert.Empty(writes);
            Assert.Contains("Нет прав на изменение данных", page.Markup);
        }
    }
}
