using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Payments;
using Clayzor.Lib.Entities.Documents.SZ;
using Kesco.App.Web.Docs.Payments;

namespace Clayzor.Lib.Web.Controls.Tests.Payments;

/// <summary>Различия карт, входов, сумм и расчётных оснований.</summary>
public class FamilyTests
{
    private static readonly DateOnly Day=new(2024,2,29);
    private static DocumentContent<T> Model<T>(T body) where T:Payment
    {
        var vat=SzRules.Section("vat",0,[]).Add(new(2,body.Amount??100,0));
        return new(new(Day,"","1","",NumberChoice.Text),body,new(0,[]),
            body is MemorialOrder?new(vat):new(vat,SzRules.Section("budget",0,[])));
    }
    private static SwiftTransfer Swift=>new(){Payer=1,Recipient=2,PayerName="A",RecipientName="B",PayerNumber="1",Currency=184,
        Paid=Day,Received=Day,Rate=1,Amount=100,Credit=100,Purpose="X",Tax=0};

    /// <summary>Ввод при различающихся суммах не меняет сторону потерь до выравнивания.</summary>
    [Fact]
    public void Transfer()
    {
        var x=PaymentRules.Debit(Swift,120);
        Assert.Equal(120,x.Credit);
        x=PaymentRules.Debit(PaymentRules.Credit(x,110),130);
        Assert.Equal(110,x.Credit);
        Assert.Contains(PaymentRules.Check(Model(x)),e=>e.Path=="LossBearer");
        x=x with {LossBearer=2};
        Assert.Empty(PaymentRules.Check(Model(x)));
        x=PaymentRules.Credit(x,null);
        Assert.Equal(130,x.Credit);
        Assert.Null(x.LossBearer);
        Assert.Null(PaymentRules.Credit(x,130.00m).LossBearer);
        Assert.Empty(PaymentRules.Check(Model(x with {Credit=140,LossBearer=1})));
    }

    /// <summary>Хронология поступления относится к SWIFT.</summary>
    [Fact]
    public void Dates()
    {
        var issues=PaymentRules.Check(Model(Swift with {Received=Day.AddDays(-1)}));
        Assert.Contains(issues,x=>x.Path=="Received" && x.Blocks);
        Assert.Empty(PaymentRules.Check(Model(Swift)));
        Assert.DoesNotContain(PaymentRules.Check(Model(new PaymentOrder{Paid=Day,Received=Day.AddDays(-1)})),x=>x.Path=="Received");
    }

    /// <summary>Ордер допускает любую непустую комбинацию счетов.</summary>
    [Theory]
    [InlineData(null,null,true)]
    [InlineData(1,null,false)]
    [InlineData(null,2,false)]
    [InlineData(1,2,false)]
    public void Memorial(int? debit,int? credit,bool blocked)
    {
        var body=new MemorialOrder{Payer=1,PayerName="A",Recipient=2,RecipientName="B",Amount=100,Rate=1,
            Currency=183,Purpose="X",PayerAccount=debit,RecipientAccount=credit,Tax=0};
        Assert.Equal(blocked,PaymentRules.Check(Model(body)).Any(x=>x.Blocks));
        var definition=PaymentDefinitions.Memorial();
        Assert.Equal("vat",Assert.Single(definition.Sections));
        Assert.Equal([783,786,1514],definition.Bases.Select(x=>x.FieldId));
        Assert.Throws<DocumentRuleException>(()=>new DocumentLinks(0,[],definition.Bases).Set(50,new BasisChoice(5,2294)));
    }

    /// <summary>Расчётное поле СЗ принадлежит своей карте. При добавлении второй СЗ первая сохраняется.</summary>
    [Fact]
    public void Fields()
    {
        var registry=PaymentDefinitions.Register();
        var pp=registry.Get<PaymentOrder>(2066);
        Assert.Throws<DocumentRuleException>(()=>registry.Get<SwiftTransfer>(2066));
        var links=new DocumentLinks(0,[],pp.Bases).Set(50,new BasisChoice(1,2294),new BasisChoice(2,2327));
        Assert.Equal([1,2],links.DeclaredBases.Select(x=>x.BasisId));
        Assert.Throws<DocumentRuleException>(()=>links.Set(50,new BasisChoice(9,2295)));
        var swift=new DocumentLinks(0,[],registry.Get<SwiftTransfer>(2259).Bases);
        Assert.Single(swift.Set(492,new BasisChoice(9,2295)).Items);
        Assert.Throws<DocumentRuleException>(()=>swift.Set(50,new BasisChoice(9,2295)));
    }

