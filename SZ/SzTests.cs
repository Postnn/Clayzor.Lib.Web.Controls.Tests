using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Xunit;
namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Отдельные снимки структуры справочника без данных документов.</summary>
public class SzTests
{
    internal static DocumentTypeInfo Meta(int code) => new(code,code switch
    {
        2294=>"Служебная записка на рублёвую оплату",
        2295=>"Служебная записка на валютную оплату",
        2327=>"Служебная записка на рублевую оплату нерезиденту",
        2328=>"Служебная записка на оплату налогов",
        2329=>"Служебная записка на оплату налогов с ФОТ",
        _=>throw new ArgumentOutOfRangeException(nameof(code))
    },NumberMode.Automatic,10,false,false,true,false,0,null,code switch
    {
        2294=>[
            new(60,2294,"КодЛица3",32,true,-1,Multiple:false),
            new(61,2294,"КодЛица4",32,true,-1,Multiple:false),
            new(62,2294,"КодСклада1",34,true,-1,Multiple:false),
            new(63,2294,"",21,false,-1,Multiple:false),
            new(64,2294,"Int1",10,false,-1,Multiple:false),
            new(67,2294,"Дата2",5,true,-1,Multiple:false),
            new(68,2294,"Money1",8,false,2,Multiple:false),
            new(69,2294,"КодРесурса1",10,true,-1,Multiple:false),
            new(70,2294,"Int2",10,false,-1,Multiple:false),
            new(71,2294,"Money2",8,false,-1,Multiple:false),
            new(72,2294,"Text300_1",1,true,-1,Multiple:false),
            new(74,2294,"",21,false,-1,Multiple:true),
            new(676,2294,"",21,false,-1,Multiple:false),
            new(1440,2294,"КодДокумента",64,false,-1,Multiple:true),
            new(1471,2294,"КодДокумента",67,false,-1,Multiple:true),
            new(1765,2294,"КодЛица1",32,false,-1,Multiple:false),
            new(1766,2294,"КодЛица2",32,false,-1,Multiple:false),
            new(1823,2294,"КодЗаявки",40,false,-1,Multiple:false),
        ],
        2327=>[
            new(536,2327,"Дата2",5,true,-1,Multiple:false),
            new(537,2327,"Money1",8,true,2,Multiple:false),
            new(538,2327,"КодРесурса1",10,true,-1,Multiple:false),
            new(539,2327,"Int2",10,false,-1,Multiple:false),
            new(540,2327,"Money2",8,false,-1,Multiple:false),
            new(541,2327,"КодЛица3",32,true,-1,Multiple:false),
            new(542,2327,"КодЛица4",32,true,-1,Multiple:false),
            new(544,2327,"КодСклада1",34,true,-1,Multiple:false),
            new(546,2327,"КодСклада2",34,false,-1,Multiple:false),
            new(547,2327,"Text300_1",1,true,-1,Multiple:false),
            new(548,2327,"Int1",10,false,-1,Multiple:false),
            new(549,2327,"",21,false,-1,Multiple:false),
            new(550,2327,"",21,false,-1,Multiple:true),
            new(551,2327,"",21,false,-1,Multiple:false),
            new(1441,2327,"КодДокумента",64,true,-1,Multiple:true),
            new(1473,2327,"КодДокумента",67,false,-1,Multiple:true),
            new(1767,2327,"КодЛица2",32,false,-1,Multiple:false),
            new(1769,2327,"КодЛица1",32,false,-1,Multiple:false),
            new(1825,2327,"КодЗаявки",40,false,-1,Multiple:false),
        ],
        2295=>[
            new(173,2295,"КодРесурса1",4,true,-1,Multiple:false),
            new(174,2295,"Дата2",5,true,-1,Multiple:false),
            new(175,2295,"",21,false,-1,Multiple:false),
            new(176,2295,"",21,false,-1,Multiple:true),
            new(177,2295,"КодСклада2",34,false,-1,Multiple:false),
            new(178,2295,"КодРесурса2",10,true,-1,Multiple:false),
            new(179,2295,"Text300_1",1,true,-1,Multiple:false),
            new(180,2295,"КодЛица3",32,true,-1,Multiple:false),
            new(181,2295,"КодЛица4",32,true,-1,Multiple:false),
            new(182,2295,"КодСклада1",34,true,-1,Multiple:false),
            new(184,2295,"Money1",8,true,2,Multiple:false),
            new(185,2295,"",21,false,-1,Multiple:false),
            new(186,2295,"",21,false,-1,Multiple:false),
            new(1472,2295,"КодДокумента",67,false,-1,Multiple:true),
            new(1542,2295,"Int6",10,false,-1,Multiple:false),
            new(1768,2295,"КодЛица2",32,false,-1,Multiple:false),
            new(1770,2295,"КодЛица1",32,false,-1,Multiple:false),
            new(1824,2295,"КодЗаявки",40,false,-1,Multiple:false),
        ],
        2328=>[
            new(552,2328,"Дата2",5,true,-1,Multiple:false),
            new(553,2328,"Money1",8,true,2,Multiple:false),
            new(554,2328,"Int1",10,false,-1,Multiple:false),
            new(557,2328,"КодЛица1",32,true,-1,Multiple:false),
            new(558,2328,"КодЛица2",32,true,-1,Multiple:false),
            new(560,2328,"КодСклада1",34,true,-1,Multiple:false),
            new(561,2328,"Text50_1",1,true,-1,Multiple:false),
            new(562,2328,"Text50_2",1,false,-1,Multiple:false),
            new(563,2328,"Text300_1",1,true,-1,Multiple:false),
            new(649,2328,"Text50_3",1,false,-1,Multiple:false),
            new(1478,2328,"КодРесурса1",4,true,-1,Multiple:false),
            new(1519,2328,"Int2",10,true,-1,Multiple:false),
            new(1797,2328,"Text50_11",1,false,-1,Multiple:false),
        ],
        2329=>[
            new(535,2329,"Text1000_1",1,false,-1,Multiple:false),
            new(564,2329,"Дата2",5,true,-1,Multiple:false),
            new(565,2329,"Money1",8,false,2,Multiple:false),
            new(566,2329,"КодЛица1",32,true,-1,Multiple:false),
            new(567,2329,"КодЛица2",32,true,-1,Multiple:false),
            new(569,2329,"КодСклада1",34,true,-1,Multiple:false),
            new(570,2329,"Text300_1",1,true,-1,Multiple:false),
            new(571,2329,"Text50_2",1,true,-1,Multiple:false),
            new(650,2329,"Text50_3",1,false,-1,Multiple:false),
            new(651,2329,"Text50_4",1,false,-1,Multiple:false),
            new(652,2329,"Text50_5",1,false,-1,Multiple:false),
            new(653,2329,"Text50_6",1,false,-1,Multiple:false),
            new(654,2329,"Text50_7",1,false,-1,Multiple:false),
            new(655,2329,"Text50_8",1,false,-1,Multiple:false),
            new(656,2329,"Text50_9",1,false,-1,Multiple:false),
            new(657,2329,"Text50_10",1,false,-1,Multiple:false),
            new(658,2329,"Money2",8,false,-1,Multiple:false),
            new(659,2329,"Money3",8,false,-1,Multiple:false),
            new(660,2329,"Money4",8,false,-1,Multiple:false),
            new(661,2329,"Money5",8,false,-1,Multiple:false),
            new(662,2329,"Money6",8,false,-1,Multiple:false),
            new(663,2329,"Money7",8,false,-1,Multiple:false),
            new(664,2329,"Money8",8,false,-1,Multiple:false),
            new(1477,2329,"КодРесурса1",4,true,-1,Multiple:false),
            new(1520,2329,"Int2",10,true,-1,Multiple:false),
            new(1521,2329,"Money9",8,false,-1,Multiple:false),
            new(1798,2329,"Text50_11",1,false,-1,Multiple:false),
        ],
        _=>throw new ArgumentOutOfRangeException(nameof(code))
    });

