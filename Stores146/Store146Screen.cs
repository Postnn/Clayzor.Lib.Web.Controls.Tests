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

    internal static EventCallback SavedQuery(IRenderedComponent<IComponent> host)
    {
        var grid=host.FindComponent<Clayzor.Lib.Web.Controls.Components.Grid.ClayGrid<object>>().Instance;
        var query=grid.OnQueryChanged;
        return EventCallback.Factory.Create(grid,()=>query.InvokeAsync(new(){PageNumber=1,PageSize=50}));
    }

    internal const string Form = ".store-grid-form";
    internal const string Field = ".clay-grid-search input";
    internal string? Text => Page.WaitForElement(Field).GetAttribute("value");
    private string? _typing;
    internal void Input(string value) { _typing=value; Page.WaitForElement(Field).Input(value); }
    internal void Find()
    {
        if (_typing is null) Page.WaitForElement(Form).Submit();
        else { _typing=null; Page.Find(Field).Blur(); }
    }
    internal Task BeginFind()
    {
        if (_typing is not {} text) return Page.WaitForElement(Form).SubmitAsync();
        _typing=null;
        return AwaitSearch(Page,text);
    }

    // Встроенное поле само начинает запрос после паузы. Не отправлять второй клик.
    internal static async Task AwaitSearch<T>(IRenderedComponent<T> host,string text) where T:class,IComponent
    {
        await host.Find(Field).BlurAsync(new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
    }

    internal static Task Type<T>(IRenderedComponent<T> host,string text) where T:class,IComponent
    {
        host.Find(Field).Input(text);
        return AwaitSearch(host,text);
    }
    internal static ScriptEntry Employee(int id) => Script.Rows(Script.Row(("КодСотрудника",id),("Сотрудник","Фикстура")));
}
