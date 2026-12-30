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
        services.AddSingleton<IDocumentMessages>(new Messages());
        services.AddSingleton<ISzDirectory>(new Directory(builder.Configuration["URI_store_form"]!));
        void Add<T>(DocumentDefinition<T> definition,T value) where T:Memo
        {
            var store=SzTests.Store(definition);
            var body=value with { Payer=11,Recipient=12,Account=value is Correspondent?14:value is CurrencyTransfer?16:13,Purpose="Проверка",Due=new(2026,1,2),Currency=183,Amount=120 };
            DocumentSection<Allocation> Rows(string key)=>SzRules.Section(key,31,[new(Guid.NewGuid(),31,key,7,10,new(1,120,key=="vat"?20:null))]);
            store.Seed(31,body,initial:new([..definition.Sections.Select(Rows)]));
            store.Seed(32);
            if(body is Domestic)
                store.Seed(67,body,links:new(67,[new(124,74,48,2070,67,1,1,new(2026,1,1),101)],definition.Bases));
            if(body is CurrencyTransfer expired)
                store.Seed(68,(T)(Memo)(expired with {Due=new(2026,1,4),CorrespondentAccount=31}));
            if(body is Fiscal)
                store.Seed(57,body,links:new(57,[new(111,74,45,2283,57,1,1,new(2026,1,1),101)],definition.Bases));
            store.Seed(35,body);
            if(body is CurrencyTransfer or Correspondent)
            {
                for(int n=3;n<=4;n++)
                {
                    var dated=body is CurrencyTransfer fx?(T)(Memo)(fx with {CorrespondentAccount=23}):body;
                    store.Seed(60+n,dated with {Due=new(2026,1,n)});
                }
            }
            if(body is TaxPayment ordinary)
                store.Seed(52,(T)(Memo)(ordinary with {TaxKind=100,Kbk="Старый",Purpose="Архивный налог",Oktmo=""}));
            if(body is CurrencyTransfer foreign)
                store.Seed(50,(T)(Memo)(foreign with {CorrespondentAccount=23}));
            if(body is Domestic local)
            {
                store.Seed(51,(T)(Memo)(local with {Request=78}));
                store.Seed(54,body,links:new(54,[new(112,63,44,2304,54,1,1,new(2026,1,1),101),
                    new(113,676,59,2166,54,1,1,new(2026,1,1),101)],definition.Bases));
            }
            DocumentSection<Allocation> Split(string key)=>SzRules.Section(key,49,[
                new(Guid.NewGuid(),49,key,7,10,new(1,60,key=="vat"?10:null)),
                new(Guid.NewGuid(),49,key,8,11,new(1,60,key=="vat"?10:null))]);
            store.Seed(49,body,initial:new([..definition.Sections.Select(Split)]));
            var events=Enumerable.Range(1,20).Select(i=>new DocumentSignature(
                new(i,35,null,202,222,new DateTime(2026,1,i),i==20?SignatureKind.Final:SignatureKind.Ordinary),
                "Согласовано","Подписант","Представляемый",false)).ToArray();
            store.Mutate(35,x=>x with { Signs=new(35,1,new Dictionary<short,SignAccess>(),events,
                events.Select(y=>y.Fact),[],false,false) });
            DocumentSection<Allocation> Printing(string key)=>SzRules.Section(key,61,[
                new(Guid.NewGuid(),61,key,7,10,new(1,54,key=="vat"?9:null)),
                new(Guid.NewGuid(),61,key,8,11,new(key=="vat"?1:2,66,key=="vat"?11:null))]);
            if(body is Domestic or Correspondent)
            {
                foreach(var id in new[]{65,66})
                {
                    var mode=id==65?0:2;
                    decimal? rate=id==65?2:null;
                    var converted=body is Domestic rub?(Memo)(rub with {Currency=184,Mode=mode,Rate=rate}):
                        ((Correspondent)(Memo)body) with {Currency=184,Mode=mode,Rate=rate};
                    DocumentSection<Allocation> Foreign(string key)=>SzRules.Section(key,id,[
                        new(Guid.NewGuid(),id,key,7,10,new(1,120,key=="vat"?20:null))]);
                    store.Seed(id,(T)converted,initial:new([..definition.Sections.Select(Foreign)]));
                }
            }
            var bases=definition.Bases.FirstOrDefault(x=>x.FieldId is 63 or 175 or 549);
            if(body is Commercial)
            {
                var field=definition.Bases.Single(x=>x.FieldId is 74 or 550 or 176).FieldId;
                foreach(var id in new[]{69,70})
                {
                    DocumentSection<Allocation> Current(string key)=>SzRules.Section(key,id,[
                        new(Guid.NewGuid(),id,key,7,10,new(1,120,key=="vat"?20:null))]);
                    // В 69 недоступно только чужое поле. В 70 недоступно основание самой формы.
                    store.Seed(id,body,initial:new([..definition.Sections.Select(Current)]),links:new(id,[
                        new(125,bases!.FieldId,44,2304,id,1,1,new(2026,1,1),101),
                        new(126,field,id==69?45:998,2283,id,2,1,new(2026,1,1),101),
                        new(127,field==74?550:74,999,2078,id,3,1,new(2026,1,1),101)],definition.Bases));
                }
            }
            store.Seed(61,body with {Purpose=new string('Я',207)+"ЮЭЁ"},
                "Начало описания "+new string('А',530)+" Конец описания",new([..definition.Sections.Select(Printing)]),
                bases==null?null:new(61,[new(104,bases.FieldId,44,2304,61,1,1,new(2026,1,1),101)],definition.Bases));
            var signed=events.Select(x=>x with {Fact=x.Fact with {DocumentId=61}}).ToArray();
            store.Mutate(61,x=>x with {Signs=new(61,1,new Dictionary<short,SignAccess>(),signed,
                signed.Select(y=>y.Fact),[],false,false)});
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
                store.Seed(70,(T)(Memo)(fund with {Payer=12,Reg1="070"}));
                store.Seed(71,(T)(Memo)(fund with {Due=new(2026,1,3),Reg1="071"}));
                store.Seed(72,(T)(Memo)(fund with {Reg1="072"}));
                store.Seed(73,(T)(Memo)(fund with {Reg1="073"}));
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
        Add(SzDefinitions.TaxPaymentForm(new(DateTime.Today.Year,12,13,"999 0 00 00000 00 0000 010","ЕНП · проверка"){RecipientBankId=20}),new TaxPayment { TaxKind=1,Kbk="001",Status=1,Oktmo="00123456" });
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
                directory.Lookups,directory.Held,directory.Calls,directory.CalendarChecks});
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
            return Results.Json(new {id,part,amount,reg,kbk=app.Services.GetRequiredService<Kesco.App.Web.Docs.SZ.TaxSettings>().Code(part)});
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
                case "employee-a":
                case "employee-b":
                    var identity=app.Services.GetRequiredService<Vacation.VacationFixture>();
                    identity.Role=store.Actor=action=="employee-b"?102:101;
                    break;
                case "hide":store.HiddenId=31;break;
                case "show":store.HiddenId=33;break;
                case "unavailable":directory.Failure="missing";break;
                case "read-error":directory.Failure="error";break;
                case "refresh-choices":directory.Failure=null;break;
                case "name-hold":directory.Hold("payer");break;
                case "bank-hold":directory.Hold("bank-date");break;
                case "chain":directory.Chain=true;break;
                case "plain":directory.Chain=false;break;
                case "account-hold":directory.Hold("account");break;
                case "attachment-hold":directory.Hold("attachment");break;
                case "recipient-hold":directory.Hold("recipient");break;
                case "manager-changed":directory.Moved=1;break;
                case "intermediary-changed":directory.Moved=2;break;
                case "enp-directory-reset":directory.NotGovernment=false;break;
                case "enp-directory":directory.NotGovernment=true;break;
                case "enp-change-bank":directory.Keeper=22;break;
                case "enp-restore-bank":directory.Keeper=20;break;
                case "manager-reset":directory.Moved=0;break;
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
                case "paid-currency":directory.Paid=184;break;
                case "paid-same":directory.Paid=183;break;
                case "paid-partial":directory.Paid=-1;break;
                case "stale-previous":directory.PreviousId=37;break;
                case "regular-previous":directory.PreviousId=31;break;
                case "missing-previous":directory.PreviousId=0;break;
                case "wrong-type":directory.PreviousId=34;break;
                case "other-payer":directory.PreviousId=70;break;
                case "future-previous":directory.PreviousId=71;break;
                case "closed-previous":directory.PreviousId=33;break;
                case "self-previous":directory.PreviousId=40;break;
                case "same-day":directory.PreviousId=73;break;
                case "off-budget":directory.OfferBudget=true;break;
                case "budget-reassigned":directory.Root=9;break;
                case "budget-original":directory.Root=1;break;
                case "moved-budget":directory.OfferBudget=false;break;
                case "mixed-invoice":directory.Failure="currency";break;
                case "hidden-invoice":directory.Failure="denied";break;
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

    private sealed class Messages:IDocumentMessages
    {
        public Task<IReadOnlyList<DocumentMessage>> ReadAsync(int id,CancellationToken ct)=>
            Task.FromResult<IReadOnlyList<DocumentMessage>>(id is 31 or 61?
                [new(){Отправитель="Автор",Получатели="Адресат",Сообщение="Рассмотрено <b>только текст</b>",
                    Отправлено=new(2026,1,1,22,30,7,DateTimeKind.Unspecified)}]:[]);
    }

    private sealed class Directory(string receiver):ISzDirectory
    {
        internal bool Requests,Linked,Expired,Extra,Chain,OfferBudget,NotGovernment;
        internal int Lookups,Held,Calls,CalendarChecks,Paid,Moved;
        internal string? Failure;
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
        internal int Mode=22,PreviousId=31,Root=1,Keeper=20;
        public Task<bool> MayRequest(CancellationToken ct)=>Task.FromResult(Requests);
        public Task<bool> MayCreate(int recipient,CancellationToken ct)=>Task.FromResult(recipient==12);
        public Task<int?> Previous(int payer,int id,DateOnly day,CancellationToken ct)=>
            Task.FromResult<int?>(payer!=11 || id==PreviousId || PreviousId==0 || day<new DateOnly(2026,1,2)?null:PreviousId);
        public async Task<Choice[]> Find(SzFilter f,string search,int? id,CancellationToken ct)
        {
            Interlocked.Increment(ref Lookups);
            if(f.Source=="working")Interlocked.Increment(ref CalendarChecks);
            if(f.Source=="person" && f.Payer && id==11)await Pause("payer");
            if(f.Source=="person" && id==19)await Pause("recipient");
            if(f.Source=="basis" && f.Manager==74 && id==58)await Pause("attachment");
            var changed=Moved==1 && id is 13 or 14 or 16 || Moved==2 && id is 15 or 23;
            if(f.Source=="account-owner")return changed && f.Manager>0?[new(){ Id=id!.Value }]:[];
            if(f.Source=="account" && id==15 && f.Day==new DateOnly(2026,1,3))await Pause("bank-date");
            if(f.Source=="person" && id==19 || f.Source=="vat" && id==2)
            {
                if(Failure=="missing")return [];
                if(Failure=="error")throw new TimeoutException("Тестовый отказ разрешения ключа.");
            }
            var ordinal=f.Source=="account" && (f.Manager!=19 || id!=null)?0:await Pause(f.Source);
            if(ordinal==2 && f.Source=="working")throw new TimeoutException();
            Choice[] rows=f.Source switch
            {
                "person"=>[new(){Id=11,Verified=true,Title="Альфа",Name="Альфа",Country=188,Inn="111",Kpp="01"},new(){Id=12,Verified=true,Title="Бета",Name="Бета",Country=185,Inn="222",Kpp="02",LocalAddress="Тестовый адрес"},
                    new(){Id=19,Verified=true,Title="Гамма",Name="Гамма",Country=188,Inn="333",Kpp="03"},
                    new(){Id=54,Verified=true,Title="Дельта",Name="Дельта",Country=188,Inn="555",Kpp="04"}],
                "bank"=>[new(){Id=20,Country=188,Title="Банк",Name="Банк",Bic="001",Clearing="002",Swift="TESTONE",Inn="333"},new(){Id=21,Country=185,Title="Иностранный банк",Name="Иностранный банк",Bic="003",Swift="TESTTWO",Inn="444"}],
                "account-bank" when f.Manager==12 && id is 14 or 16=>[new(){Id=id.Value,Bank=21}],
                "account"=>[new(){Id=13,Bank=Keeper,Country=188,Manager=12,Currency=183,Title="Банк · основной",Number="0001"},
                    new(){Id=14,Bank=21,Country=185,Manager=12,Currency=183,Title="Банк · зарубежный",Number="0002"},
                    new(){Id=15,Bank=20,Country=188,Manager=21,Currency=183,Title="Банк · корреспондент",Number="0003"},
                    new(){Id=16,Bank=21,Country=185,Manager=12,Currency=184,Title="Банк · USD",Number="0004"},
                    new(){Id=17,Bank=20,Country=188,Manager=12,Currency=185,Title="Банк · EUR",Number="0005"},
                    new(){Id=18,Bank=20,Country=188,Manager=19,Currency=183,Title="Счёт приложения",Number="0006"},
                    new(){Id=19,Bank=20,Country=188,Manager=19,Currency=183,Title="Счёт договора",Number="0007",Branch="Филиал договора"},
                    new(){Id=23,Bank=20,Country=188,Manager=21,Currency=184,Title="Корреспондент USD",Number="0008"},
                    new(){Id=24,Bank=20,Country=188,Manager=11,Currency=183,Title="Счёт Альфа",Number="0009"},
                    new(){Id=25,Bank=21,Country=185,Manager=54,Currency=183,Title="Счёт Дельта",Number="0010"}],
                "currency"=>[new(){Id=183,Title="RUB"},new(){Id=184,Title="USD"},new(){Id=185,Title="EUR"}],
                "rate" when ordinal==2=>[],
                "rate"=>[new(){Id=184,Fraction=ordinal>0?ordinal*10:f.Day.Day==1?89:90,Amount=f.Principal*(f.Day.Day==1?89:90)}],
                "working"=>[new(){Id=1}],
                "cash-flow" when f.Members?.Contains(45)==true=>[new(){Id=45,Kind=2283,Currency=183,Amount=120}],
                "route"=>[new(){Id=50,Kind=f.Kind??2066,Manager=Mode,Title=receiver+"?source=test"}],
                "linked" when Paid<0 && f.Kind==2259=>[new(){Id=92,Title="Перевод 92",Kind=2259,Manager=2,
                    Other=12,Bank=11,Currency=183,Amount=100,Fraction=1,Stamp=new(2026,1,3)},new(){Id=0,MissingBody=true}],
                "linked" when Paid>0 && f.Kind==2259=>[new(){Id=92,Title="Перевод 92",Kind=2259,Manager=2,
                    Other=12,Bank=11,Currency=Paid,Amount=100,Fraction=1,Stamp=new(2026,1,3)}],
                "linked" when Linked && f.Kind==2066=>[new(){Id=79,Title="Платёж 79",Manager=1,Amount=120,Stamp=new(2026,1,3)}],
                "candidates" when !Linked=>[new(){Id=79,Title="Платёж 79",Kind=f.Kind??2066}],
                "linked" or "materials" or "candidates"=>[],
                "prior"=>[],
                "breakdown" when f.Manager==45=>[new(){Id=1,Amount=120,Fraction=20}],
                "passports" when f.Manager==57=>[new(){Id=59,Kind=2166}],
                "passports" when f.Manager==60=>[new(){Id=61,Kind=2166}],
                "basis" when f.Manager is 676 or 186 or 551=>[new(){Id=59,Kind=2166,Title="Паспорт 59"},new(){Id=61,Kind=2166,Title="Паспорт 61"}],
                "basis" when f.Manager is 63 or 175 or 549=>[new(){Id=44,SpecialBudget=Root,Kind=2304,Title="Договор 44",Country=188,Other=11,Manager=12,Currency=183},
                    new(){Id=57,Kind=2304,Title="Договор 57",Country=188,Other=11,Manager=19,Currency=183,ByApplication=true,Bank=19},
                    new(){Id=60,Kind=2304,Title="Договор 60",Country=188,Other=11,Manager=19,Currency=183}],
                "basis" when f.Manager is 74 or 550 or 176=>[new(){Id=45,Kind=2283,Title="Счёт 45",Country=188,Other=11,Manager=12,Currency=183,Amount=120},
                    new(){Id=46,Kind=2078,Title="Акт 46",Country=188,Other=11,Manager=12,Currency=183,Amount=60,CuratorSigned=false},
                    new(){Id=58,Kind=2324,Title="Приложение 58",Other=11,Manager=19,AgreementId=57,Bank=18},
                    new(){Id=47,Kind=2145,Title="Накладная 47",Country=188,Other=11,Manager=12,
                        Currency=Failure=="currency"?184:183,MissingBody=Failure=="denied",Amount=180},
                    new(){Id=48,Kind=2070,Title="Фактура 48",Country=188,Other=11,Manager=12,Currency=183,Amount=240}],
                "invoice" when f.Manager==48=>[new(){Id=46,Kind=2078},new(){Id=47,Kind=2145}],
                "breakdown" when f.Manager==46=>[new(){Id=1,Amount=60,Fraction=10}],
                "breakdown" when f.Manager==47=>[new(){Id=1,Amount=180,Fraction=30}],
                "vat"=>[new(){Id=1,Title="20 %",Fraction=.2m},new(){Id=2,Title="0 %",Fraction=0},new(){Id=3,Title="Без НДС"}],
                "budget" when f.BudgetRoot!=null && Root!=f.BudgetRoot=>[],
                "budget" when OfferBudget=>[new(){Id=1,Title="Поставка"},new(){Id=3,Title="Смежная статья"}],
                "budget" when id==2=>[new(){Id=2,Title="Таможенное оформление"}],
                "budget"=>[new(){Id=1,Title="Поставка"}],
                _=>[]
            };
            if(NotGovernment && f.Source=="person" && f.Government)rows=rows.Where(x=>x.Id!=12).ToArray();
            if(Extra && f.Source=="person")
                rows=[..rows,new(){Id=65,Verified=true,Title="Север · 5200",Name="Север",Country=188,Inn="5200",Kpp="05"},
                    new(){Id=66,Verified=true,Title="Север · 5201",Name="Север",Country=188,Inn="5201",Kpp="06"}];
            if(Chain && f.Source=="account")
                rows=[..rows,new(){Id=26,Bank=22,Country=188,Manager=12,Currency=183,Title="Второй банк",Number="RU0401"},
                    new(){Id=27,Bank=22,Country=188,Manager=12,Currency=183,Title="Просроченный",Number="RU0402"},
                    new(){Id=28,Bank=26,Country=185,Manager=12,Currency=183,Title="Другое звено",Number="0012"},
                    new(){Id=29,Bank=22,Country=188,Manager=26,Currency=183,Title="Другой корреспондент",Number="0013"},
                    new(){Id=30,Bank=26,Country=185,Manager=54,Currency=184,Title="Валютный",Number="0014"},
                    new(){Id=31,Bank=22,Country=188,Manager=26,Currency=184,Title="Валютный корреспондент",Number="0015"},
                    new(){Id=32,Bank=21,Country=185,Manager=54,Currency=184,Title="Другой валютный",Number="0016"},
                    new(){Id=33,Bank=27,Country=188,Manager=12,Currency=183,Title="Без к/с",Number="0017"},
                    new(){Id=34,Bank=28,Country=188,Manager=12,Currency=183,Title="Без обязательного к/с",Number="0018"}];
            if(Chain && f.Source=="bank")
                rows=[..rows,new(){Id=27,Country=188,Name="Без к/с",Title="Без к/с",Bic="017"},
                    new(){Id=28,Country=188,Name="Исключение",Title="Исключение",Bic="018"}];
            if((Extra || Chain) && f.Source=="bank")
                rows=[..rows,new(){Id=22,Country=188,Title="Второй банк",Name="Второй банк",Bic="009",Clearing="008",Swift="THIRD"},
                    new(){Id=26,Country=185,Title="Второй иностранный",Name="Второй иностранный",Bic="010",Swift="FOURTH"}];
            if(f.Source=="account" && Moved>0)
                rows=rows.Where(x=>Moved==1?x.Id is not (13 or 14 or 16):x.Id is not (15 or 23)).ToArray();
            return rows.Where(x=>(id==null || x.Id==id)
                && (f.Source!="account" || ((f.Other==null || f.Other==x.Bank) && (f.Manager==null || f.Manager==x.Manager)
                    && f.Currency==x.Currency && (!f.Intermediary || x.Manager is 21 or 26) && !(Expired && x.Id==13) && !(x.Id==27 && f.Day>new DateOnly(2025,12,31)) &&
                    !(x.Id is 15 or 23 && f.Day==new DateOnly(2026,1,3)) &&
                    !(x.Id is 14 or 16 && f.Day==new DateOnly(2026,1,4))))
                && (f.Source is not ("bank" or "account") || f.BankArea==0 || (x.Country==188)==(f.BankArea==1))
                && new[]{x.Title,x.Inn,x.Bic,x.Swift,x.Clearing,x.Number}.Any(text=>text?.Contains(search,StringComparison.OrdinalIgnoreCase)==true)).ToArray();
        }
    }
}