    internal static MemoryDocuments<T> Store<T>(DocumentDefinition<T> d) where T:Memo =>
        new(d,Meta(d.Map.Type),()=>new(2026,1,1),id=>new([..d.Sections.Select(k=>SzRules.Section(k,id,[]))])) {ReadSavedValues=true};

    /// <summary>Проверяет обе стороны привязки и повторное чтение всех типов.</summary>
    [Fact]
    public async Task RoundTrip()
    {
        var registry=SzDefinitions.Register();
        Assert.Throws<DocumentRuleException>(()=>registry.Get<Domestic>(2327));
        await Save(2294,new Domestic());
        await Save(2327,new Correspondent { CorrespondentAccount=14 });
        await Save(2295,new CurrencyTransfer { PaymentCurrency=184 });
        await Save(2328,new TaxPayment { TaxKind=1,Kbk="001",Status=1,Oktmo="00123456" });
        await Save(2329,new Contributions { Period="МС.01.2010",Status=1,Oktmo="00123456",Sum1=120,Reg1="001" });

        async Task Save<T>(int code,T body) where T:Memo
        {
            var d=registry.Get<T>(code);
            var store=Store(d);
            var session=new DocumentSession<T>(d,store,await store.ReadAsync(0,default),0,101);
            var value=body with { Amount=120,Payer=11,Recipient=12,Account=13,Purpose="Проверка",Due=new(2026,1,2),Currency=183 };
            var input=session.Input with { Body=value };
            foreach(var key in d.Sections)
                input=input with { Sections=input.Sections.With(input.Sections.Get<Allocation>(key).Add(new(2,120,key=="vat"?20:null))) };
            session.Change(input);
            var result=await session.ExecuteAsync(DocumentIntent.Apply,new Answers());
            Assert.True(result.Outcome==DocumentOutcome.Accepted,$"{code} {result.Message}");
            var fresh=await store.ReadAsync(result.Id,default);
            Assert.Equal(value,d.Bind(fresh).Read(fresh.Values));
            Assert.True(fresh.Content.Sections.Matches(session.Input.Sections));
            Assert.Equal((1,1),(store.CoreWrites,store.NumberCalls));
        }
    }

