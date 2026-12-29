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
            DocumentSection<Allocation> Split(string key)=>SzRules.Section(key,49,[
                new(Guid.NewGuid(),49,key,7,10,new(1,60,key=="vat"?10:null)),
                new(Guid.NewGuid(),49,key,8,11,new(1,60,key=="vat"?10:null))]);
            store.Seed(49,body,initial:new([..definition.Sections.Select(Split)]));
            var events=Enumerable.Range(1,20).Select(i=>new DocumentSignature(
                new(i,35,null,202,222,new DateTime(2026,1,i),i==20?SignatureKind.Final:SignatureKind.Ordinary),
                "Согласовано","Подписант","Представляемый",false)).ToArray();
            store.Mutate(35,x=>x with { Signs=new(35,1,new Dictionary<short,SignAccess>(),events,
                events.Select(y=>y.Fact),[],false,false) });
            if(body is Contributions fund)
            {
                store.Seed(36,(T)(Memo)(fund with { Period="МС.01.2017" }));
                var old=fund with {Sum1=10,Sum2=20,Sum3=30,Sum4=40,Sum5=50,Sum6=60,Sum7=70,Amount=280,
                    Reg2="002",Reg3="003",Reg4="004",Reg5="005",Reg6="006",Reg7="007",Distributed=222};
                store.Seed(37,(T)(Memo)old);
                store.Seed(38,(T)(Memo)(old with {Period="МС.01.2017",Sum3=null,Sum5=null,Reg3="",Reg5="",Amount=200}));
                store.Seed(39,(T)(Memo)(fund with {Period="МС.01.2017",Sum1=null,Reg1="",Sum3=17,Sum5=23,
                    Reg3="003",Reg5="005",Amount=40}));
                store.Seed(40,(T)(Memo)(fund with {Sum1=35,Amount=35,Reg1="0987",Purpose="Свой текст",Oktmo="00123456789"}));
            }
            store.HiddenId=33;
            store.Seed(34,body,code:999);
            services.AddSingleton<IDocumentStore<T>>(store);
        }
        Add(SzDefinitions.DomesticForm(),new Domestic { Vat=1 });
        Add(SzDefinitions.CorrespondentForm(),new Correspondent { CorrespondentAccount=15,Vat=1 });
        Add(SzDefinitions.CurrencyTransferForm(),new CurrencyTransfer { PaymentCurrency=184 });
        Add(SzDefinitions.TaxPaymentForm(new(2020,12,13,"010","ЕНП · проверка")),new TaxPayment { TaxKind=1,Kbk="001",Status=1,Oktmo="00123456" });
        Add(SzDefinitions.ContributionsForm(),new Contributions { Period="МС.01.2010",Status=1,Oktmo="00123456",Sum1=120,Reg1="001" });
    }

    /// <summary>Локальные счётчики попыток, точек ожидания и подтверждённых эффектов.</summary>
    public static void Attach(WebApplication app)
    {
        if(!app.Environment.IsDevelopment())throw new InvalidOperationException();
        var store=(MemoryDocuments<Domestic>)app.Services.GetRequiredService<IDocumentStore<Domestic>>();
        void Signers<T>(bool allow) where T:Memo
        {
            var active=(MemoryDocuments<T>)app.Services.GetRequiredService<IDocumentStore<T>>();
            active.Signers=allow?[new(101,"Автор"),new(202,"Представляемый")]:[new(101,"Автор")];
        }
        TaskCompletionSource<string?>? notification=null;
        int waiting=0;
        IResult Counters<T>() where T:Memo
        {
            var active=(MemoryDocuments<T>)app.Services.GetRequiredService<IDocumentStore<T>>();
            return Results.Json(new {active.DocumentRequests,active.SignatureRequests,active.CoreWrites,active.SignWrites,
                active.NumberCalls,active.Reads,active.SectionWrites,waiting});
        }
        // Контракт получателя ПП воспроизведён независимо от SzRules.Lines. Доступны только данные этого стенда.
        app.MapGet("/receiver",async (HttpContext context)=>
        {
            var args=context.Request.Query;
            if(!args.ContainsKey("part"))return Results.Json(args.ToDictionary(k=>k.Key,v=>v.Value.ToString()));
            if(!int.TryParse(args["docid"],out var id) || !int.TryParse(args["part"],out var part) || part is <0 or >11)
                return Results.BadRequest();
            var data=app.Services.GetRequiredService<IDocumentStore<Contributions>>();
            var doc=await data.ReadAsync(id,context.RequestAborted);
            var f=doc.Content.Body;
            var (amount,reg)=part switch
            {
                0 or 7=>(f.Sum1,f.Reg1),1 or 8=>(f.Sum2,f.Reg2),2=>(f.Sum3,f.Reg3),
                3 or 9=>(f.Sum4,f.Reg4),4=>(f.Sum5,f.Reg5),5 or 10=>(f.Sum6,f.Reg6),_=>(f.Sum7,f.Reg7)
            };
            return Results.Json(new {id,part,amount,reg,kbk=app.Configuration["SZ:KBK"+(part+1)]});
        });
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
                case "allow":
                case "withdraw":
                    var allow=action=="allow";
                    Signers<Domestic>(allow);
                    Signers<Correspondent>(allow);
                    Signers<CurrencyTransfer>(allow);
                    Signers<TaxPayment>(allow);
                    Signers<Contributions>(allow);
                    break;
                case "hide":store.HiddenId=31;break;
                case "show":store.HiddenId=33;break;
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
        public Task<int?> Previous(int payer,int id,DateOnly day,CancellationToken ct)=>
            Task.FromResult<int?>(payer!=11 || id==31 || day<new DateOnly(2026,1,2)?null:31);
        public Task<Choice[]> Find(SzFilter f,string search,int? id,CancellationToken ct)
        {
            Choice[] rows=f.Source switch
            {
                "person"=>[new(){Id=11,Verified=true,Title="Альфа",Name="Альфа",Country=188,Inn="111",Kpp="01"},new(){Id=12,Verified=true,Title="Бета",Name="Бета",Country=185,Inn="222",Kpp="02",LocalAddress="Тестовый адрес"},
                    new(){Id=19,Verified=true,Title="Гамма",Name="Гамма",Country=188,Inn="333",Kpp="03"}],
                "bank"=>[new(){Id=20,Country=188,Title="Банк",Name="Банк",Bic="001",Clearing="002",Swift="TESTONE",Inn="333"},new(){Id=21,Country=185,Title="Иностранный банк",Name="Иностранный банк",Bic="003",Swift="TESTTWO",Inn="444"}],
                "account"=>[new(){Id=13,Bank=20,Country=188,Manager=12,Currency=183,Title="Банк · основной",Number="0001"},
                    new(){Id=14,Bank=21,Country=185,Manager=12,Currency=183,Title="Банк · зарубежный",Number="0002"},
                    new(){Id=15,Bank=20,Country=188,Manager=21,Currency=183,Title="Банк · корреспондент",Number="0003"},
                    new(){Id=16,Bank=21,Country=185,Manager=12,Currency=184,Title="Банк · USD",Number="0004"},
                    new(){Id=17,Bank=20,Country=188,Manager=12,Currency=185,Title="Банк · EUR",Number="0005"},
                    new(){Id=18,Bank=20,Country=188,Manager=19,Currency=183,Title="Счёт приложения",Number="0006"},
                    new(){Id=19,Bank=20,Country=188,Manager=19,Currency=183,Title="Счёт договора",Number="0007"}],
                "currency"=>[new(){Id=183,Title="RUB"},new(){Id=184,Title="USD"},new(){Id=185,Title="EUR"}],
                "rate"=>[new(){Id=184,Fraction=f.Day.Day==1?89:90,Amount=f.Principal*(f.Day.Day==1?89:90)}],
                "working"=>[new(){Id=1}],
                "route"=>[new(){Id=50,Kind=f.Kind??2066,Manager=22,Title="http://localhost:15573/receiver"}],
                "linked" or "materials" or "candidates"=>[],
                "prior"=>[],
                "breakdown" when f.Manager==45=>[new(){Id=1,Amount=120,Fraction=20}],
                "passports" when f.Manager==57=>[new(){Id=59,Kind=2166}],
                "basis" when f.Manager is 676 or 186 or 551=>[new(){Id=59,Kind=2166,Title="Паспорт 59"}],
                "basis" when f.Manager is 63 or 175 or 549=>[new(){Id=44,SpecialBudget=1,Kind=2304,Title="Договор 44",Country=188,Other=11,Manager=12,Currency=183},
                    new(){Id=57,Kind=2304,Title="Договор 57",Country=188,Other=11,Manager=19,Currency=183,ByApplication=true,Bank=19}],
                "basis" when f.Manager is 74 or 550 or 176=>[new(){Id=45,Kind=2283,Title="Счёт 45",Country=188,Other=11,Manager=12,Currency=183,Amount=120},
                    new(){Id=46,Kind=2078,Title="Акт 46",Country=188,Other=11,Manager=12,Currency=183,Amount=60,CuratorSigned=false},
                    new(){Id=58,Kind=2324,Title="Приложение 58",Other=11,Manager=19,AgreementId=57,Bank=18},
                    new(){Id=47,Kind=2145,Title="Накладная 47",Country=188,Other=11,Manager=12,Currency=183,Amount=180},
                    new(){Id=48,Kind=2070,Title="Фактура 48",Country=188,Other=11,Manager=12,Currency=183,Amount=240}],
                "invoice" when f.Manager==48=>[new(){Id=46,Kind=2078},new(){Id=47,Kind=2145}],
                "breakdown" when f.Manager==46=>[new(){Id=1,Amount=60,Fraction=10}],
                "breakdown" when f.Manager==47=>[new(){Id=1,Amount=180,Fraction=30}],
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
