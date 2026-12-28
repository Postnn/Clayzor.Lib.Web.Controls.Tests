using Clayzor.Lib.Entities;
using Clayzor.Lib.Web.Controls.Assets;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http.HttpResults;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Components.Server.Circuits;

using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Stores.Components.Layout;
using System.Data.Common;
using System.Net;
using System.Security.Claims;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Controls.Themes;
using Clayzor.Lib.Web.Settings;
using App = Kesco.App.Web.Stores.Components.App;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Только loopback, реальные Razor и локальная статика Stores, вместо подключений ScriptedConnection.</summary>
public sealed class StoreBrowser04Tests
{
    private sealed class LocalFactAttribute : FactAttribute
    {
        public LocalFactAttribute()
        {
            if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STORES_BROWSER04"))) Skip="Ручной прогон #165 на синтетике";
        }
    }

    private sealed class Preferences(IHttpContextAccessor http) : IClayThemePreferenceStore,IClayDensityPreferenceStore
    {
        Task<string?> IClayThemePreferenceStore.LoadAsync(CancellationToken token)=>Task.FromResult(http.HttpContext?.Request.Cookies["test-theme"]);
        Task<string?> IClayDensityPreferenceStore.LoadAsync(CancellationToken token)=>Task.FromResult(http.HttpContext?.Request.Cookies["test-density"]);
        public Task SaveAsync(string value,CancellationToken token)=>Task.CompletedTask;
    }


    private readonly ConcurrentQueue<object> _events=new();
    private readonly TaskCompletionSource _release=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _writes;

