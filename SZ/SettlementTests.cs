using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Xunit;

namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Сценарии коммерческих форм и предметные запреты, независимые от Razor.</summary>
public class SettlementTests
{
    /// <summary>Сортировка из SQL по числу и PK, перенос с одновременной правкой обоих значений.</summary>
    [Theory]
    [InlineData("vat")]
    [InlineData("budget")]
    public void NumericOrder(string key)
    {
        var physical=new[]{(Position:10,Id:7),(Position:2,Id:9),(Position:2,Id:8)};
        var rows=physical.OrderBy(x=>x.Position).ThenBy(x=>x.Id)
            .Select(x=>new DocumentRow<Allocation>(Guid.NewGuid(),31,key,x.Id,10,new(x.Id,40)));
        var section=SzRules.Section(key,31,rows);
        Assert.Equal([8,9,7],section.Rows.Select(x=>x.Id!.Value));
        var remove=section.Remove(section.Rows[0].LocalId);
        Assert.Single(remove.Plan());
        var changed=section.MoveAfter(section.Rows[1].LocalId,Guid.Empty)
            .Update(section.Rows[0].LocalId,new(8,50)).Update(section.Rows[1].LocalId,new(9,30));
        var plan=changed.Plan();
        Assert.Equal([9,8,7],plan.Select(x=>x.After!.Id!.Value));
        Assert.Equal([0,1,2],plan.Select(x=>x.Index!.Value));
        Assert.True(changed.Modified);
        var undo=changed.MoveAfter(section.Rows[0].LocalId,Guid.Empty);
        Assert.Equal(2,undo.Plan().Length);
        var read=section.RestoreInput(changed.SaveInput());
        Assert.Equal([9,8,7],Assert.IsType<DocumentSection<Allocation>>(read).Rows.Select(x=>x.Id!.Value));
        var replacement=section.Remove(section.Rows[0].LocalId).Add(new(8,40));
        Assert.Throws<DocumentRuleException>(()=>replacement.Update(section.Rows[0].LocalId,new(8,80)));
    }

    /// <summary>Денежный порог и обратный платёж.</summary>
    [Fact]
    public void TransferDirection()
    {
        Choice Row(int id,decimal amount,bool reverse=false)=>new(){Id=id,Amount=amount,Manager=2,
            Bank=reverse?2:1,Other=reverse?1:2,Fraction=1};
        Assert.Equal(0,Settlement.Balance(100,2,[Row(1,99.9m)]));
        Assert.Equal(-.11m,Settlement.Balance(100,2,[Row(1,100.11m)]));
        Assert.Equal(10,Settlement.Balance(100,2,[Row(1,100),Row(1,100),Row(2,10,true)]));
        Assert.Throws<DocumentRuleException>(()=>Settlement.Balance(100,2,[new Choice {Id=5,Manager=2,Other=2}]));
        Assert.Throws<DocumentRuleException>(()=>Settlement.Balance(100,2,[new Choice {Id=6,Manager=2}]));
        var filter=new SzFilter("linked",new(2026,1,1),Currency:184,Other:2294,Kind:2066);
        var facts=filter.WithConversion(new Domestic {Mode=2,Rate=91});
        Assert.Equal(2,facts.Conversion);
        Assert.Equal(91,facts.FixedRate);
        Assert.Equal(0,Settlement.Balance(100,2,[new(){Id=8,Manager=2,Bank=1,Other=2,Fraction=facts.FixedRate,Amount=9100}]));
        Assert.Null(filter.WithConversion(new Correspondent {Mode=1,Rate=3}).FixedRate);
    }

