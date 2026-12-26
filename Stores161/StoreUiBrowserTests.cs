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
using Kesco.App.Web.Stores.Components;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Только loopback, реальные Razor и локальная статика Stores, вместо подключений ScriptedConnection.</summary>
public sealed class StoreUiBrowserTests
{
    private sealed class LocalFactAttribute : FactAttribute
    {
        public LocalFactAttribute()
        {
            if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STORES_UI_FIXTURE"))) Skip="Ручная проверка геометрии Stores";
        }
    }

    private sealed class Preferences(IHttpContextAccessor http) : IClayThemePreferenceStore,IClayDensityPreferenceStore
    {
        Task<string?> IClayThemePreferenceStore.LoadAsync(CancellationToken token)=>Task.FromResult(http.HttpContext?.Request.Cookies["test-theme"]);
        Task<string?> IClayDensityPreferenceStore.LoadAsync(CancellationToken token)=>Task.FromResult(http.HttpContext?.Request.Cookies["test-density"]);
        public Task SaveAsync(string value,CancellationToken token)=>Task.CompletedTask;
    }

    internal static ScriptEntry Reply(DbCommand cmd)
    {
        var p=cmd.Parameters;
        var sql=cmd.CommandText;
        int Id(string name)=>p.Contains(name) && p[name].Value is int id?id:0;
        if(p.Contains("WindowsPrincipal"))return Store146Screen.Employee(54);
        if(p.Contains("Clid"))return Script.Rows();
        if(p.Contains("Kind") && !p.Contains("Start"))return Script.Rows(Script.Row(("Id",801),("Kind","Склады"),("Caption","Указан IBAN")));
        if(p.Contains("Start"))
        {
            if(p.Contains("Pattern") && p["Pattern"].Value?.ToString()=="%нет%")return Script.Rows();
            return Script.Rows(Enumerable.Range(1,36).Select(i=>Script.Row(("Id",i),("Name",$"Склад № {i:00}"),
                ("Iban",""),("Total",36),("Storage","Терминал № 2"),("TypeName","Склад"),("Resource","Товары"),
                ("Keeper","Север"),("KeeperId",8),("Manager","Вектор"),("ManagerId",7),("ManagerDepartment","Логистика"),
                ("Branch",""),("Note","Основной"),("ValidFrom",new DateTime(2025,1,1)))).ToArray());
        }
        if(p.Contains("Person"))
        {
            if(sql.Contains("SELECT * FROM visible"))return Script.Rows(Script.Row(("Id",Id("Person")),("Ru","ООО «Северный вектор»"),
                ("En","Northern Vector LLC"),("Addr","123456, г. Москва, ул. Примерная, д. 25, корпус 3, офис 402"),
                ("AddrEn","Office 402, 25 Example Street, Moscow"),("Inn","0000000000"),("Kpp","000000000"),("Ogrn","0000000000000")));
            if(sql.Contains("КодЛицаПотомка"))return Script.Rows(Script.Row(("Id",37),("Name","Иванов И. И."),("Post","Генеральный директор")));
            if(Id("Person")==99)return Script.Rows();
            return Script.Rows(new[]{1,8,2}.Select(i=>Script.Row(("Id",i),("Kind",i),("Manager",7),("Bank",8),
                ("Currency",i==2?90:183),("CurrencyName",i==2?"Евро":"Рубль"),("Name","4070281000000000000"+i),
                ("Ru","Банк «Север»"),("En","North Bank"),("Addr","г. Москва, ул. Примерная, д. 5"),("AddrEn","5 Example Road, Moscow"),
                ("Bic","000000000"),("Corr","30101810000000000000"),("Swift","DEMOXXXX"))).ToArray());
        }
        if(p.Contains("Report"))return Script.Rows(Enumerable.Range(1,36).Select(i=>Script.Row(("Id",i),("Position",i),("Name",$"Склад № {i:00}"),
            ("Keeper","Север"),("KeeperId",8),("Manager","Вектор"),("ManagerId",7),("Kind","Склад"),("Resource","Товары"),
            ("Start",new DateTime(2025,1,1)))).ToArray());
        if(sql.Contains("ТипыОтчётовПоСкладам") && Id("Id")==43)return Script.Rows();
        if(sql.Contains("ТипыОтчётовПоСкладам") && Id("Id")==3)
            return Script.Rows(Script.Row(("Id",1),("Name","Выписка по счетам"),("Included",true)));
        if(sql.Contains("ТипыОтчётовПоСкладам"))return Script.Rows(Script.Row(("Id",1),("Name","Остатки на складах"),("Included",true)),
            Script.Row(("Id",2),("Name","Движение товаров"),("Included",false)));
        if(sql.Contains("DATEADD") && p.Contains("Id"))
        {
            var id=Id("Id");
            if(id==99)return Script.Rows();
            var bank=id<10;
            return Script.Rows(Script.Row(("Id",id),("Name",bank?"40702810000000000001":"Склад готовой продукции"),
                ("Type",bank?id:21),("Iban",id==2?"DE00000000000000000001":""),("Keeper",8),("Manager",7),("Resource",id==3?90:4),
                ("Storage",3),("Department",5),("Branch","Центральное отделение"),("Note","Основной склад. Приёмка по рабочим дням."),
                ("Start",new DateTime(2025,1,1)),("End",new DateTime(2030,12,31))));
        }
        if(sql.Contains("КорневойРесурс"))
            return Script.Rows(new[]{1,2,3,8,21}.Where(i=>Id("Id")==0 || Id("Id")==i).Select(i=>Script.Row(("Id",i),("Root",4),
                ("Name",i switch{1=>"Расчётный счёт",2=>"Валютный счёт",3=>"Валютный транзитный счёт",8=>"Специальный счёт",_=>"Склад"}))).ToArray());
        if(sql.Contains("КодЛица") && !sql.Contains("ПодразделенияЛиц") && !sql.Contains("Документы"))
        {
            var i=p.Cast<DbParameter>().Any(x=>x.Value is 7)?7:8;
            return Script.Rows(Script.Row(("КодЛица",i),("Кличка",i==7?"Вектор":"Север")));
        }
        if(sql.Contains("r.РесурсРус") && Id("Id")==0)
            return Script.Rows(Script.Row(("Id",4),("Name","Товары")));
        if(p.Contains("Id"))return Script.Rows(Script.Row(("Id",Id("Id")),("Name",Id("Id") switch{3=>"Терминал № 2",4=>"Товары",90=>"Доллар США",5=>"Логистика",_=>"Договор поставки"})));
        return Script.Rows();
    }