    /// <summary>Удаление бюджета с совпадающим ключом не затрагивает НДС. Отказ второго набора откатывает первый.</summary>
    [Theory]
    [InlineData("vat",false)]
    [InlineData("budget",false)]
    [InlineData("budget",true)]
    public async Task TwinKeys(string key,bool reject)
    {
        var d=SzDefinitions.DomesticForm();
        var store=Store(d);
        DocumentSection<Allocation> Rows(string k)=>SzRules.Section(k,31,[new(Guid.NewGuid(),31,k,7,10,new(1,120,k=="vat"?20:null))]);
        var old=store.Seed(31,new Domestic { Payer=1,Recipient=2,Currency=183,Account=3,Due=new(2026,1,2),Amount=120,Purpose="А" },initial:new(Rows("vat"),Rows("budget")));
        var s=new DocumentSession<Domestic>(d,store,old,31,101);
        var selected=s.Input.Sections.Get<Allocation>(key);
        var sets=s.Input.Sections.With(selected.Remove(selected.Rows.Single().LocalId));
        if(reject)
        {
            var vat=sets.Get<Allocation>("vat");
            sets=sets.With(vat.Update(vat.Rows.Single().LocalId,new(2,120,0)));
            store.FailSection="budget";
        }
        s.Change(s.Input with { Sections=sets,Header=reject?s.Input.Header with {Description="Новая"}:s.Input.Header });
        var result=await s.ExecuteAsync(DocumentIntent.Apply,new Answers());
        var current=await store.ReadAsync(31,default);
        Assert.Equal(!reject,result.Outcome==DocumentOutcome.Accepted);
        if(reject)
        {
            Assert.Contains("Отказ второй секции",result.Message);
            Assert.Equal((1,0,0),(store.DocumentRequests,store.CoreWrites,store.SectionWrites));
            Assert.True(old.SameVersion(current));
        }
        else
        {
            Assert.Empty(current.Content.Sections.Get<Allocation>(key).Rows);
            var other=key=="vat"?"budget":"vat";
            Assert.True(old.Content.Sections.Get<Allocation>(other).Matches(current.Content.Sections.Get<Allocation>(other)));
        }
    }

    /// <summary>Границы периода и нулевая часть поручения.</summary>
    [Theory]
    [InlineData(2010,"2173564")]
    [InlineData(2011,"2356")]
    [InlineData(2012,"236")]
    [InlineData(2014,"26")]
    [InlineData(2017,"21764")]
    public void Periods(int year,string order)
    {
        var lines=SzRules.Lines(new Contributions {Period=$"ГД.00.{year}"}).ToList();
        Assert.Equal(order,string.Concat(lines.Select(x=>x.Number)));
        if(year==2010) Assert.Equal(0,lines.Single(x=>x.Number==1).Part);
        if(year==2017) Assert.Equal(11,lines.Single(x=>x.Number==7).Part);
        Assert.Throws<DocumentRuleException>(()=>SzRules.Period("КВ.05.2024"));
        Assert.Throws<DocumentRuleException>(()=>SzRules.Period("ДК.37.2024"));
    }

    /// <summary>Два разных источника маршрута, порог месяца и процент.</summary>
    [Fact]
    public void Money()
    {
        Assert.Equal(2295,SzRules.Route(184,2));
        Assert.Equal(2327,SzRules.AutoRoute(184,2));
        Assert.Throws<DocumentRuleException>(()=>SzRules.Route(183,0));
        Assert.Equal(20,SzRules.Included(120,.2m));
        Assert.Null(SzRules.Included(120,null));
        Assert.Equal(0,SzRules.Included(120,0));
        Assert.Equal(1020,SzRules.Rubles(100,184,1,2,new(2024,3,1),d=>d.Day==29?10:null));
    }

    /// <summary>Предшествующий рабочий день перед концом целевого месяца.</summary>
    [Theory]
    [InlineData(2024,199,"2023-12-30")]
    [InlineData(2024,299,"2024-01-30")]
    [InlineData(2024,399,"2024-02-28")]
    [InlineData(2023,399,"2023-02-27")]
    public void PriorDay(int year,int code,string expected)
    {
        Assert.Equal(DateOnly.ParseExact(expected,"yyyy-MM-dd"),SzRules.PaymentDay(new(year,1,1),code,_=>true));
        Assert.Throws<DocumentRuleException>(()=>SzRules.PaymentDay(new(year,1,1),code,_=>false));
    }
}
