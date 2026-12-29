using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Web.DBSelect.Employees;
using Clayzor.Lib.Web.DBSelect.Documents;
using Clayzor.Lib.Web.DBSelect.Persons;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Themes;
using Clayzor.Lib.Web.Controls.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Изолированное окружение браузерных испытаний. Используется только отдельной тестовой сборкой.</summary>
public static class VacationWebStand
{
    private sealed class TestIdentity(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory log,UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options,log,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Context.Connection.RemoteIpAddress is not {} address || !IPAddress.IsLoopback(address))
                return Task.FromResult(AuthenticateResult.Fail("Только локальная проверка."));
            var user=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name,"fixture")],Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user,Scheme.Name)));
        }
    }

    private sealed class Messages : IDocumentMessages
    {
        internal int Calls;
        internal bool Summer;
        public Task<IReadOnlyList<DocumentMessage>> ReadAsync(int id,CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult<IReadOnlyList<DocumentMessage>>(id==31 ?
                [new() { Отправитель="Автор",Получатели="Адресат",Сообщение="Рассмотрено <b>только текст</b>",
                    Отправлено=new(2027,Summer?7:1,1,22,30,7,DateTimeKind.Unspecified) }] : []);
        }
    }

    /// <summary>Не используются реальные подключения, Windows-вход, настройки и сведения сотрудников.</summary>
    public static void Register(WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsDevelopment()) throw new InvalidOperationException("Только разработка.");
        var services=builder.Services;
        var fake=new VacationFixture();
        services.AddAuthentication("Synthetic").AddScheme<AuthenticationSchemeOptions,TestIdentity>("Synthetic",_=>{});
        services.AddClayTree(builder.Configuration);
        services.AddScoped(sp=>new EmployeeSelectDataSource(sp.GetRequiredService<DbManager>()) { ActiveOnly=true });
        services.AddKeyedScoped<DbManager>("DS_doc",(sp,_)=>FixtureConnection(sp));
        services.AddTransient(sp=>new DocumentSelectDataSource(FixtureConnection(sp)));
        services.AddTransient(sp=>new PersonSelectDataSource(FixtureConnection(sp)));
        services.AddScoped<ClayThemeState>();
        services.AddScoped<ClayDensityState>();
        fake.Store.Seed(37,VacationFixture.Example,"Подтверждённое удаление на имитации",
            archive:ArchiveState.New with { Images=[7],VerifiedDeletionEffect="Останется карточка с одним изображением." });
        fake.Store.Seed(38,VacationFixture.Example);
        fake.Store.Mutate(38,x=>x with { Type=x.Type with { AutoDate=false } });
        foreach (var delta in new[]{-1,0,1})
        {
            var day=fake.Today.AddDays(delta);
            fake.Store.Seed(40+delta,VacationFixture.Example with { First=day,Last=day,Days=1 });
        }
        services.AddSingleton(fake);
        services.AddSingleton<TimeProvider>(fake);
        services.AddSingleton<IDocumentActor>(fake);
        services.AddSingleton<IDocumentStore<VacationBody>>(fake.Store);
        services.AddSingleton<IVacationCalendar>(fake);
        services.AddSingleton<IVacationDirectory>(fake);
        services.AddSingleton<IVacationReplacements>(fake);
        services.AddSingleton<IDocumentMessages>(new Messages());
        services.AddScoped(FixtureConnection);
        DbManager FixtureConnection(IServiceProvider sp) =>
            new("Server=127.0.0.1,1;Connect Timeout=1",sp.GetRequiredService<ClayErrorService>(),
                ()=>new ScriptedConnection([],false) { Respond=command=>Reply(command.CommandText,fake.Role) });
    }

    private static ScriptEntry Reply(string command,int actor)
    {
        if (command==SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
            return Script.Rows(Script.Row(("КодСотрудника",actor),("Сотрудник","Тестовый сотрудник")));
        if (command==SQLQueries.SELECT_EmployeeReplacement)
            return Script.Rows(Script.Row(("Id",0),("EmployeeId",42),("EmployeeName","Сотрудник 42"),
                ("PersonId",7),("Notes","")));
        if (command==SQLQueries.SELECT_ActiveDeputies || command==SQLQueries.SELECT_СотрудникПоИдентификатору)
            return Script.Rows(Script.Row(("КодСотрудника",201),("Сотрудник","Алексеева Ирина Юрьевна")));
        if (command==SQLQueries.SP_Лица_Поиск || command==SQLQueries.SELECT_ЛицоПоИдентификатору)
            return Script.Rows(Script.Row(("КодЛица",11),("Кличка","ООО «Север»")));
        if (command==SQLQueries.SP_Сотрудники_Поиск)
            return Script.Rows(Script.Row(("КодСотрудника",202),("Сотрудник","Соколов Павел Сергеевич")),
                Script.Row(("КодСотрудника",204),("Сотрудник","Кандидат без логина")),
                Script.Row(("КодСотрудника",201),("Сотрудник","Алексеева Ирина Юрьевна")));
        if (command.Contains("AS Colleague",StringComparison.Ordinal))
            return Script.Rows(Script.Row(("Id",201),("Colleague",false)),Script.Row(("Id",202),("Colleague",true)));
        if (command.Contains("INSERT ",StringComparison.OrdinalIgnoreCase) || command.Contains("DELETE ",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Запись в тестовом источнике недоступна.");
        return Script.Rows();
    }

    /// <summary>Наблюдение итогов и детерминированные отказы. Конечная точка существует только в тестовой копии.</summary>
    public static void Attach(WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Только разработка.");
        var fake=app.Services.GetRequiredService<VacationFixture>();
        var store=fake.Store;
        var messages=(Messages)app.Services.GetRequiredService<IDocumentMessages>();
        app.MapGet("/test/help/Vacation/Holiday.aspx",()=>Results.Text("Справка заявления"));
        app.MapGet("/test/users/user",(int id)=>Results.Text($"Сотрудник {id}"));
        app.MapGet("/test/persons/Dossier.aspx",(int? employeeid,int? id)=>Results.Text(
            employeeid.HasValue ? $"Досье сотрудника {employeeid}" : $"Досье лица {id}"));
        app.MapPost("/_fixture/signal",async (HttpContext context,Clayzor.Lib.Web.Controls.Components.Documents.DocumentChanges changes)=>
        {
            if (context.Request.Headers["X-Clay-Test"]!="vacation" || context.Connection.RemoteIpAddress is not {} remote ||
                !IPAddress.IsLoopback(remote)) return Results.Forbid();
            await changes.PublishAsync(2353,31,Guid.Empty);
            return Results.Json(new { notified=true });
        });
        TaskCompletionSource? pending=null;
        int verifying=0,waitingText=0;
        TaskCompletionSource<string?>? signature=null;
        app.MapPost("/_fixture/{action}",(HttpContext context,string action)=>
        {
            if (context.Request.Headers["X-Clay-Test"]!="vacation" || context.Connection.RemoteIpAddress is not {} remote ||
                !IPAddress.IsLoopback(remote)) return Results.Forbid();
            switch (action)
            {
                case "state": break;
                case "holdText":
                    signature=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    store.SignatureDelay=async ()=>
                    {
                        Interlocked.Increment(ref waitingText);
                        try { return await signature.Task; }
                        finally { Interlocked.Decrement(ref waitingText); }
                    };
                    break;
                case "releaseText": signature?.TrySetResult(null); break;
                case "start":
                    store.Seed(31,VacationFixture.Example,"Заявление «Север» & <проверка>");
                    store.Seed(32);
                    store.Seed(37,VacationFixture.Example,"Удаление на имитации",
                        archive:ArchiveState.New with { Images=[7],VerifiedDeletionEffect="Останется карточка с одним изображением." });
                    break;
                case "failB": fake.Reject=fake.Attempts+2; break;
                case "unknownUpdate": fake.LostBeforeApply=fake.Attempts+1; break;
                case "unknownB": fake.Lose=fake.Attempts+2; break;
                case "unknown": store.Uncertain=true; break;
                case "hide": store.HiddenId=31; break;
                case "temporary": store.FailAccessProbe=true; break;
                case "summer": messages.Summer=true; break;
                case "archive":
                    store.Seed(32,description:"Описание архива");
                    store.DuplicateTarget=32;
                    break;
                case "longHistory":
                case "foreign":
                    var one=new DocumentSignature(new(17,31,null,202,222,new DateTime(2027,1,1,22,30,7),
                        SignatureKind.Ordinary),"Подписал","Однофамилец","Однофамилец",true);
                    var two=one with {Fact=one.Fact with {Id=18,Actor=223,EmployeeFor=224,AtUtc=new DateTime(2027,7,1,22,30,7)},
                        ActorName="",ForName=""};
                    DocumentSignature[] history=action=="longHistory" ? Enumerable.Range(0,20)
                        .Select(i=>one with { Fact=one.Fact with { Id=17+i,AtUtc=one.Fact.AtUtc.AddDays(i) } }).ToArray() : [one,two];
                    store.Mutate(31,s=>s with {Signs=new(31,1,new Dictionary<short,SignAccess>(),[..history],
                        [..history.Select(x=>x.Fact)],[],false,true)});
                    break;
                case "conflictSign":
                    store.Mutate(31,s=>s with {Audit=s.Audit with {HeaderUtc=s.Audit.HeaderUtc?.AddHours(1)}});
                    break;
                case "noDelete": store.ForbidDelete=true; break;
                case "deny": store.Permit=false; break;
                case "noSigns": store.Grant=-1; break;
                case "noChoices": store.Signers=[]; break;
                case "alone": store.Signers=[new(101,"Иванова А. В.")]; break;
                case "delegated": store.Signers=[new(202,"Соколов П. С.")]; break;
                case "noRows": fake.CanReplace=false; break;
                case "similar": store.DuplicateTarget=32; break;
                case "denyRead": store.FailNextRead=true; break;
                case "denyAfterWrite": store.FailReadAfterWrite=true; break;
                case "denyWrite": store.RejectNext=true; break;
                case "delay": store.BeforeWrite=()=>Task.Delay(900); break;
                case "delayRead": store.BeforeRead=()=>Task.Delay(700); break;
                case "holidayFailure": fake.HolidayFailure=true; break;
                case "group": store.Actor=fake.Role=103; break;
                case "noEmployer": store.Actor=fake.Role=104; break;
                case "twoEmployers": store.Actor=fake.Role=105; break;
                case "delayCalendar": fake.BeforeCalendar=()=>Task.Delay(900); break;
                case "delayWorker": fake.BeforeFind=id=>id==102?Task.Delay(850):Task.CompletedTask; break;
                case "differentUser": store.Actor=fake.Role=102; break;
                case "hideRows": fake.ReadReplacements=false; break;
                case "holdVerify":
                    var gate=pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    fake.BeforeVerify=async ()=>
                    {
                        fake.BeforeVerify=null;
                        Interlocked.Increment(ref verifying);
                        await gate.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    };
                    break;
                case "resumeVerify": pending?.TrySetResult(); break;
                case "temporaryVerify":
                    fake.BeforeVerify=()=>{fake.BeforeVerify=null;throw new TimeoutException();};
                    break;
                case "directoryUnavailable":
                    fake.BeforeFind=id=>id==1 ? throw new IOException("Справочник видов отпуска недоступен.") : Task.CompletedTask;
                    break;
                case "reset":
                    pending?.TrySetResult();
                    messages.Summer=false;
                    store.Actor=fake.Role=101;
                    signature?.TrySetResult(null);
                    store.SignatureDelay=null;
                    store.BeforeRead=store.BeforeWrite=null;
                    fake.BeforeFind=null; fake.BeforeCalendar=null;
                    fake.BeforeVerify=null; fake.ReadReplacements=true;
                    store.Grant=1;
                    store.Signers=[new(101,"Иванова А. В."),new(202,"Соколов П. С.")];
                    store.HiddenId=store.DuplicateTarget=null; store.ForbidDelete=false;
                    store.Permit=fake.CanReplace=true;
                    store.Uncertain=store.FailReadAfterWrite=store.FailNextRead=store.RejectNext=fake.HolidayFailure=false;
                    fake.Reject=fake.Lose=fake.LostBeforeApply=null;
                    break;
                default: return Results.BadRequest();
            }
            return Results.Json(new { store.DocumentRequests,store.SignatureRequests,waitingText,verifying,store.CoreWrites,store.SignWrites,store.Deletes,store.DescriptionWrites,store.Reads,
                store.NumberCalls,fake.ReplacementWrites,fake.Attempts,MessageReads=messages.Calls });
        });
    }
}