    /// <summary>Валютный текст не содержит НДС и специальных номеров. Предупреждение не блокирует допустимую длину.</summary>
    [Fact]
    public async Task ForeignPurpose()
    {
        Choice Ref(int type)=>new(){Kind=type,Number=$"X{type}",Id=type,Stamp=new(2026,1,2),Special=type==2303?1:0};
        var text=Settlement.Purpose([Ref(2284),Ref(2324),Ref(2111),Ref(2304),Ref(2372),Ref(2303)],true,20);
        Assert.Contains("invoice No. X2284 dated 02.01.2026",text);
        Assert.Contains("enclosure No. X2324",text);
        Assert.Contains("agreement No. X2111",text);
        Assert.Contains("service agreement No. X2304",text);
        Assert.DoesNotContain("2372",text);
        Assert.DoesNotContain("2303",text);
        Assert.DoesNotContain("НДС",text);
        var d=SzDefinitions.CurrencyTransferForm();
        var input=(await SzTests.Store(d).ReadAsync(0,default)).Content;
        foreach(var length in new[]{210,211})
        foreach(var letter in new[]{'Ё','ё'})
        {
            var values=d.Check!(input with {Body=new CurrencyTransfer {Purpose=new string(letter,length)}}).Where(x=>x.Path=="Purpose").ToList();
            Assert.Contains(values,x=>!x.Blocks);
            Assert.Equal(length>210,values.Any(x=>x.Blocks));
        }
    }

    /// <summary>Проверки реестра до запроса карточки.</summary>
    [Fact]
    public void Registry()
    {
        var registry=SzDefinitions.Register();
        Assert.Throws<DocumentRuleException>(()=>registry.Add(SzDefinitions.DomesticForm()));
        Assert.Throws<DocumentRuleException>(()=>registry.Get<Domestic>(999));
        Assert.Throws<DocumentRuleException>(()=>registry.Get<Correspondent>(2294));
        Assert.Contains(2304,registry.Get<Domestic>(2294).Bases.Single(x=>x.FieldId==63).AllowedTypes);
        Assert.DoesNotContain(74,registry.Get<TaxPayment>(2328).Bases.Select(x=>x.FieldId));
    }

    /// <summary>Основание меняет только собственную сумму и строку, повтор и несовместимая валюта безопасны.</summary>
    [Fact]
    public async Task Gross()
    {
        var d=SzDefinitions.DomesticForm();
        var input=(await SzTests.Store(d).ReadAsync(0,default)).Content;
        var rows=input.Sections.Get<Allocation>("vat").Add(new(7,50,8.33m));
        input=input with {Body=AccessTests.Body with {Amount=50,Vat=7},Sections=input.Sections.With(rows).With(input.Sections.Get<Allocation>("budget").Add(new(3,50)))};
        var bill=new Choice {Id=5,Kind=2283,Currency=183,Manager=2,Other=1,Amount=120};
        Allocation[] lines=[new(7,120,20)];
        var (data,effect)=Settlement.Add(input,74,bill,lines);
        Assert.Equal(170,data.Body.Amount);
        Assert.Equal(170,data.Sections.Get<Allocation>("budget").Rows.Single().Data.Amount);
        Assert.Equal(2,data.Sections.Get<Allocation>("vat").Rows.Length);
        Assert.Same(data,Settlement.Add(data,74,bill,lines).Data);
        Assert.Throws<DocumentRuleException>(()=>Settlement.Add(data,74,new Choice {Id=6,Kind=2283,Currency=184,Manager=2,Other=1},lines));
        var back=Settlement.Remove(data,74,effect!);
        Assert.Equal(50,back.Body.Amount);
        Assert.Equal(50,back.Sections.Get<Allocation>("budget").Rows.Single().Data.Amount);
        Assert.Equal(rows.Rows.Single(),back.Sections.Get<Allocation>("vat").Rows.Single());
        Assert.Equal(input.Body,back.Body);
        Assert.Empty(back.Links.Items);
    }

    /// <summary>Границы рабочего дня, порог паспорта и исключённый конец ставки.</summary>
    [Fact]
    public void Thresholds()
    {
        var day=new DateOnly(2024,3,12);
        foreach(var finished in new[]{true,false})
        foreach(var minute in new[]{-1,0,1})
        {
            var now=day.ToDateTime(new(18,0)).AddMinutes(minute);
            Assert.Equal(!finished && minute>=0,Settlement.Warnings(day,day,now,finished,true).Any());
            Assert.Equal((!finished && minute>=0?1:0)+2,Settlement.Warnings(day.AddDays(1),day,now,finished,false).Count());
        }
        foreach(var project in new[]{true,false})
        foreach(var amount in new[]{50000m,50000.01m})
        {
            Assert.Equal(amount>50000,Settlement.Passport(188,185,project,amount,90,90));
            Assert.Equal(amount>50000 && project,Settlement.Passport(185,188,project,amount,90,90));
        }
        Assert.Throws<DocumentRuleException>(()=>Settlement.Passport(188,185,true,1,1,0));
        var act=new Choice {Kind=2078,Stamp=new(2024,3,5)};
        foreach(var available in new[]{false,true,false})
        {
            var effective=Settlement.VatDate(day.AddDays(-2),day,available?[act]:[]);
            Assert.Equal(available?5:12,effective.Day);
            Assert.Equal(available,effective>=day.AddDays(-7) && effective<day);
        }
    }