    private ScriptEntry Reply(DbCommand cmd,int actor,bool project)
    {
        var p=cmd.Parameters;
        var sql=cmd.CommandText;
        int Num(string n)=>p.Contains(n) && int.TryParse(p[n].Value?.ToString(),out var i)?i:0;
        if(p.Contains("WindowsPrincipal"))
        {
            _events.Enqueue(new{kind="actor",actor});
            return Store146Screen.Employee(actor);
        }
        if(sql==SQLQueries.StoreReferencesAllowed)return Script.Rows(Script.Row(("Root",4)));
        if(sql.Contains("НастройкиУсловия") && p.Contains("Kind"))
            return Script.Rows(Script.Row(("Id",801),("Kind","Склады"),("Caption","С IBAN")));
        if(sql==SQLQueries.SP_Лица_Поиск && p.Cast<DbParameter>().Any(x=>x.Value is string text && text.Contains("Late")))
        {
            _events.Enqueue(new{kind="delayed-lookup"});
            return new ScriptEntry{Rows=Script.Rows(Script.Row(("КодЛица",9),("Кличка","Late"))).Rows,
                Release=_release,IgnoreCancellation=true};
        }
        if(sql==SQLQueries.SP_Лица_Поиск)
            return Script.Rows(Script.Row(("КодЛица",8),("Кличка","Север")),Script.Row(("КодЛица",7),("Кличка","Вектор")));
        if(sql.Contains("МестоХранения Name FROM") && Num("Id")==6)
            return Script.Rows(Script.Row(("Id",6),("Name","Площадка № 6")));
        if(sql.Contains("МестоХранения Name FROM") && Num("Id")==0)
            return Script.Rows(Script.Row(("Id",3),("Name","Терминал № 2")),Script.Row(("Id",6),("Name","Площадка № 6")));
        if(sql==SQLQueries.StoreCardRead)
        {
            var id=Num("Id");
            _events.Enqueue(new{kind="card",actor,id});
            if(id==42 && _writes==0 && Environment.GetEnvironmentVariable("STORES_BROWSER_CONTRACT")=="1")
            {
                var response=StoreUiBrowserTests.Reply(cmd);
                response.Rows![0]["Agreement"]=61;
                return response;
            }
            if(id==45) return new ScriptEntry{Rows=StoreWriteTests.Row(id).Rows,Release=_release,IgnoreCancellation=true};
        }
        if(sql==SQLQueries.SELECT_PersonAccessSnapshot)
        {
            _events.Enqueue(new{kind="access",id=Num("PersonId"),project});
            return Script.Rows(Script.Row(("PersonId",7),("AccessLevel",2),("PersonType",1),
                ("Verified",true),("BusinessProjectId",project?42:null)));
        }
        if(sql==SQLQueries.SELECT_PersonDossierSections || sql==SQLQueries.SP_PersonDossierMenu)return Script.Rows();
        if(p.Contains("Person"))_events.Enqueue(new{kind="print-read",person=Num("Person")});
        if(sql==SQLQueries.StoreWrite)
        {
            _events.Enqueue(new{kind="synthetic-save",number=Interlocked.Increment(ref _writes)});
            return StoreWriteTests.Result(42);
        }
        if(sql==SQLQueries.StoreCardRead && Num("Id")==42 && _writes>0)return StoreWriteTests.Row();
        if(sql==SQLQueries.StoreCardRead && Num("Id")==44)return Script.Rows();
        if(sql==SQLQueries.StoreCardRead && Num("Id")==43)
            return Script.Rows(Script.Row(("Id",43),("Name","Второй склад"),("Type",21),("Manager",7),("Keeper",8),("Resource",4),("Storage",3)));
        if(sql==SQLQueries.StoreReportList && Num("Id")==0)return Script.Rows();
        if(p.Contains("Name") && (p.Contains("Clid") || sql.Contains("Настройки")))
        {
            _events.Enqueue(new{kind="preference",clid=Num("Clid")});
            return Script.NonQuery();
        }
        if((p.Contains("Start") && sql.Contains("Склад")) || p.Contains("__start") || sql.Contains("GROUP BY Branch"))
        {
            var pattern=p.Contains("Pattern")?p["Pattern"].Value?.ToString():"";
            var delayed=pattern?.Contains("slow",StringComparison.OrdinalIgnoreCase)==true;
            var iban=sql.Contains("Iban IS NOT NULL",StringComparison.OrdinalIgnoreCase);
            var active=sql.Contains("ValidFrom <=");
            var inverse=sql.Contains("ValidFrom >");
            var excluded=Num("Excluded1");
            var group=sql.Contains("GROUP BY Branch");
            var start=Math.Max(1,Num("Start")+Num("__start"));
            var finish=Num("Finish")+Num("__end");
            var desc=sql.Contains("Name DESC")||sql.Contains("Склад DESC");
            var ids=Enumerable.Range(1,95).Where(i=>i!=excluded && (!iban||i%2==0) &&
                (!active||i%3!=0) && (!inverse||i%3==0)).ToArray();
            if(pattern?.Contains("fast",StringComparison.OrdinalIgnoreCase)==true)ids=[12];
            if(delayed)ids=[13];
            if(pattern?.Contains("нет")==true)ids=[];
            var ordinary=p.Cast<DbParameter>().Any(x=>x.Value is string text && text.Contains("01"));
            if(ordinary)ids=ids.Where(i=>i==1).ToArray();
            if(desc)Array.Reverse(ids);
            if(p.Contains("key0"))ids=ids.Where(i=>Branch(i)==p["key0"].Value?.ToString()).ToArray();
            string Branch(int i)=>i%2==0?"Юг":"Север";
            _events.Enqueue(new{kind="search",actor,group,delayed,iban,active,inverse,excluded,start,finish,desc,
                ordinary,count=ids.Length,first=ids.FirstOrDefault(),hasManager=p.Cast<DbParameter>().Any(x=>x.Value is 7)});
            if(group)return Script.Rows(ids.GroupBy(Branch).Select(g=>Script.Row(("K0",g.Key),("Cnt",g.Count()))).ToArray());
            var rows=Script.Rows(ids.Skip(start-1).Take(Math.Max(0,finish-start+1)).Select(i=>Script.Row(
                ("Id",i),("Name",i==42 && _writes>0?"Dock":$"Склад № {i:00}"),("Iban",i%2==0?"IB"+i:""),
                ("Total",ids.Length),("Storage","Терминал № 2"),("TypeName","Склад"),("Resource","Товары"),
                ("Keeper","Север"),("KeeperId",8),("Manager","Вектор"),("ManagerId",7),("ManagerDepartment","Логистика"),
                ("Branch",Branch(i)),("Note","Основной"),("ValidFrom",new DateTime(2025,1,1)),
                ("ValidThrough",i%3==0?new DateTime(2025,12,31):null))).ToArray());
            return delayed?new ScriptEntry{Rows=rows.Rows,Release=_release,IgnoreCancellation=true}:rows;
        }
        return StoreUiBrowserTests.Reply(cmd);
    }

