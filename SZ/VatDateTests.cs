using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Xunit;

namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Старое основание остаётся в архиве, но не становится реквизитом другого типа СЗ.</summary>
public class VatDateTests
{
    /// <summary>К дате НДС относятся только реализации собственного поля рублёвой формы.</summary>
    [Theory]
    [InlineData(2294,74,5)]
    [InlineData(2327,550,6)]
    [InlineData(2295,0,12)]
    [InlineData(2328,0,12)]
    [InlineData(2329,0,12)]
    public async Task OnlyOwnBasisAffectsVat(int type,int field,int expectedDay)
    {
        Memo body=type switch
        {
            2294=>new Domestic(),2327=>new Correspondent(),2295=>new CurrencyTransfer(),
            2328=>new TaxPayment(),2329=>new Contributions(),_=>throw new ArgumentOutOfRangeException(nameof(type))
        };
        var day=new DateOnly(2026,1,12);
        var fields=body switch
        {
            Domestic=>SzDefinitions.DomesticForm().Bases,
            Correspondent=>SzDefinitions.CorrespondentForm().Bases,
            CurrencyTransfer=>SzDefinitions.CurrencyTransferForm().Bases,
            TaxPayment=>SzDefinitions.TaxPaymentForm().Bases,
            Contributions=>SzDefinitions.ContributionsForm().Bases,
            _=>throw new ArgumentOutOfRangeException(nameof(type))
        };
        var links=new DocumentLinks(31,[
            new(1,74,51,2078,31,1,1,default,1),
            new(2,550,52,2145,31,2,1,default,1),
            new(3,null,53,2070,31,3,1,default,1)],fields);
        var input=new DocumentContent<Memo>(new(day.AddDays(-1),"","","",NumberChoice.Text),
            body with {Due=day},links,DocumentSections.None);
        var calls=new List<int?>();
        var date=await SzStore.DateForVat(input,link=>
        {
            calls.Add(link.FieldId);
            return Task.FromResult(new Choice{Kind=link.BasisType,Stamp=new(2026,1,link.BasisId-46)});
        });
        Assert.Equal(field==0?Array.Empty<int?>():[field],calls);
        Assert.Equal(new DateOnly(2026,1,expectedDay),date);
        Assert.False(links.Modified);
        Assert.Equal(3,links.Items.Length);
    }

    /// <summary>Старая связь и фактура без поля сохраняются, но не закрывают требуемое основание.</summary>
    [Fact]
    public void RequiredFieldAndArchiveVersion()
    {
        BasisRule rule=new(74,[2078],true,Required:true);
        DocumentLink old=new(1,550,51,2078,31,1,1,default,1);
        DocumentLink invoice=new(2,null,52,2070,31,2,1,default,1);
        var links=new DocumentLinks(31,[old,invoice],[rule]);
        Assert.Empty(links.DeclaredBases);
        Assert.Single(links.Validate());
        var changed=links.Set(74,new BasisChoice(53,2078));
        Assert.Empty(changed.Validate());
        Assert.Equal(53,Assert.Single(changed.DeclaredBases).BasisId);
        Assert.Empty(changed.Removed);
        Assert.Contains(old,changed.Items);
        Assert.Contains(invoice,changed.Items);
        Assert.True(changed.Matches(links));
        Assert.False(changed.Matches(new(31,[old with {ChangedAt=new(2026,1,2)},invoice],[rule])));
        Assert.Throws<DocumentRuleException>(()=>changed.Set(550));
    }
}