    /// <summary>Ограничение типа не отменяет запрет ядра и не допускает неподтверждённое основание.</summary>
    [Theory]
    [InlineData(true,true)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(false,false)]
    public async Task Denied(bool core,bool domain)
    {
        var d=SzDefinitions.DomesticForm();
        var store=SzTests.Store(d);
        store.Permit=core;
        var source=store.Seed(31,AccessTests.Body with {Amount=domain?120:null});
        var s=new DocumentSession<Domestic>(d,store,source,31,101);
        // Доступность команды определяется полномочиями. Валидатор полей срабатывает на команду.
        Assert.Equal(core,s.Signature(SignatureKind.Ordinary).Allowed);
        var result=await s.ExecuteAsync(DocumentIntent.Sign,new Answers());
        Assert.Equal(core && domain,result.Succeeded);
        if(core && !domain)Assert.Contains(s.Issues,x=>x.Path=="Amount" && x.Blocks);
        Assert.Equal(core && domain?1:0,store.SignatureRequests);
        Assert.Equal(0,store.DocumentRequests);
    }

    /// <summary>Границы определяются годом периода, видимость кодов — датой шапки.</summary>
    [Fact]
    public void GenerationsAndCodes()
    {
        var profile=new Generations(2011,2012,2014,2017);
        foreach(var year in new[]{2010,2011,2012,2013,2014,2015,2016,2017,2018})
        {
            var expected=year switch {2010=>"2173564",2011=>"2356",2012 or 2013=>"236",2014 or 2015 or 2016=>"26",_=>"21764"};
            var fund=new Contributions { Period=$"ГД.00.{year}" };
            Assert.Equal(expected,string.Concat(SzRules.Lines(fund,profile:profile).Select(x=>x.Number)));
            foreach(Fiscal model in new Fiscal[]{fund,new TaxPayment {Period=fund.Period}})
            {
                foreach(var y in new[]{2013,2014,2015})
                {
                    Assert.Equal((y<=2014,y>=2014),SzRules.Territories(model,new(y,1,1),new(2016,1,1)));
                    Assert.Equal((y<=2014,y>=2014),SzRules.Territories(model,default,new(y,1,1)));
                    Assert.Equal((true,true),SzRules.Territories(model with {Okato="01",Oktmo="00123456"},new(y,1,1),default));
                }
            }
        }
        var invalid=profile with {Date14=2011};
        Assert.Throws<DocumentRuleException>(()=>invalid.Visible(2014));
        Assert.All(SzRules.Lines(new(),profile:invalid),x=>Assert.Equal(-1,x.Part));
    }

    /// <summary>Скрытая сумма не становится допустимой лишь от перехода на более ранний период.</summary>
    [Fact]
    public void ArchivedContributions()
    {
        var before=new Contributions {Period="МС.01.2017",Sum3=17,Sum5=23,Reg3="003",Reg5="005",Amount=40};
        Assert.Empty(SzRules.Payable(before,Generations.Legacy));
        var after=before with {Period="МС.01.2010"};
        var changed=SzRules.Incompatible(before,after,Generations.Legacy);
        Assert.Equal([3,5],changed.Select(x=>x.Number));
        Assert.Equal(["003","005"],changed.Select(x=>x.Registration));
        Assert.Equal(40,changed.Sum(x=>x.Amount));
        Assert.Equal([2,6],SzRules.Incompatible(after with {Sum3=null,Sum5=null,Reg3="",Reg5="",Sum2=4,Sum6=6},before,Generations.Legacy)
            .Select(x=>x.Number));
    }

