using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Подключается только в изолированной сборке. Все операции остаются в памяти.</summary>
public static class WebStand
{
    /// <summary>Использует проверенный локальный транспорт идентичности и присутствия.</summary>
    public static void Register(WebApplicationBuilder builder)
    {
        Vacation.VacationWebStand.Register(builder);
        var services=builder.Services;
        services.AddSingleton<ISzDirectory,Directory>();
        void Add<T>(DocumentDefinition<T> definition,T value) where T:Memo
        {
            var store=SzTests.Store(definition);
            var body=value with { Payer=11,Recipient=12,Account=value is Correspondent?14:value is CurrencyTransfer?16:13,Purpose="Проверка",Due=new(2026,1,2),Currency=183,Amount=120 };
            DocumentSection<Allocation> Rows(string key)=>SzRules.Section(key,31,[new(Guid.NewGuid(),31,key,7,10,new(1,120,key=="vat"?20:null))]);
            store.Seed(31,body,initial:new([..definition.Sections.Select(Rows)]));
            store.Seed(32);
            store.Seed(35,body);
            var events=Enumerable.Range(1,20).Select(i=>new DocumentSignature(
                new(i,35,null,202,222,new DateTime(2026,1,i),i==20?SignatureKind.Final:SignatureKind.Ordinary),
                "Согласовано","Подписант","Представляемый",false)).ToArray();
            store.Mutate(35,x=>x with { Signs=new(35,1,new Dictionary<short,SignAccess>(),events,
                events.Select(y=>y.Fact),[],false,false) });
            if(body is Contributions fund)
                store.Seed(36,(T)(Memo)(fund with { Period="МС.01.2017" }));
            store.HiddenId=33;
            store.Seed(34,body,code:999);
            services.AddSingleton<IDocumentStore<T>>(store);
        }
        Add(SzDefinitions.DomesticForm(),new Domestic { Vat=1 });
        Add(SzDefinitions.CorrespondentForm(),new Correspondent { CorrespondentAccount=15,Vat=1 });
        Add(SzDefinitions.CurrencyTransferForm(),new CurrencyTransfer { PaymentCurrency=184 });
        Add(SzDefinitions.TaxPaymentForm(),new TaxPayment { TaxKind=1,Kbk="001",Status=1,Oktmo="00123456" });
        Add(SzDefinitions.ContributionsForm(),new Contributions { Period="МС.01.2010",Status=1,Oktmo="00123456",Sum1=120,Reg1="001" });
    }

    /// <summary>Локальные счётчики попыток, точек ожидания и подтверждённых эффектов.</summary>
    public static void Attach(WebApplication app)
    {
        if(!app.Environment.IsDevelopment())throw new InvalidOperationException();
        var store=(MemoryDocuments<Domestic>)app.Services.GetRequiredService<IDocumentStore<Domestic>>();
        TaskCompletionSource<string?>? notification=null;
        int waiting=0;
        IResult Counters<T>() where T:Memo
        {
            var active=(MemoryDocuments<T>)app.Services.GetRequiredService<IDocumentStore<T>>();
            return Results.Json(new {active.DocumentRequests,active.SignatureRequests,active.CoreWrites,active.SignWrites,
                active.NumberCalls,active.Reads,active.SectionWrites,waiting});
        }
        app.MapGet("/receiver",(HttpContext context)=>Results.Json(context.Request.Query.ToDictionary(k=>k.Key,v=>v.Value.ToString())));
        app.MapPost("/_sz/{action}",(HttpContext context,string action)=>
        {
            if(context.Request.Headers["X-SZ"]!="fixture" || context.Connection.RemoteIpAddress is not {} ip ||
                !System.Net.IPAddress.IsLoopback(ip)) return Results.Forbid();
            switch(action)
            {
                case "start":
                    store.Signers=[new(101,"Автор")];
                    store.Uncertain=store.FailNextRead=false;
                    store.SignatureDelay=null;
                    DocumentSection<Allocation> Rows(string key)=>SzRules.Section(key,31,[new(Guid.NewGuid(),31,key,7,10,new(1,120,key=="vat"?20:null))]);
                    store.Seed(31,AccessTests.Body with {Vat=1},initial:new(Rows("vat"),Rows("budget")));
                    break;
                case "hold":
                    notification=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    store.SignatureDelay=async ()=>
                    {
                        Interlocked.Increment(ref waiting);
                        try { return await notification.Task; }
                        finally { Interlocked.Decrement(ref waiting); }
                    };
                    break;
                case "release": notification?.TrySetResult(null);break;
                case "unknown":store.Uncertain=true;break;
                case "read":store.FailNextRead=true;break;
                case "state":break;
                default:return Results.NotFound();
            }
            return context.Request.Query["form"].ToString() switch
            {
                "" or "1"=>Counters<Domestic>(), "2"=>Counters<Correspondent>(), "3"=>Counters<CurrencyTransfer>(),
                "4"=>Counters<TaxPayment>(), "5"=>Counters<Contributions>(),_=>Results.BadRequest()
            };
        });
    }

