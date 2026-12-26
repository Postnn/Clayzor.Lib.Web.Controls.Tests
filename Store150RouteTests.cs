using System.Data.Common;
using System.Security.Claims;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Xunit.Abstractions;
using Search = Kesco.App.Web.Stores.Components.Pages.Search;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Переходы Router без ручного рендера страницы и без обращения к рабочим данным.</summary>
public sealed partial class Store150RouteTests(ITestOutputHelper trace)
{
    private sealed class Identity : AuthenticationStateProvider
    {
        internal string? Name="alpha";
        internal bool Authenticated=true;
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var identity=new ClaimsIdentity(Authenticated?"test":null);
            if(Name!=null) identity.AddClaim(new Claim(ClaimTypes.Name,Name));
            return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(identity)));
        }
    }

    private sealed class Circuit : BunitContext
    {
        internal readonly Identity Auth=new();
        internal readonly NavigationManager Nav;
        internal readonly StoreUserContext Session;
        internal readonly ScriptedConnection Persons;
        internal readonly List<string> Reads=[], Writes=[];
        internal int Actor=54, Checks;
        internal readonly TaskCompletionSource Block=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool DelaySecond, DelayRead, DelayFailure;
        internal string? FailOnce;
        internal int Events;
        internal ClayErrorService Errors { get; } = new();
        internal readonly IRenderedComponent<Router> Host;
        internal readonly Search Original;
        private const string InputSelector=".clay-grid-search input";
        private const string Form=".store-grid-form";

        internal Circuit(string address="clid=11",bool delaySecond=false,string? failOnce=null,bool wait=true)
        {
            DelaySecond=delaySecond;
            FailOnce=failOnce;
            DapperColumnMapper.Initialize();
            JSInterop.Mode=JSRuntimeMode.Loose;
            Services.AddMudServices();
            Services.AddMudExtensions();
            var errors=Errors;
            Services.AddSingleton(errors);
            Services.AddSingleton<ISqlErrorHandler>(errors);
            Services.AddSingleton(new ClayAppSettings());
            Services.AddSingleton<AuthenticationStateProvider>(Auth);
            Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            Persons=new(new(),false){ Respond=Read };
            var users=new ScriptedConnection(new(),false){ Respond=Profile };
            Services.AddSingleton(new DbManager("Server=synthetic",errors,()=>Persons));
            Services.AddKeyedSingleton("DS_user",new DbManager("Server=synthetic-user",errors,()=>users));
            Services.AddScoped<StoreUserContext>();
            Services.AddSingleton(new ClayFormWindowService(JSInterop.JSRuntime));
            Services.AddScoped<ClaySelectAdvancedSearchService>();
            Nav=Services.GetRequiredService<NavigationManager>();
            Session=Services.GetRequiredService<StoreUserContext>();
            Renderer.SetRendererInfo(new RendererInfo("Server",true));
            Nav.NavigateTo("/Search?"+address);
            Nav.LocationChanged+=(_,_)=>Events++;
            Host=Render<Router>(p=>p.Add(x=>x.AppAssembly,typeof(Search).Assembly)
                .Add(x=>x.Found,(RouteData route)=>builder=>
                {
                    builder.OpenComponent<RouteView>(0);
                    builder.AddAttribute(1,"RouteData",route);
                    builder.CloseComponent();
                }));
            Original=Host.FindComponent<Search>().Instance;
            if(wait) Host.WaitForElement(InputSelector);
        }

        private ScriptEntry Profile(DbCommand command)
        {
            var p=command.Parameters;
            if(p.Contains("WindowsPrincipal"))
            {
                Checks++;
                if(FailOnce=="employee")
                {
                    FailOnce=null;
                    return Script.Error(SqlExceptionFactory.Create(547,"employee"));
                }
                if(DelaySecond && Checks==3)
                    return new ScriptEntry{Started=Block,Release=Release,ReaderFactory=()=>
                        new ScriptedDataReader(Actor==0?[]:[Script.Row(("КодСотрудника",Actor))])};
                return Actor==0?Script.Rows():Store146Screen.Employee(Actor);
            }
            if(!p.Contains("Clid")) return Script.Rows();
            int clid=(int)p["Clid"].Value!;
            if(p.Contains("Name"))
            {
                Writes.Add($"{Actor}/{clid}/{p["Name"].Value}={p["Value"].Value}");
                return Script.NonQuery();
            }
            Reads.Add($"{Actor}/{clid}");
            if(FailOnce=="settings")
            {
                FailOnce=null;
                return Script.Error(SqlExceptionFactory.Create(547,"settings"));
            }
            if(DelayFailure && clid==11)
                return new ScriptEntry{Started=Block,Release=Release,Exception=SqlExceptionFactory.Create(547,"late")};
            var initial=DelaySecond && clid==11;
            return Script.Rows(Script.Row(("Name","StoreSrchText"),("Value",Actor==87?"FOREIGN":clid==11?"ELEVEN":"TWELVE")),
                Script.Row(("Name","StoreSrchChecked"),("Value",initial?"Manager":"Text")),
                Script.Row(("Name","StoreSrchManager"),("Value","321")),
                Script.Row(("Name","StoreSrchResults"),("Value",clid==11?"5":"9")));
        }

        private ScriptEntry Read(DbCommand command)
        {
            var text=command.Parameters.Contains("Pattern")?command.Parameters["Pattern"].Value?.ToString():"none";
            var row=Script.Row(("Id",71),("Name","result-"+text),("Total",1));
            if(!DelayRead) return Script.Rows(row);
            DelayRead=false;
            return new ScriptEntry{Started=Block,Release=Release,IgnoreCancellation=true,Rows=[row]};
        }

        internal async Task Go(string query)
        {
            await Host.InvokeAsync(()=>Nav.NavigateTo("/Search?"+query));
            Assert.Same(Original,Host.FindComponent<Search>().Instance);
            Assert.EndsWith("?"+query,Nav.Uri);
        }
        internal string? Text=>Host.WaitForElement(InputSelector).GetAttribute("value");
        private string? _typing;
        internal void Input(string value) { _typing=value; Host.WaitForElement(InputSelector).Input(value); }
        internal Task Find()
        {
            if (_typing is not {} text) return Host.WaitForElement(Form).SubmitAsync();
            _typing=null;
            return Store146Screen.AwaitSearch(Host,text);
        }
        internal EventCallback SavedClick=>Store146Screen.SavedQuery(Host);
        internal void Stopped()
        {
            Assert.Empty(Host.FindAll(Form));
            Assert.Empty(Host.FindAll("#stores-search [data-store-id]"));
            Assert.DoesNotContain("FOREIGN",Host.Markup);
        }
    }

    /// <summary>CLID, размер и получатель меняются при сохранении экземпляра.</summary>
    [Fact]
    public async Task RoundTrip()
    {
        await using var c=new Circuit();
        Assert.Equal("ELEVEN",c.Text);
        await c.Find();
        Assert.Equal(5L,c.Persons.ParameterLog.Last()["Finish"]);
        await c.Go("clid=12");
        Assert.Equal("TWELVE",c.Text);
        Assert.Empty(c.Host.FindAll("#stores-search [data-store-id]"));
        await c.Find();
        Assert.Equal("%TWELVE%",c.Persons.ParameterLog.Last()["Pattern"]);
        Assert.Equal(9L,c.Persons.ParameterLog.Last()["Finish"]);
        c.Input("updated");
        await c.Find();
        Assert.Equal(["54/12/StoreSrchText=updated"],c.Writes);
        await c.Go("clid=11");
        Assert.Equal("ELEVEN",c.Text);
        await c.Find();
        Assert.Equal(5L,c.Persons.ParameterLog.Last()["Finish"]);
        Assert.Equal(["54/11","54/12","54/11"],c.Reads);
    }

    /// <summary>Изменение только исключений обновляет команду. Выбор обрывает доступ до загрузки профиля.</summary>
    [Fact]
    public async Task ScopeAndReturn()
    {
        await using var c=new Circuit("clid=11&StoreExcept=41");
        await c.Find();
        await c.Go("clid=11&StoreExcept=42");
        await c.Find();
        Assert.Equal(42,c.Persons.ParameterLog.Last()["Excluded1"]);
        Assert.DoesNotContain(41,c.Persons.ParameterLog.Last().Values);
        var stale=c.SavedClick;
        await c.Go("clid=11&StoreExcept=42&return=1");
        c.Stopped();
        Assert.Contains("Режим выбора",c.Host.Markup);
        await c.Host.InvokeAsync(()=>stale.InvokeAsync());
        Assert.Empty(c.Reads);
        Assert.Equal(2,c.Persons.CommandLog.Count);
    }

    /// <summary>Опоздавшая выдача 11 не меняет повторно открытую 11.</summary>
    [Fact]
    public async Task Reading()
    {
        await using var c=new Circuit{DelayRead=true};
        var a=c.Find();
        try
        {
            await c.Block.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await c.Go("clid=12");
            Assert.Equal("TWELVE",c.Text);
            await c.Go("clid=11");
            Assert.Equal("ELEVEN",c.Text);
        }
        finally {c.Release.TrySetResult();await a;}
        Assert.Empty(c.Host.FindAll("#stores-search [data-store-id]"));
        await c.Find();
        Assert.Equal(2,c.Persons.CommandLog.Count);
        Assert.Contains("result-%ELEVEN%",c.Host.Markup);
    }

    /// <summary>Проверка второго ключа в той же форме. Доверие восстанавливается только для исходного ID.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task IdentityLoss(bool empty)
    {
        await using var c=new Circuit(delaySecond:true);
        c.Input("FIRST");
        var first=c.Find();
        try
        {
            await c.Block.Task.WaitAsync(TimeSpan.FromSeconds(5));
            c.Actor=0;
            c.Auth.Authenticated=false;
            if(empty)c.Auth.Name=null;
        }
        finally {c.Release.TrySetResult();await first;}
        c.Stopped();
        var checks=c.Checks;
        c.Actor=54;
        await c.Go("clid=12");
        c.Stopped();
        Assert.Equal(checks,c.Checks);
        c.Auth.Name="beta";
        c.Auth.Authenticated=true;
        c.Actor=87;
        await c.Go("clid=13");
        c.Stopped();
        Assert.Null(c.Session.CurrentUser);
        c.Actor=54;
        c.Auth.Name="alpha";
        await c.Go("clid=12");
        Assert.Equal("TWELVE",c.Text);
        Assert.Equal(54,c.Session.CurrentUser!.Id);
        Assert.Single(c.Writes);
        c.Input("NEW");
        await c.Find();
        Assert.Equal("54/12/StoreSrchText=NEW",c.Writes.Last());
        Assert.Equal(2,c.Persons.CommandLog.Count);
    }

    /// <summary>Переход во время проверки записи не открывает другой профиль до ответа.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task NavigatingWrite(bool rejected)
    {
        await using var c=new Circuit(delaySecond:true);
        c.Input("FIRST");
        var first=c.Find();
        try
        {
            await c.Block.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if(rejected)c.Actor=87;
            await c.Go("clid=12");
            c.Stopped();
            Assert.DoesNotContain("54/12",c.Reads);
        }
        finally {c.Release.TrySetResult();await first;}
        if(rejected)
        {
            c.Stopped();
            Assert.Single(c.Writes);
            Assert.DoesNotContain("87/12",c.Reads);
        }
        else
        {
            Assert.Equal("TWELVE",c.Text);
            await c.Find();
            Assert.Equal(2,c.Writes.Count);
            Assert.All(c.Writes,x=>Assert.StartsWith("54/11/",x));
        }
    }

    /// <summary>Ввод B принят, но его результат нельзя показывать до подтверждения первого владельца.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task PendingSubmit(bool rejected)
    {
        await using var c=new Circuit(delaySecond:true);
        c.Input("FIRST");
        var first=c.Find();
        Task next=Task.CompletedTask;
        try
        {
            await c.Block.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if(rejected)c.Actor=87;
            c.Input("B");
            next=c.Find();
            await c.Host.InvokeAsync(()=>{});
            trace.WriteLine($"pending commands={c.Persons.CommandLog.Count}, rows={c.Host.FindAll("#stores-search [data-store-id]").Count}");
            Assert.Equal("B",c.Text);
            Assert.Empty(c.Host.FindAll("#stores-search [data-store-id]"));
            Assert.Single(c.Persons.CommandLog);
        }
        finally {c.Release.TrySetResult();await Task.WhenAll(first,next);}
        if(rejected)
        {
            c.Stopped();
            Assert.Single(c.Writes);
            Assert.Single(c.Persons.CommandLog);
        }
        else
        {
            Assert.Equal("B",c.Text);
            Assert.Contains("result-%B%",c.Host.Markup);
            Assert.Equal(2,c.Persons.CommandLog.Count);
            Assert.Equal("54/11/StoreSrchText=B",c.Writes.Last());
            c.Input("C");
            await c.Find();
            Assert.Contains("result-%C%",c.Host.Markup);
        }
    }
}
