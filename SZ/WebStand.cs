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
        services.AddSingleton<ISzDirectory>(new Directory(builder.Configuration["URI_store_form"]!));
        void Add<T>(DocumentDefinition<T> definition,T value) where T:Memo
        {
            var store=SzTests.Store(definition);
            var body=value with { Payer=11,Recipient=12,Account=value is Correspondent?14:value is CurrencyTransfer?16:13,Purpose="Проверка",Due=new(2026,1,2),Currency=183,Amount=120 };
            DocumentSection<Allocation> Rows(string key)=>SzRules.Section(key,31,[new(Guid.NewGuid(),31,key,7,10,new(1,120,key=="vat"?20:null))]);
            store.Seed(31,body,initial:new([..definition.Sections.Select(Rows)]));
            store.Seed(32);
            if(body is Fiscal)
                store.Seed(57,body,links:new(57,[new(111,74,45,2283,57,1,1,new(2026,1,1),101)],definition.Bases));
            store.Seed(35,body);
            if(body is TaxPayment ordinary)
                store.Seed(52,(T)(Memo)(ordinary with {TaxKind=100,Kbk="Старый",Purpose="Архивный налог",Oktmo=""}));
            if(body is CurrencyTransfer foreign)
                store.Seed(50,(T)(Memo)(foreign with {CorrespondentAccount=23}));
            if(body is Domestic local)
                store.Seed(51,(T)(Memo)(local with {Request=78}));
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
            if(body is Domestic inherited)
            {
                store.Seed(53,(T)(Memo)(inherited with {Request=78}));
                var assigned=new DocumentSignature(new(88,53,null,202,222,new DateTime(2026,1,4),SignatureKind.Ordinary),
                    "Подписано","Подписант","Представляемый",false);
                store.Mutate(53,x=>x with {Signs=new(53,1,new Dictionary<short,SignAccess>(),[assigned],[assigned.Fact],[],false,false)});
            }
            store.HiddenId=33;
            store.Seed(34,body,code:999);
            services.AddSingleton<IDocumentStore<T>>(store);
        }
        Add(SzDefinitions.DomesticForm(),new Domestic { Vat=1 });
        Add(SzDefinitions.CorrespondentForm(),new Correspondent { CorrespondentAccount=15,Vat=1 });
        Add(SzDefinitions.CurrencyTransferForm(),new CurrencyTransfer { PaymentCurrency=184 });
        Add(SzDefinitions.TaxPaymentForm(new(DateTime.Today.Year,12,13,"010","ЕНП · проверка")),new TaxPayment { TaxKind=1,Kbk="001",Status=1,Oktmo="00123456" });
        Add(SzDefinitions.ContributionsForm(),new Contributions { Period="МС.01.2010",Status=1,Oktmo="00123456",Sum1=120,Reg1="001" });
    }

    /// <summary>Локальные счётчики попыток, точек ожидания и подтверждённых эффектов.</summary>
    public static void Attach(WebApplication app)
    {
        if(!app.Environment.IsDevelopment())throw new InvalidOperationException();
        var store=(MemoryDocuments<Domestic>)app.Services.GetRequiredService<IDocumentStore<Domestic>>();
        var directory=(Directory)app.Services.GetRequiredService<ISzDirectory>();
        void Signers<T>(bool allow,int represented=202) where T:Memo
        {
            var active=(MemoryDocuments<T>)app.Services.GetRequiredService<IDocumentStore<T>>();
            active.Signers=allow?[new(101,"Автор"),new(represented,"Представляемый")]:[new(101,"Автор")];
        }
        TaskCompletionSource<string?>? notification=null;
        int waiting=0;
        IResult Counters<T>() where T:Memo
        {
            var active=(MemoryDocuments<T>)app.Services.GetRequiredService<IDocumentStore<T>>();
            return Results.Json(new {active.DocumentRequests,active.SignatureRequests,active.CoreWrites,active.SignWrites,
                active.NumberCalls,active.Reads,active.SectionWrites,active.DescriptionWrites,waiting,
                directory.Lookups,directory.Held,directory.Calls});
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
                case "extra":directory.Extra=true;break;
                case "allow":
                case "replace":
                case "withdraw":
                    var allow=action!="withdraw";
                    var represented=action=="replace"?303:202;
                    Signers<Domestic>(allow,represented);
                    Signers<Correspondent>(allow,represented);
                    Signers<CurrencyTransfer>(allow,represented);
                    Signers<TaxPayment>(allow,represented);
                    Signers<Contributions>(allow,represented);
                    break;
                case "hide":store.HiddenId=31;break;
                case "show":store.HiddenId=33;break;
                case "account-hold":directory.Hold("account");break;
                case "calendar-hold":directory.Hold("working");break;
                case "rate-hold":directory.Hold("rate");break;
                case "probe-fail":store.FailAccessProbe=true;break;
                case "open-hold":
                    directory.Hold("open");
                    store.BeforeRead=async ()=>await directory.Pause("open");
                    break;
                case "resume":directory.Resume();break;
                case "request-on":directory.Requests=true;break;
                case "request-off":directory.Requests=false;break;
                case "single-11":directory.Mode=11;directory.Linked=false;break;
                case "single-21":directory.Mode=21;directory.Linked=false;break;
                case "multiple-12":directory.Mode=12;directory.Linked=false;break;
                case "multiple-22":directory.Mode=22;directory.Linked=false;break;
                case "child":directory.Linked=true;break;
                case "stale-previous":directory.PreviousId=37;break;
                case "regular-previous":directory.PreviousId=31;break;
                case "expired":directory.Expired=true;break;
                case "similar":store.DuplicateTarget=32;break;
                case "another":store.DuplicateTarget=49;break;
                case "no-match":store.DuplicateTarget=null;break;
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

    private sealed class Directory(string receiver):ISzDirectory
    {
        internal bool Requests,Linked,Expired,Extra;
        internal int Lookups,Held,Calls;
        private TaskCompletionSource? signal;
        private string? filter;
        internal void Hold(string next)
        {
            filter=next;
            Calls=0;
            signal=new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        internal void Resume()
        {
            filter=null;
            signal?.TrySetResult();
        }
        internal async Task<int> Pause(string key)
        {
            if(signal==null || key!=filter)return 0;
            var call=Interlocked.Increment(ref Calls);
            if(call==1)
            {
                Interlocked.Increment(ref Held);
                try {await signal.Task.WaitAsync(TimeSpan.FromSeconds(30));}
                finally {Interlocked.Decrement(ref Held);}
            }
            return call;
        }
        internal int Mode=22,PreviousId=31;
        public Task<bool> MayRequest(CancellationToken ct)=>Task.FromResult(Requests);
        public Task<bool> MayCreate(int recipient,CancellationToken ct)=>Task.FromResult(recipient==12);
        public Task<int?> Previous(int payer,int id,DateOnly day,CancellationToken ct)=>
            Task.FromResult<int?>(payer!=11 || id==PreviousId || day<new DateOnly(2026,1,2)?null:PreviousId);
        public async Task<Choice[]> Find(SzFilter f,string search,int? id,CancellationToken ct)
        {
            Interlocked.Increment(ref Lookups);
            var ordinal=f.Source=="account" && (f.Manager!=19 || id!=null)?0:await Pause(f.Source);
            if(ordinal==2 && f.Source=="working")throw new TimeoutException();
            Choice[] rows=f.Source switch
            {
                "person"=>[new(){Id=11,Verified=true,Title="Альфа",Name="Альфа",Country=188,Inn="111",Kpp="01"},new(){Id=12,Verified=true,Title="Бета",Name="Бета",Country=185,Inn="222",Kpp="02",LocalAddress="Тестовый адрес"},
                    new(){Id=19,Verified=true,Title="Гамма",Name="Гамма",Country=188,Inn="333",Kpp="03"},
                    new(){Id=54,Verified=true,Title="Дельта",Name="Дельта",Country=188,Inn="555",Kpp="04"}],
                "bank"=>[new(){Id=20,Country=188,Title="Банк",Name="Банк",Bic="001",Clearing="002",Swift="TESTONE",Inn="333"},new(){Id=21,Country=185,Title="Иностранный банк",Name="Иностранный банк",Bic="003",Swift="TESTTWO",Inn="444"}],
                "account"=>[new(){Id=13,Bank=20,Country=188,Manager=12,Currency=183,Title="Банк · основной",Number="0001"},
                    new(){Id=14,Bank=21,Country=185,Manager=12,Currency=183,Title="Банк · зарубежный",Number="0002"},
                    new(){Id=15,Bank=20,Country=188,Manager=21,Currency=183,Title="Банк · корреспондент",Number="0003"},
                    new(){Id=16,Bank=21,Country=185,Manager=12,Currency=184,Title="Банк · USD",Number="0004"},
                    new(){Id=17,Bank=20,Country=188,Manager=12,Currency=185,Title="Банк · EUR",Number="0005"},
                    new(){Id=18,Bank=20,Country=188,Manager=19,Currency=183,Title="Счёт приложения",Number="0006"},
                    new(){Id=19,Bank=20,Country=188,Manager=19,Currency=183,Title="Счёт договора",Number="0007"},
                    new(){Id=23,Bank=20,Country=188,Manager=21,Currency=184,Title="Корреспондент USD",Number="0008"},
                    new(){Id=24,Bank=20,Country=188,Manager=11,Currency=183,Title="Счёт Альфа",Number="0009"},
                    new(){Id=25,Bank=21,Country=185,Manager=54,Currency=183,Title="Счёт Дельта",Number="0010"}],
                "currency"=>[new(){Id=183,Title="RUB"},new(){Id=184,Title="USD"},new(){Id=185,Title="EUR"}],
                "rate" when ordinal==2=>[],
                "rate"=>[new(){Id=184,Fraction=ordinal>0?ordinal*10:f.Day.Day==1?89:90,Amount=f.Principal*(f.Day.Day==1?89:90)}],
                "working"=>[new(){Id=1}],
                "cash-flow" when f.Members?.Contains(45)==true=>[new(){Id=45,Kind=2283,Currency=183,Amount=120}],
                "request" when Requests=>[new(){Id=78,Title="Заявка 78"}],
                "request"=>[],
                "route"=>[new(){Id=50,Kind=f.Kind??2066,Manager=Mode,Title=receiver+"?source=test"}],
                "linked" when Linked && f.Kind==2066=>[new(){Id=79,Title="Платёж 79",Manager=1,Amount=120,Stamp=new(2026,1,3)}],
                "candidates" when !Linked=>[new(){Id=79,Title="Платёж 79",Kind=f.Kind??2066}],
                "linked" or "materials" or "candidates"=>[],
                "prior"=>[],
                "breakdown" when f.Manager==45=>[new(){Id=1,Amount=120,Fraction=20}],
                "passports" when f.Manager==57=>[new(){Id=59,Kind=2166}],
                "passports" when f.Manager==60=>[new(){Id=61,Kind=2166}],
                "basis" when f.Manager is 676 or 186 or 551=>[new(){Id=59,Kind=2166,Title="Паспорт 59"},new(){Id=61,Kind=2166,Title="Паспорт 61"}],
                "basis" when f.Manager is 63 or 175 or 549=>[new(){Id=44,SpecialBudget=1,Kind=2304,Title="Договор 44",Country=188,Other=11,Manager=12,Currency=183},
                    new(){Id=57,Kind=2304,Title="Договор 57",Country=188,Other=11,Manager=19,Currency=183,ByApplication=true,Bank=19},
                    new(){Id=60,Kind=2304,Title="Договор 60",Country=188,Other=11,Manager=19,Currency=183}],
                "basis" when f.Manager is 74 or 550 or 176=>[new(){Id=45,Kind=2283,Title="Счёт 45",Country=188,Other=11,Manager=12,Currency=183,Amount=120},
                    new(){Id=46,Kind=2078,Title="Акт 46",Country=188,Other=11,Manager=12,Currency=183,Amount=60,CuratorSigned=false},
                    new(){Id=58,Kind=2324,Title="Приложение 58",Other=11,Manager=19,AgreementId=57,Bank=18},
                    new(){Id=47,Kind=2145,Title="Накладная 47",Country=188,Other=11,Manager=12,Currency=183,Amount=180},
                    new(){Id=48,Kind=2070,Title="Фактура 48",Country=188,Other=11,Manager=12,Currency=183,Amount=240}],
                "invoice" when f.Manager==48=>[new(){Id=46,Kind=2078},new(){Id=47,Kind=2145}],
                "breakdown" when f.Manager==46=>[new(){Id=1,Amount=60,Fraction=10}],
                "breakdown" when f.Manager==47=>[new(){Id=1,Amount=180,Fraction=30}],
                "vat"=>[new(){Id=1,Title="20 %",Fraction=.2m},new(){Id=2,Title="0 %",Fraction=0},new(){Id=3,Title="Без НДС"}],
                "budget"=>[new(){Id=1,Title="Поставка"}],
                _=>[]
            };
            if(Extra && f.Source=="person")
                rows=[..rows,new(){Id=65,Verified=true,Title="Север · 5200",Name="Север",Country=188,Inn="5200",Kpp="05"},
                    new(){Id=66,Verified=true,Title="Север · 5201",Name="Север",Country=188,Inn="5201",Kpp="06"}];
            if(Extra && f.Source=="bank")
                rows=[..rows,new(){Id=22,Country=188,Title="Второй банк",Name="Второй банк",Bic="009",Clearing="008",Swift="THIRD"},
                    new(){Id=26,Country=185,Title="Второй иностранный",Name="Второй иностранный",Bic="010",Swift="FOURTH"}];
            return rows.Where(x=>(id==null || x.Id==id)
                && (f.Source!="account" || ((f.Other==null || f.Other==x.Bank) && (f.Manager==null || f.Manager==x.Manager)
                    && f.Currency==x.Currency && (!f.Intermediary || x.Manager==21) && !(Expired && x.Id==13) &&
                    !(x.Id is 15 or 23 && f.Day==new DateOnly(2026,1,3)) &&
                    !(x.Id is 14 or 16 && f.Day==new DateOnly(2026,1,4))))
                && (f.Source is not ("bank" or "account") || f.BankArea==0 || (x.Country==188)==(f.BankArea==1))
                && new[]{x.Title,x.Inn,x.Bic,x.Swift,x.Clearing,x.Number}.Any(text=>text?.Contains(search,StringComparison.OrdinalIgnoreCase)==true)).ToArray();
        }
    }
}
