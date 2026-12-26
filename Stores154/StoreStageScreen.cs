using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Search = Kesco.App.Web.Stores.Components.Pages.Search;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Раздельные синтетические каналы настроек и каталога для проверок S07/S08.</summary>
internal sealed class StoreStageScreen : BunitContext
{
    internal readonly ScriptedConnection Persons, Users;
    internal readonly IRenderedComponent<Search> Page;
    internal readonly ClayErrorService Errors=new();
    internal readonly IRenderedComponent<MudBlazor.MudPopoverProvider> Popovers;
    internal bool Allowed=true, Offline, Foreign, DelayCatalog, LateFailure;
    internal readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal string? FailKey;
    internal bool AppliedBeforeFailure;
    internal readonly List<string> Writes=[];
    internal string Language="ru";
    internal int Actor=54;
    internal readonly Dictionary<string,string> Profile;

    internal StoreStageScreen(string query, ScriptedConnection persons, bool mapped=true, Dictionary<string,string>? profile=null, TimeProvider? clock=null)
    {
        DapperColumnMapper.Initialize();
        Profile=profile??[];
        Persons=persons;
        Users=new(new(),false){ Respond=cmd=>
        {
            var args=cmd.Parameters;
            if(args.Contains("WindowsPrincipal"))
                return Script.Rows(Script.Row(("КодСотрудника",Actor),("Язык",Language)));
            if(args.Contains("Name"))
            {
                var key=(string)args["Name"].Value!;
                Writes.Add(key);
                if(key!=FailKey || AppliedBeforeFailure) Profile[key]=(string)args["Value"].Value!;
                if(key==FailKey) return new ScriptEntry { Started=Started, Release=Release,
                    Exception=SqlExceptionFactory.Create(547,"profile") };
                return Script.NonQuery();
            }
            if(args.Contains("Clid"))
                return Script.Rows(Profile.Select(p=>Script.Row(("Name",p.Key),("Value",p.Value))).ToArray());
            if(!args.Contains("Kind")) return Script.Rows();
            Assert.Equal("Склады",args["Kind"].Value);
            if(Offline) return Script.Error(SqlExceptionFactory.Create(547,"catalog offline"));
            var ru=(bool)args["Russian"].Value!;
            var items=Script.Rows(Script.Row(("Id",801),("Kind","Склады"),("Caption",ru?"С IBAN":"With IBAN")),
                Script.Row(("Id",802),("Kind",Foreign?"Лица":"Склады"),("Caption",ru?"С местом":"With storage")));
            if(!DelayCatalog) return items;
            DelayCatalog=false;
            return new ScriptEntry { Rows=items.Rows, Started=Started, Release=Release, IgnoreCancellation=true,
                Exception=LateFailure?SqlExceptionFactory.Create(547,"late"):null };
        }};
        JSInterop.Mode=JSRuntimeMode.Loose;
        if(clock!=null) Services.AddSingleton(clock);
        Services.AddMudServices();
        Services.AddMudExtensions();
        Services.AddSingleton(Errors);
        Services.AddSingleton<ISqlErrorHandler>(Errors);
        Services.AddSingleton(new ClayAppSettings());
        Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string,string?> { ["URI_person_form"]="https://fixture.invalid/Dossier" }).Build());
        Services.AddSingleton(new DbManager("Server=synthetic",Errors,()=>Persons));
        Services.AddKeyedSingleton("DS_user",new DbManager("Server=user",Errors,()=>Users));
        if(mapped)
        {
            Services.AddSingleton(new StoreQueryRule(801,StoreQueryPredicate.HasIban,x=>x.Id==54));
            Services.AddSingleton(new StoreQueryRule(802,StoreQueryPredicate.HasStorage,x=>x.Id==54 && Allowed));
        }
        Services.AddScoped<StoreUserContext>();
        Services.AddTransient<StoreDelivery>();
        Services.AddSingleton(new ClayFormWindowService(JSInterop.JSRuntime));
        Services.AddScoped<ClaySelectAdvancedSearchService>();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Search?"+query);
        Services.AddSingleton<NavigationManager>(nav);
        Renderer.SetRendererInfo(new RendererInfo("Server",true));
        Popovers=Render<MudBlazor.MudPopoverProvider>();
        Page=Render<Search>();
    }

    internal Task Click(string selector)=>Page.Find(selector).ClickAsync(new MouseEventArgs());
    internal Task Find()=>Page.Find(Store146Screen.Form).SubmitAsync();
    internal Task Next()=>Page.FindAll(".clay-grid-paginator button")[^2].ClickAsync(new MouseEventArgs());
}