    /// <summary>Поручение недопустимо даже по исправной строке, когда соседняя сумма или регномер не подтверждены.</summary>
    [Fact]
    public void InvalidSibling()
    {
        var fund=new Contributions {Period="МС.01.2017",Sum1=120,Reg1="001",Sum2=-20,Reg2="002",Amount=100};
        foreach(var value in new[]{fund,fund with {Sum1=10.125m,Sum2=9.875m,Amount=20},
            fund with {Sum1=10,Sum2=10,Reg2="",Amount=20},fund with {Sum1=100,Sum2=0}})
            Assert.Empty(SzRules.Payable(value,Generations.Legacy));
    }

    /// <summary>Закрытые для ввода поля должны помещаться в ограничения назначения и КБК.</summary>
    [Fact]
    public void StpLengths()
    {
        Assert.Null(SinglePayment.From("2020","12","13","123",new string('А',211)));
        Assert.Null(SinglePayment.From("2020","12","13",new string('1',51),"Платёж"));
        Assert.NotNull(SinglePayment.From("2020","12","13",new string('1',50),new string('А',210)));
    }

    /// <summary>Для архивной записи с прежними реквизитами допускается только сохранение исходной группы ЕНП.</summary>
    [Fact]
    public async Task EarlierPayment()
    {
        var definition=SzDefinitions.TaxPaymentForm(new(2026,12,123,"Новое","Новое"));
        var model=SzTests.Store(definition);
        var old=new TaxPayment {TaxKind=100,Recipient=12,Account=13,Payer=11,Amount=150,Due=new(2026,1,2),
            Kbk="Прежний код",Purpose="Прежнее назначение",Status=1,Currency=183};
        var source=model.Seed(31,old);
        var s=new DocumentSession<TaxPayment>(definition,model,source,31,101);
        s.Change(s.Input with {Body=old with {Amount=151}});
        var result=await s.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.True(result.Succeeded,result.Message);
        var fresh=await model.ReadAsync(31,default);
        Assert.Equal(old with {Amount=151},fresh.Content.Body);
        s.Change(s.Input with {Body=old with {Amount=151,Account=123}});
        Assert.False((await s.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal(1,model.DocumentRequests);
        var blank=new DocumentSession<TaxPayment>(definition,model,await model.ReadAsync(0,default),0,101);
        blank.Change(blank.Input with {Body=old});
        Assert.False((await blank.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal(1,model.DocumentRequests);
    }

    /// <summary>Обычный вид «Другой» с тем же или другим получателем не определяется по пустым кодам.</summary>
    [Fact]
    public async Task OtherIsNotSingle()
    {
        var settings=new SinglePayment(DateTime.Today.Year,12,123,"ЕНП","Правильное назначение");
        var d=SzDefinitions.TaxPaymentForm(settings);
        var archive=SzTests.Store(d);
        var tax=new TaxPayment {TaxKind=100,Recipient=19,Account=18,Payer=11,Amount=150,Due=new(2026,1,2),
            Kbk="Назначение",Purpose="Местный налог",Status=1,Currency=183};
        var source=archive.Seed(31,tax);
        var s=new DocumentSession<TaxPayment>(d,archive,source,31,101);
        await s.ValidateAsync(default);
        Assert.Contains(s.Issues,x=>x.Blocks);
        s.Change(s.Input with {Body=tax with {Oktmo="00123456"}});
        Assert.True((await s.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        var same=tax with {Recipient=12,Account=13,Oktmo="00000001"};
        var regular=archive.Seed(32,same);
        var other=new DocumentSession<TaxPayment>(d,archive,regular,32,101);
        other.Change(other.Input with {Body=same with {Amount=55}});
        Assert.True((await other.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
    }

    /// <summary>Даже правильно пересчитанный вектор не позволяет подменить архивную группу либо перенести её на пустую карточку.</summary>
    [Fact]
    public async Task DirectTaxWrite()
    {
        var settings=new SinglePayment(DateTime.Today.Year,12,123,"Современный код","Современный платёж");
        var d=SzDefinitions.TaxPaymentForm(settings);
        var archive=SzTests.Store(d);
        var tax=new TaxPayment {TaxKind=100,Recipient=12,Account=13,Payer=11,Amount=150,Due=new(2026,1,2),
            Kbk="Сохранённый код",Purpose="Архивный платёж",Status=1,Currency=183};
        var source=archive.Seed(31,tax);
        DocumentContent<TaxPayment> Verify(DocumentSnapshot<TaxPayment> original,TaxPayment body)
        {
            var data=original.Content with {Body=body};
            var values=d.Bind(original).Write(body,original.Values);
            return new DocumentWrite<TaxPayment>(original,data,values,true,null,[]).Verify(original,d);
        }
        Assert.Equal(151,Verify(source,tax with {Amount=151}).Body.Amount);
        var updated=tax with {Account=123,Kbk=settings.Kbk,Purpose=settings.Purpose};
        Assert.Throws<DocumentRuleException>(()=>Verify(source,updated));
        var empty=archive.Seed(32);
        Assert.Throws<DocumentRuleException>(()=>Verify(empty,tax));
        Assert.Equal(updated,Verify(empty,updated).Body);
        var blank=await archive.ReadAsync(0,default);
        Assert.Throws<DocumentRuleException>(()=>Verify(blank,tax));
        Assert.Equal(updated,Verify(blank,updated).Body);
        Assert.Equal(0,archive.DocumentRequests);
    }

    /// <summary>Подстановка одного кода не разрешает ЕНП, скрытая распределяемая сумма не входит в итог.</summary>
    [Fact]
    public async Task FiscalBoundaries()
    {
        Assert.Equal(9,SzRules.Options("tax-status").Select(x=>x.Id).Distinct().Count());
        Assert.Equal(9,SzRules.Options("tax-status").Count());
        Assert.DoesNotContain(SzRules.Options("fund-status"),x=>x.Id is 19 or 31);
        var d=SzDefinitions.TaxPaymentForm();
        var model=(await SzTests.Store(d).ReadAsync(0,default)).Content;
        var tax=new TaxPayment {TaxKind=100,Kbk="010",Payer=1,Recipient=2,Account=3,Purpose="ЕНП",Currency=183,Amount=100,Status=1,Due=new(2026,1,2)};
        model=model with {Body=tax};
        Assert.Contains(d.Check!(model),x=>x.Path=="TaxKind");
        var settings=new SinglePayment(2020,2,3,"010","ЕНП");
        Assert.Empty(SzRules.Check(model,settings));
        Assert.False(settings.Matches(tax with {Account=4}));
        Assert.False((settings with {Year=DateTime.Today.Year+1}).Matches(tax));
        Assert.False((settings with {Kbk=""}).Matches(tax));
        var fund=SzDefinitions.ContributionsForm();
        var input=(await SzTests.Store(fund).ReadAsync(0,default)).Content;
        var value=new Contributions {Payer=1,Recipient=2,Account=3,Status=1,Currency=183,Due=new(2026,1,2),Oktmo="00123456",
            Period="МС.01.2017",Purpose="Взносы",Sum1=10.12m,Reg1="001",Amount=10.12m,Distributed=50};
        Assert.Empty(fund.Check!(input with {Body=value}));
        foreach(var invalid in new decimal?[]{null,0,-1,10.123m})
            Assert.NotEmpty(fund.Check(input with {Body=value with {Sum1=invalid}}));
        Assert.NotEmpty(fund.Check(input with {Body=value with {Amount=60.12m}}));
        Assert.NotEmpty(fund.Check(input with {Body=value with {Sum3=1}}));
        Assert.Equal(7,SzRules.Lines(value with {Period="broken"}).Count());
        Assert.Empty(SzRules.Payable(value with {Period=""},Generations.Legacy));
        Assert.Empty(SzRules.Payable(value with {Period="broken"},Generations.Legacy));
        Assert.Empty(SzRules.Payable(value with {Sum3=1},Generations.Legacy));
        Assert.Equal(7,SzRules.Payable(value,Generations.Legacy).Single().Part);
        Assert.Equal(0,SzRules.Payable(value with {Period="КВ.01.2010"},Generations.Legacy).Single().Part);
    }
}
