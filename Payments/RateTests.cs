using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Payments;
using Clayzor.Lib.Entities.Documents.SZ;

namespace Clayzor.Lib.Web.Controls.Tests.Payments;

/// <summary>Формулы и смена источников, без банковских вызовов.</summary>
public class RateTests
{
    private static readonly DateOnly Day=new(2024,2,29);

    /// <summary>Округление объединённой строки совпадает с проверкой на границе записи.</summary>
    [Fact]
    public void MergeVat()
    {
        var source=new Allocation(3,120.03m,SzRules.Included(120.03m,.2m));
        var merged=PaymentRules.MergeVat(source,120.03m,.2m);
        Assert.Equal(20.01m,source.Tax);
        Assert.Equal(240.06m,merged.Amount);
        Assert.Equal(40.01m,merged.Tax);
        Assert.Equal(SzRules.Included(merged.Amount,.2m),merged.Tax);
    }

    /// <summary>Конвертация единицы и время выбора каждого курса.</summary>
    [Theory]
    [InlineData("КурсЦБРФ(USD,ДатаОплаты)+2%",102)]
    [InlineData("КурсЦБРФ(USD,ДатаОплаты-1)-5%",19)]
    [InlineData("КурсЦБРФ(USD,НачалоКвартала(ДатаРеализации))",40)]
    [InlineData("КурсЦБРФ(USD,MIN(ДатаОплаты,ДатаСчета))",20)]
    [InlineData("КурсЦБРФ(USD,MAX(ДатаОплаты,ДатаСчета))",100)]
    [InlineData("AVG(12,18)*2-4/2",28)]
    [InlineData("MIN(100,MAX(2,10))",10)]
    public async Task Evaluate(string formula,int expected)
    {
        Task<decimal?> Rate(string code,DateOnly date)
        {
            Assert.Equal("USD",code);
            return Task.FromResult<decimal?>(date==Day?100:date==Day.AddDays(-1)?20:date==new DateOnly(2024,1,1)?40:null);
        }
        Assert.Equal(expected,await PaymentFormula.Calculate(formula,Day,Day,Day.AddDays(-1),Rate));
    }

    /// <summary>Вместо пропущенного курса, даты или произвольного вызова нет единицы по умолчанию.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("1/0")]
    [InlineData("0")]
    [InlineData("3-4")]
    [InlineData("КурсЦБРФ(USD,ДатаСчета)")]
    [InlineData("КурсЦБРФ(USD,ДатаРеализации)")]
    [InlineData("КурсЦБРФ(USD,ДатаОплаты)")]
    [InlineData("КурсЦБРФ(USD,ДатаОплаты+0.5)")]
    [InlineData("Exec(1)")]
    [InlineData("MIN(1,2)extra")]
    public async Task Invalid(string formula)=>
        await Assert.ThrowsAsync<DocumentRuleException>(()=>PaymentFormula.Calculate(formula,Day,null,null,(_,_)=>Task.FromResult<decimal?>(null)));

    /// <summary>Первой датой НДС может стать расчётное основание, но не посторонняя архивная связь.</summary>
    [Fact]
    public async Task Vat()
    {
        var definition=PaymentDefinitions.Order();
        var links=new DocumentLinks(0,[],definition.Bases)
            .Set(50,new BasisChoice(5,2294)).Set(1627,new BasisChoice(6,2070));
        var input=new DocumentContent<PaymentOrder>(new(Day,"","","",NumberChoice.Without),
            new(){Paid=Day.AddDays(1)},links,DocumentSections.None);
        Assert.Equal(Day.AddDays(-1),await PaymentRules.VatDay(input,x=>
        {
            Assert.Equal(6,x.BasisId);
            return Task.FromResult(Day.AddDays(-1));
        }));
    }

    /// <summary>Смена карточки меняет КПП и ИНН, сохраняя ручное имя и контроль владельца.</summary>
    [Fact]
    public void CardDate()
    {
        var before=new Choice{Id=1,Name="Первое",Inn="001",Kpp="002"};
        var after=new Choice{Id=1,Name="Второе",Inn="003",Kpp="004"};
        var input=new PaymentOrder {Payer=1,PayerName="Вручную",PayerInn="001",PayerKpp="002"};
        var next=(PaymentOrder)PaymentParties.Refresh(input,true,before,after);
        Assert.Equal("Вручную",next.PayerName);
        Assert.Equal("003",next.PayerInn);
        Assert.Equal("004",next.PayerKpp);
        Assert.Equal("Второе",PaymentParties.Refresh(input with {PayerName="Первое"},true,before,after).PayerName);
        Assert.Throws<DocumentConflictException>(()=>PaymentParties.Refresh(input,true,before,new Choice{Id=2}));
    }

    /// <summary>Смена сторон меняет связанные реквизиты целиком и обратима.</summary>
    [Fact]
    public void BothSides()
    {
        var body=new PaymentOrder {Payer=1,Recipient=2,PayerFor=3,RecipientFor=4,PayerAccount=6,RecipientAccount=7,
            PayerBank=8,PayerBic="001",RecipientBic="002",PayerName="А",RecipientName="Б"};
        var other=(PaymentOrder)PaymentParties.Swap(body,9);
        Assert.Equal(2,other.Payer);
        Assert.Equal(4,other.PayerFor);
        Assert.Equal(7,other.PayerAccount);
        Assert.Equal("002",other.PayerBic);
        Assert.Equal(body,PaymentParties.Swap(other,8));
        Assert.Throws<DocumentRuleException>(()=>PaymentParties.Swap(body with {WithoutAccount=true},9));
    }
}