    private sealed class Directory:ISzDirectory
    {
        public Task<bool> MayCreate(int recipient,CancellationToken ct)=>Task.FromResult(recipient==12);
        public Task<int?> Previous(int payer,int id,DateOnly day,CancellationToken ct)=>Task.FromResult<int?>(id==31?null:31);
        public Task<Choice[]> Find(SzFilter f,string search,int? id,CancellationToken ct)
        {
            Choice[] rows=f.Source switch
            {
                "person"=>[new(){Id=11,Verified=true,Title="Альфа",Name="Альфа",Country=188,Inn="111",Kpp="01"},new(){Id=12,Verified=true,Title="Бета",Name="Бета",Country=185,Inn="222",Kpp="02",LocalAddress="Тестовый адрес"}],
                "bank"=>[new(){Id=20,Country=188,Title="Банк",Name="Банк",Bic="001",Clearing="002",Swift="TESTONE",Inn="333"},new(){Id=21,Country=185,Title="Иностранный банк",Name="Иностранный банк",Bic="003",Swift="TESTTWO",Inn="444"}],
                "account"=>[new(){Id=13,Bank=20,Country=188,Manager=12,Currency=183,Title="Банк · основной",Number="0001"},
                    new(){Id=14,Bank=21,Country=185,Manager=12,Currency=183,Title="Банк · зарубежный",Number="0002"},
                    new(){Id=15,Bank=20,Country=188,Manager=21,Currency=183,Title="Банк · корреспондент",Number="0003"},
                    new(){Id=16,Bank=21,Country=185,Manager=12,Currency=184,Title="Банк · USD",Number="0004"},
                    new(){Id=17,Bank=20,Country=188,Manager=12,Currency=185,Title="Банк · EUR",Number="0005"}],
                "currency"=>[new(){Id=183,Title="RUB"},new(){Id=184,Title="USD"},new(){Id=185,Title="EUR"}],
                "rate"=>[new(){Id=184,Fraction=90}],
                "route"=>[new(){Id=50,Kind=f.Kind??2066,Manager=22,Title="http://localhost:15573/receiver"}],
                "linked" or "materials" or "candidates"=>[],
                "prior"=>[],
                "basis" when f.Manager is 63 or 175 or 549=>[new(){Id=44,SpecialBudget=1,Kind=2304,Title="Договор 44",Country=188,Other=11,Manager=12,Currency=183}],
                "basis" when f.Manager is 74 or 550 or 176=>[new(){Id=45,Kind=2283,Title="Счёт 45",Country=188,Other=11,Manager=12,Currency=183,Amount=120}],
                "vat"=>[new(){Id=1,Title="20 %",Fraction=.2m},new(){Id=2,Title="0 %",Fraction=0}],
                "budget"=>[new(){Id=1,Title="Поставка"}],
                _=>[]
            };
            return Task.FromResult(rows.Where(x=>(id==null || x.Id==id)
                && (f.Source!="account" || ((f.Other==null || f.Other==x.Bank) && (f.Manager==null || f.Manager==x.Manager)
                    && f.Currency==x.Currency && (!f.Intermediary || x.Manager==21)))
                && (f.Source is not ("bank" or "account") || f.BankArea==0 || (x.Country==188)==(f.BankArea==1))
                && new[]{x.Title,x.Inn,x.Bic,x.Swift,x.Clearing,x.Number}.Any(text=>text?.Contains(search,StringComparison.OrdinalIgnoreCase)==true)).ToArray());
        }
    }
}