    /// <summary>Суммы складываются по списанию, не по зачислению. Одинаковый PK не объединяет разделы.</summary>
    [Fact]
    public void AllocationKeys()
    {
        var input=Model(Swift with {Credit=98,LossBearer=2});
        var current=input.Sections.Get<Allocation>("vat");
        var vat=current.Update(current.Rows[0].LocalId,new(3,120,SzRules.Included(120,.2m))).Add(new(1,10,0));
        var budget=input.Sections.Get<Allocation>("budget").Add(new(3,140));
        var data=PaymentRules.Distribute(input with {Sections=input.Sections.With(budget)},vat);
        Assert.Equal(130,data.Body.Amount);
        Assert.Equal(20,data.Body.Tax);
        Assert.Equal(98,data.Body.Credit);
        Assert.Equal("budget",Assert.Single(PaymentRules.Check(data)).Path);
        var receipt=new RowReceipt("vat",vat.Rows[0].LocalId,7,10);
        var accepted=data.Sections.Accept(12,[receipt,new("vat",vat.Rows[1].LocalId,8,11),new("budget",budget.Rows[0].LocalId,7,12)]);
        Assert.Equal(10,accepted.Get<Allocation>("vat").Rows[0].Version);
        Assert.Equal(12,accepted.Get<Allocation>("budget").Rows[0].Version);
    }

    /// <summary>Отсутствие источника не равнозначно нулевому индексу.</summary>
    [Fact]
    public void PartZero()
    {
        var first=PaymentEntry.Parse(new("http://localhost/f2066.aspx?docid=8&part=0&other=1"));
        Assert.Equal(0,first.Input.Part);
        Assert.Equal("http://localhost/f2066.aspx?other=1",first.Address);
        Assert.Null(PaymentEntry.Parse(new("http://localhost/f2066.aspx?docid=8")).Input.Part);
    }

    /// <summary>Ни один неоднозначный вход не переводится в создание.</summary>
    [Theory]
    [InlineData("Id=-3")]
    [InlineData("docid=1&docId=2")]
    [InlineData("id=3&docid=4")]
    [InlineData("docid=3&sourceDocID=8")]
    [InlineData("part=0")]
    [InlineData("docid=1&part=-1")]
    [InlineData("docid=1&part=12")]
    [InlineData("docid=1&part=3&Part=3")]
    [InlineData("docid=1&bcid=2")]
    [InlineData("bcrow=8")]
    [InlineData("fieldId=9")]
    [InlineData("docdir=unknown")]
    public void Reject(string query)=>Assert.Throws<FormatException>(()=>PaymentEntry.Parse(new("http://localhost/f2066.aspx?"+query)));

    /// <summary>Род, число и копейки на печатном бланке.</summary>
    [Theory]
    [InlineData("0","Ноль рублей 00 копеек")]
    [InlineData("1001.01","Одна тысяча один рубль 01 копейка")]
    [InlineData("2011.12","Две тысячи одиннадцать рублей 12 копеек")]
    [InlineData("12345.67","Двенадцать тысяч триста сорок пять рублей 67 копеек")]
    [InlineData("1000002.23","Один миллион два рубля 23 копейки")]
    public void Words(string input,string text)=>Assert.Equal(text,Rubles.Words(decimal.Parse(input,System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>В расчёте трёх форм учитываются завершение, уникальность и граница десяти копеек.</summary>
    [Theory]
    [InlineData(2500,0)]
    [InlineData(2490,0)]
    [InlineData(2510,0)]
    [InlineData(2489,11)]
    [InlineData(2511,-11)]
    public void Balance(int last,int difference)
    {
        Choice Row(int id,int kind,decimal amount)=>new(){Id=id,Kind=kind,Manager=2,Bank=1,Other=2,Fraction=1,Amount=amount};
        var a=Row(1,2066,40);
        var b=Row(2,2259,35);
        var c=Row(3,2339,last/100m);
        Assert.Equal(difference/100m,Settlement.Balance(100,2,[a,b,c,a,new(){Id=4,Manager=1,Amount=120}]));
        Assert.Throws<DocumentRuleException>(()=>Settlement.Balance(100,2,[a,new(){Id=4,Manager=2,Other=2,Bank=1,Amount=100}]));
        Assert.Equal(105,Settlement.Balance(100,2,[new(){Id=5,Manager=2,Other=1,Bank=2,Amount=10,Fraction=2}]));
    }
}
