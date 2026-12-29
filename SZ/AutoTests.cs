using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Kesco.App.Web.Docs.SZ;
using Xunit;

namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Автозаполнение через штатное открытие и расчёт платежа.</summary>
public class AutoTests
{
    private sealed class Directory:ISzDirectory
    {
        public decimal? Payment;
        public decimal Advance;
        public int? AdvanceOwner;
        public int Flows;
        public bool Calendar=true;
        public int Reads;
        public bool ReturnRate=true;
        public int? Prior;
        public bool Foreign;
        public Task<int?> Previous(int payer,int id,DateOnly day,CancellationToken ct)=>throw new NotSupportedException();
        public Task<bool> MayCreate(int recipient,CancellationToken ct)=>throw new NotSupportedException();
        public Task<PaymentSchedule?> ScheduleAsync(int contract,int kind,CancellationToken ct)
        {
            Assert.Equal(44,contract);
            Assert.Equal(2304,kind);
            return Task.FromResult<PaymentSchedule?>(new(199,399,120,"@Месяц @год. @Заказчик — @исполнитель"));
        }
        public Task<Choice[]> Find(SzFilter f,string search,int? id,CancellationToken ct)
        {
            if(f.Source=="cash-flow")Flows++;
            if(f.Source=="advances")AdvanceOwner=f.Other;
            Choice[] rows=f.Source switch
            {
                "working"=>[new(){Id=Calendar?1:0}],
                "advances"=>[new(){Id=91,Kind=2066,Currency=183,Amount=Advance}],
                "cash-flow"=>[new(){Id=51,Kind=2283,Currency=183,Amount=100},
                    new(){Id=52,Kind=2078,Currency=183,Amount=100},
                    new(){Id=51,Other=52,Kind=2283,Special=1},
                    new(){Id=80,Other=51,Kind=2066,Amount=Payment,Currency=183},
                    new(){Id=80,Other=52,Kind=2066,Amount=Payment,Currency=183}],
                "basis"=>[new(){Id=44,Kind=2304,Currency=Foreign?184:183,Manager=12,Other=11,Country=188,Amount=15000,Stamp=new(2025,12,15)}],
                "prior" when Prior!=null=>[new(){Id=Prior.Value}],
                "person"=>[new(){Id=id!.Value,Name=id==11?"Заказчик $1":"Исполнитель",Verified=true}],
                "contract-lines"=>[new(){Id=101,Amount=60,Fraction=.2m},new(){Id=102,Amount=60,Fraction=.2m}],
                "vat"=>[new(){Id=7,Fraction=.2m}],
                "rate" when ReturnRate=>[new(){Id=184,Fraction=f.Day.Day==1?89:90,
                    Amount=f.Principal==10000?900000.49m:f.Principal*(f.Day.Day==1?89:90)}],
                _=>[]
            };
            if(f.Source=="working")Reads++;
            return Task.FromResult(rows);
        }
    }

    /// <summary>Один платёж у двух оснований, аванс, двойная ссылка на тот же счёт и недоступные суммы.</summary>
    [Fact]
    public async Task Reconcile()
    {
        var definition=SzDefinitions.DomesticForm();
        var links=new DocumentLinks(0,[],definition.Bases).Set(63,new BasisChoice(44,2304))
            .Set(74,new BasisChoice(51,2283),new BasisChoice(52,2078));
        var input=new Domestic {Amount=70,Currency=183,Payer=11,Recipient=12};
        var source=new Directory {Advance=10,Payment=20};
        Task<string[]> Run(Domestic value)=>BasisBalance.CompareAsync(value,links,new(2026,1,1),source,default);
        Assert.Empty(await Run(input));
        Assert.Equal(2,source.Flows);
        source.Advance=0;
        Assert.Contains("10",Assert.Single(await Run(input)));
        source.Payment=30;
        Assert.Empty(await Run(input));
        source.Payment=40;
        Assert.Contains("превышает",Assert.Single(await Run(input)));
        source.Payment=null;
        await Assert.ThrowsAsync<DocumentRuleException>(()=>Run(input));
        source.Payment=20;
        await Assert.ThrowsAsync<DocumentRuleException>(()=>Run(input with {Currency=184}));
    }

    /// <summary>Поручение текущей СЗ не может вторично попасть в аванс договора.</summary>
    [Fact]
    public async Task AdvanceExcludesCurrent()
    {
        var definition=SzDefinitions.DomesticForm();
        var links=new DocumentLinks(31,[],definition.Bases).Set(63,new BasisChoice(44,2304))
            .Set(74,new BasisChoice(51,2283),new BasisChoice(52,2078));
        var source=new Directory {Advance=10,Payment=20};
        await BasisBalance.CompareAsync(new Domestic {Amount=70,Currency=183,Payer=11,Recipient=12},
            links,new(2026,1,1),source,default);
        Assert.Equal(31,source.AdvanceOwner);
        Assert.Contains("@Other",Clayzor.Lib.Entities.SQLQueries.SzAdvances);
    }

    /// <summary>Режимы 0, 1, 2, единственная надбавка и точность конвертации целой суммы.</summary>
    [Fact]
    public async Task Rates()
    {
        var directory=new Directory();
        var day=new DateOnly(2026,1,2);
        foreach(var (mode,total) in new[]{(0,9000m),(1,8900m),(2,9112.34m)})
        foreach(var percent in new[]{0,2})
        {
            var result=await SzRules.ConvertAsync(100,184,mode,mode==2?91.1234m:percent,day,directory,default);
            Assert.Equal(mode==2?total:total*(1+percent/100m),result.Total);
            Assert.Equal(mode==1?day.AddDays(-1):day,result.Day);
        }
        Assert.Equal(900000.49m,(await SzRules.ConvertAsync(10000,184,0,0,day,directory,default)).Total);
        directory.ReturnRate=false;
        await Assert.ThrowsAsync<DocumentRuleException>(()=>SzRules.ConvertAsync(100,184,1,null,day,directory,default));
        Assert.Equal(100,(await SzRules.ConvertAsync(100,183,0,3,day,directory,default)).Total);
    }