    /// <summary>Запускается вручную только на время пары снимков.</summary>
    [LocalFact]
    public async Task RenderLocal()
    {
        var root=Environment.GetEnvironmentVariable("STORES_UI_FIXTURE")!;
        DapperColumnMapper.Initialize();
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(App).Assembly.GetName().Name,
            EnvironmentName="Development",ContentRootPath=root});
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Configuration["URI_person_form"]="/Dossier";
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole().SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseStaticWebAssets().ConfigureKestrel(k=>k.Listen(IPAddress.Loopback,0));
        var s=builder.Services;
        s.AddDataProtection().UseEphemeralDataProtectionProvider();
        s.AddHttpContextAccessor();
        s.AddSingleton(new ClayAppSettings());
        s.AddScoped<ClayErrorService>();
        s.AddScoped<ISqlErrorHandler>(sp=>sp.GetRequiredService<ClayErrorService>());
        DbManager Db(IServiceProvider sp)=>new("Server=synthetic",sp.GetRequiredService<ClayErrorService>(),()=>new ScriptedConnection(new(),false){Respond=Reply});
        s.AddScoped(Db);
        foreach(var key in new[]{"DS_user","DS_person","DS_doc"})s.AddKeyedScoped(key,(sp,_)=>Db(sp));
        s.AddScoped<StoreUserContext>();
        s.AddClayEntityPresence();
        s.AddScoped<ClayDbReconnectService>();
        s.AddScoped<ClayFormWindowService>();
        s.AddTransient<StoreDelivery>();
        s.AddScoped<ClaySelectAdvancedSearchService>();
        s.AddSingleton<ClayDialogRegistry>();
        s.AddSingleton(new ClayDraftSettings{Enabled=false});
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
        s.AddMudExtensions();
        await using var app=builder.Build();
        app.UseClayStaticFiles();
        app.Use(async (http,next)=>{
            http.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name,"fixture")],"Test"));
            await next();
        });
        app.UseAntiforgery();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        await app.StartAsync();
        await File.WriteAllTextAsync(Path.Combine(root,"url"),app.Urls.Single());
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(40));
        while(!File.Exists(Path.Combine(root,"stop"))) await Task.Delay(300,limit.Token);
        await app.StopAsync();
    }
}
