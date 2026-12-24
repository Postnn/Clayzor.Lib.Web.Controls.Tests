using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Search = Kesco.App.Web.Stores.Components.Pages.Search;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Отдельный экземпляр Search и два независимых канала для синтетических данных.</summary>
internal sealed class Store146Screen : BunitContext
{
    internal readonly ScriptedConnection Persons;
    internal readonly FakeNavigationManager Nav = new();
    internal readonly IRenderedComponent<Search> Page;

    internal Store146Screen(string query, ScriptedConnection users, ScriptedConnection persons)
    {
        DapperColumnMapper.Initialize();
        Persons = persons;
        var errors = new ClayErrorService();
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddMudExtensions();
        Services.AddSingleton(errors);
        Services.AddSingleton<ISqlErrorHandler>(errors);
        Services.AddSingleton(new ClayAppSettings());
        Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton(new DbManager("Server=synthetic", errors, () => persons));
        Services.AddKeyedSingleton("DS_user", new DbManager("Server=synthetic-user", errors, () => users));
        Services.AddScoped<StoreUserContext>();
        Services.AddSingleton(new ClayFormWindowService(JSInterop.JSRuntime));
        Services.AddScoped<ClaySelectAdvancedSearchService>();
        Nav.NavigateTo("http://localhost/Search?" + query);
        Services.AddSingleton<NavigationManager>(Nav);
        Renderer.SetRendererInfo(new RendererInfo("Server", true));
        Page = Render<Search>();
    }

    internal const string Button = ".clay-search-entry button";
    internal const string Field = ".clay-search-input input";
    internal string? Text => Page.WaitForElement(Field).GetAttribute("value");
    internal void Input(string value) => Page.WaitForElement(Field).Input(value);
    internal void Find() => Page.WaitForElement(Button).Click();
    internal Task BeginFind() => Page.WaitForElement(Button).ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
    internal static ScriptEntry Employee(int id) => Script.Rows(Script.Row(("КодСотрудника",id),("Сотрудник","Фикстура")));
}