    /// <summary>Код дня получения определяет год услуги, код оплаты — последний день целевого месяца.</summary>
    [Fact]
    public async Task Schedule()
    {
        var plan=new PaymentSchedule(199,399,120,"@месяц @год");
        Assert.Equal(new DateOnly(2024,1,1),plan.Month(new(2023,12,30)));
        Assert.Equal(new DateOnly(2023,12,1),(plan with {Receipt=399}).Month(new(2024,1,2)));
        Assert.Equal(new DateOnly(2024,2,1),(plan with {Receipt=399}).Month(new(2024,2,29)));
        Assert.Equal(new DateOnly(2024,3,1),(plan with {Receipt=211,Payment=212}).Month(new(2024,2,18)));
        Assert.Throws<DocumentRuleException>(()=>(plan with {Receipt=232}).Month(new(2024,2,1)));
        var directory=new Directory();
        var month=new DateOnly(2024,1,1);
        var agreement=new Choice {Starts=new(2024,1,1),Ends=new(2024,1,31)};
        Assert.Equal(new DateOnly(2024,2,28),await plan.DueAsync(month,month,agreement,directory,default));
        Assert.Equal(new DateOnly(2025,1,1),await plan.DueAsync(month,new(2025,1,1),agreement,directory,default));
        await Assert.ThrowsAsync<DocumentRuleException>(()=>plan.DueAsync(month,month,new(){Ends=new(2024,1,30)},directory,default));
        directory.Calendar=false;
        directory.Reads=0;
        await Assert.ThrowsAsync<DocumentRuleException>(()=>plan.DueAsync(month,month,agreement,directory,default));
        Assert.Equal(31,directory.Reads);
    }

    /// <summary>Две договорные строки по 60, общая плата 120. Условная база договора равна 15000.</summary>
    [Fact]
    public async Task Automatic()
    {
        var definition=SzDefinitions.DomesticForm();
        var store=SzTests.Store(definition);
        var directory=new Directory();
        var reader=new Reader<Domestic>(definition,store,new Vacation.VacationFixture(),directory,new(),null!);
        var uri=new Uri("http://localhost/sz1.aspx?Auto=1&DocId=44&ContractId=44&FieldId=63");
        var page=await reader.Open(new DocumentEntry(0,false),Prefill.Parse(uri).Input,uri,default);
        var input=page.Session.Input;
        Assert.Equal(63,Assert.Single(input.Links.Items).FieldId);
        Assert.Equal((11,12,120m),(input.Body.Payer,input.Body.Recipient,input.Body.Amount));
        Assert.Equal(new DateOnly(2026,2,27),input.Body.Due);
        Assert.Equal("январь 2026. Заказчик $1 — Исполнитель",input.Header.Description);
        Assert.Equal([60m,60m],input.Sections.Get<Allocation>("vat").Rows.Select(x=>x.Data.Amount));
        Assert.Equal(20,input.Sections.Get<Allocation>("vat").Rows.Sum(x=>x.Data.Tax));
        Assert.Null(input.Body.Vat);
        Assert.Equal((0,0),(store.DocumentRequests,store.NumberCalls));
        var ambiguous=Settlement.ContractVat([new(){Amount=70,Fraction=.2m},new(){Amount=70,Fraction=.2m}],[new(){Id=7,Fraction=.2m}],120);
        Assert.Empty(ambiguous);
    }

    /// <summary>У валютной оплаты предыдущая записка не вправе изменить исходный тип, сумму и описание графика.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForeignHistory(bool hidden)
    {
        var definition=SzDefinitions.CurrencyTransferForm();
        var store=SzTests.Store(definition);
        var budget=SzRules.Section("budget",31,[new(Guid.NewGuid(),31,"budget",7,1,new(1,70)),new(Guid.NewGuid(),31,"budget",8,1,new(2,50))]);
        store.Seed(31,new CurrencyTransfer{Payer=11,Recipient=12,Amount=120,Currency=184,PaymentCurrency=184},
            description:"Чужой текст",initial:new(budget),links:new(31,[new(1,175,44,2304,31,0,0,default,101)],definition.Bases));
        if(hidden)store.HiddenId=31;
        var directory=new Directory {Foreign=true,Prior=31};
        var reader=new Reader<CurrencyTransfer>(definition,store,new Vacation.VacationFixture(),directory,new(),null!);
        var uri=new Uri("http://localhost/sz3.aspx?Auto=1&DocId=44&ContractId=44&FieldId=175");
        var page=await reader.Open(new DocumentEntry(0,false),Prefill.Parse(uri).Input,uri,default);
        var input=page.Session.Input;
        Assert.Equal((184,184,120m),(input.Body.Currency,input.Body.PaymentCurrency,input.Body.Amount));
        Assert.Equal(hidden?0:2,input.Sections.Get<Allocation>("budget").Rows.Length);
        Assert.Equal("январь 2026. Заказчик $1 — Исполнитель",input.Header.Description);
        Assert.Equal(0,store.DocumentRequests);
    }
}