    private sealed class TraceCircuit(ConcurrentQueue<object> events) : CircuitHandler
    {
        private readonly string _key=Guid.NewGuid().ToString("N")[..8];
        /// <inheritdoc/>
        public override Task OnConnectionUpAsync(Circuit circuit,CancellationToken token)
        {
            events.Enqueue(new{kind="up",slot=_key});
            return Task.CompletedTask;
        }
        /// <inheritdoc/>
        public override Task OnConnectionDownAsync(Circuit circuit,CancellationToken token)
        {
            events.Enqueue(new{kind="down",slot=_key});
            return Task.CompletedTask;
        }
    }

    /// <summary>Только обёртка вокруг неизменённого меню досье.</summary>
    public sealed class Menu : ComponentBase
    {
        /// <inheritdoc/>
        protected override void BuildRenderTree(RenderTreeBuilder b)
        {
            b.OpenComponent<MainLayout>(0);
            b.AddAttribute(1,"Body",(RenderFragment)(child=>{
                child.OpenComponent<PersonDossierSections>(0);
                child.AddAttribute(1,"PersonId",7);
                child.AddAttribute(2,"PersonType",1);
                child.AddAttribute(3,"CurrentUser",new Clayzor.Lib.Entities.Inventory.Employee{Id=54,Language="ru"});
                child.AddAttribute(4,"ShowMainMenu",true);
                child.CloseComponent();
            }));
            b.CloseComponent();
        }
    }

    /// <summary>Изолированный корень тестового меню.</summary>
    public sealed class MenuDocument : ComponentBase
    {
        /// <inheritdoc/>
        protected override void BuildRenderTree(RenderTreeBuilder b)
        {
            b.AddMarkupContent(0,"<!doctype html><html lang='ru'><head><base href='/'><meta charset='utf-8'>");
            b.OpenComponent<ClayAssetHead>(1);
            b.AddAttribute(2,"Assets",ClayAssetPath.Local);
            b.CloseComponent();
            b.AddMarkupContent(3,"</head><body>");
            b.OpenComponent<Menu>(4);
            b.AddComponentRenderMode(new InteractiveServerRenderMode(false));
            b.CloseComponent();
            b.OpenComponent<ClayAssetScripts>(5);
            b.AddAttribute(6,"Assets",ClayAssetPath.Local);
            b.CloseComponent();
            b.AddMarkupContent(7,"</body></html>");
        }
    }
    /// <summary>Запускается вручную только на время тестирования #165.</summary>
    [LocalFact]
    public async Task RunFixture()
    {
        var root=Environment.GetEnvironmentVariable("STORES_BROWSER04")!;
        var port=int.Parse(Environment.GetEnvironmentVariable("STORES_BROWSER_PORT")!);
        if(port is <15260 or >15269) throw new InvalidOperationException();
        var prefix=Environment.GetEnvironmentVariable("STORES_BROWSER_VIRTUAL")=="1"?"/virtual":"";
        var drafts=Environment.GetEnvironmentVariable("STORES_BROWSER_DRAFTS")=="1";
        var url=$"http://127.0.0.1:{port}"+prefix;
        DapperColumnMapper.Initialize();
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(App).Assembly.GetName().Name,
            EnvironmentName="Development",ContentRootPath=root});
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Configuration["URI_person_form"]=url+"/__party";
        builder.Configuration["URI_store_person"]=url+"/StorePerson.aspx?clid=75";
        builder.Configuration["URI_Report"]=url+"/__report";
        builder.Configuration["URI_editor"]=url+"/Store.aspx";
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole().SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseStaticWebAssets().ConfigureKestrel(k=>k.Listen(IPAddress.Loopback,port));
        var s=builder.Services;
        s.AddDataProtection().UseEphemeralDataProtectionProvider();
        s.AddHttpContextAccessor();
        s.AddSingleton(new ClayAppSettings());
        s.AddScoped<ClayErrorService>();
        s.AddScoped<ISqlErrorHandler>(sp=>sp.GetRequiredService<ClayErrorService>());
        DbManager Db(IServiceProvider sp)
        {
            var http=sp.GetRequiredService<IHttpContextAccessor>().HttpContext;
            var actor=http?.Request.Cookies["test-actor"]=="87"?87:54;
            var project=http?.Request.Cookies["test-project"]!="none";
            return new("Server=synthetic",sp.GetRequiredService<ClayErrorService>(),()=>new ScriptedConnection(new(),false)
                {AllowTransactions=true,Respond=cmd=>Reply(cmd,actor,project)});
        }
        s.AddScoped(Db);
        foreach(var key in new[]{"DS_user","DS_person","DS_doc"})s.AddKeyedScoped(key,(sp,_)=>Db(sp));
        s.AddScoped<StoreUserContext>();
        s.AddClayEntityPresence();
        s.AddScoped<CircuitHandler>(_=>new TraceCircuit(_events));
        s.AddScoped<ClayDbReconnectService>();
        s.AddScoped<ClayFormWindowService>();
        s.AddTransient<StoreDelivery>();
        s.AddScoped<ClaySelectAdvancedSearchService>();
        s.AddSingleton<ClayDialogRegistry>();
        s.AddSingleton(new ClayDraftSettings{Enabled=drafts});
        s.AddScoped<ClayDraftService>();
        s.AddSingleton(new StoreQueryRule(801,StoreQueryPredicate.HasIban,_=>true));
        s.AddScoped<IClayThemePreferenceStore,Preferences>();
        s.AddScoped<IClayDensityPreferenceStore,Preferences>();
        s.AddScoped<ClayThemeState>();
        s.AddScoped<ClayDensityState>();
        s.AddAuthorization();
        s.AddCascadingAuthenticationState();
        s.AddRazorComponents().AddInteractiveServerComponents();
        s.AddMudServices();
        s.AddMudExtensions(cfg=>cfg.WithDefaultDialogOptions(options=>
        {
            options.DragMode=MudDialogDragMode.Simple;
            options.Animations=[];
            options.AnimateClose=false;
        }));
        await using var app=builder.Build();
        if(prefix.Length!=0)app.UsePathBase(prefix);
        app.UseClayStaticFiles();
        var cut=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if(drafts) app.Use(async (http,next)=>
        {
            // Отсоединяется только помеченный тестовый WebSocket, один раз.
            if(http.Request.Path=="/_blazor" && http.Request.Cookies["test-cut"]=="A" &&
                http.Request.Headers.Upgrade.ToString().Equals("websocket",StringComparison.OrdinalIgnoreCase) && !cut.Task.IsCompleted)
            {
                var socket=next();
                if(await Task.WhenAny(socket,cut.Task)==cut.Task && !socket.IsCompleted)
                {
                    _events.Enqueue(new{kind="test-disconnect"});
                    http.Abort();
                }
                await socket;
            }
            else await next();
        });
        if(drafts) app.MapPost("/__cut",()=>{cut.TrySetResult();return Results.Ok();});
        app.Use(async (http,next)=>{
            http.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name,http.Request.Cookies["test-actor"]=="87"?"fixture87":"fixture54")],"Test"));
            await next();
        });
        app.UseAntiforgery();
        app.MapGet("/__events",()=>Results.Json(_events.ToArray()));
        app.MapPost("/__release",()=>{_release.TrySetResult();return Results.Ok();});
        app.MapGet("/__party",()=>Results.Text("Приёмник карточки лица"));
        app.MapGet("/__report",()=>Results.Text("Приёмник параметров отчёта"));
        app.MapPost("/__callback",async (HttpContext http)=>
        {
            var form=await http.Request.ReadFormAsync();
            _events.Enqueue(new{kind="callback",escaped=form["escaped"].ToString(),multi=form["multiReturn"].ToString(),
                control=form["control"].ToString(),value=form["value"].ToString()});
            return Results.Text("Возврат принят");
        });
        app.MapGet("/__menu",()=>new RazorComponentResult<MenuDocument>());
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        await app.StartAsync();
        await File.WriteAllTextAsync(Path.Combine(root,"url"),url);
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(75));
        while(!File.Exists(Path.Combine(root,"stop"))) await Task.Delay(300,limit.Token);
        await app.StopAsync();
    }
}
