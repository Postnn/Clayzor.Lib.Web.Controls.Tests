using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Xunit;

namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Суммы принадлежат реализации. У фактуры только состав и собственная связь без поля.</summary>
public class InvoiceTests
{
    private static Choice Source(int id,int type,int currency=183)=>new()
        {Id=id,Kind=type,Currency=currency,Manager=2,Other=1,Amount=id==51?60:id==52?120:180};
    internal sealed class Directory(bool missing=false,int currency=183):ISzDirectory
    {
        public Task<bool> MayCreate(int recipient,CancellationToken ct)=>throw new NotSupportedException();
        public Task<int?> Previous(int payer,int id,DateOnly day,CancellationToken ct)=>throw new NotSupportedException();
        public Task<Choice[]> Find(SzFilter f,string search,int? id,CancellationToken ct)
        {
            Choice[] rows=f.Source switch
            {
                "invoice"=>[Source(51,2078),Source(52,2145)],
                "basis" when id is 41 or 42=>[Source(id.Value,2070)],
                "basis" when id==51=>[Source(51,2078)],
                "basis" when id==52 && !missing=>[Source(52,2145,currency)],
                "breakdown" when f.Manager==51=>[new(){Id=7,Amount=60,Fraction=10}],
                "breakdown" when f.Manager==52=>[new(){Id=7,Amount=120,Fraction=20}],
                _=>[]
            };
            return Task.FromResult(rows);
        }
    }

    /// <summary>Одна реализация присутствует отдельно либо через две пересекающиеся фактуры.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Shared(bool direct)
    {
        var definition=SzDefinitions.DomesticForm();
        var store=SzTests.Store(definition);
        var original=store.Seed(31,AccessTests.Body with {Amount=50,Vat=7});
        var initial=original.Content;
        initial=initial with {Sections=initial.Sections.With(initial.Sections.Get<Allocation>("vat").Add(new(7,50,8.33m)))};
        Task<DocumentContent<Domestic>> Add(DocumentContent<Domestic> input,int id)=>
            BasisImport.AddAsync(input,2294,74,Source(id,id==51?2078:2070),new Directory(),default);
        var input=direct?await Add(initial,51):initial;
        var both=await Add(await Add(input,41),42);
        Assert.Equal(230,both.Body.Amount);
        Assert.Same(both,await Add(both,41));
        Assert.Equal(2,both.Links.Items.Count(x=>x.FieldId==null));
        var serialized=System.Text.Json.JsonSerializer.Serialize(both.Links.SaveInput());
        var restore=System.Text.Json.JsonSerializer.Deserialize<Dictionary<int,BasisChoice[]>>(serialized)!;
        var rebuilt=initial.Links.RestoreInput(restore);
        Assert.Equal(both.Links.Items.ToArray(),rebuilt.Items.ToArray());
        var first=BasisImport.Detach(both with {Links=rebuilt},74,41);
        Assert.Equal(230,first.Body.Amount);
        var last=BasisImport.Detach(first,74,42);
        Assert.Equal(direct?110:50,last.Body.Amount);
        Assert.Equal(input.Sections.Get<Allocation>("vat").Rows.ToArray(),last.Sections.Get<Allocation>("vat").Rows.ToArray());
        Assert.Equal(input.Links.Items.ToArray(),last.Links.Items.ToArray());
        var session=new DocumentSession<Domestic>(definition,store,original,31,101);
        session.Change(both);
        var result=await session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.True(result.Succeeded,result.Message);
        var saved=(await store.ReadAsync(31,default)).Content;
        Assert.Equal(230,saved.Body.Amount);
        Assert.Equal([51,52],saved.Links.Items.Where(x=>x.FieldId==74).Select(x=>x.BasisId).Order());
        Assert.Equal([41,42],saved.Links.Items.Where(x=>x.FieldId==null).Select(x=>x.BasisId).Order());
        Assert.Equal(1,store.DocumentRequests);
        var vat=saved.Sections.Get<Allocation>("vat");
        saved=saved with {Sections=saved.Sections.With(vat.MoveAfter(vat.Rows[2].LocalId,Guid.Empty))};
        var keep=BasisImport.RemoveSaved(saved,74,41,[],[]);
        var available=await BasisImport.RemovableAsync(keep,2294,74,42,new Directory(),default);
        var minus=BasisImport.RemoveSaved(keep,74,42,available,[52]);
        Assert.Equal(110,minus.Body.Amount);
        Assert.Equal(51,Assert.Single(minus.Links.Items).BasisId);
        Assert.Equal([50,60],minus.Sections.Get<Allocation>("vat").Rows.Select(x=>x.Data.Amount));
        var verified=saved.Links.RestoreInput(minus.Links.SaveInput());
        Assert.Equal(51,Assert.Single(verified.Items).BasisId);
        foreach(var id in new[]{42,52})
        {
            var again=await BasisImport.AddAsync(minus,2294,74,Source(id,id==42?2070:2145),new Directory(),default);
            Assert.Equal(230,again.Body.Amount);
            Assert.Equal(saved.Sections.Get<Allocation>("vat").Rows.ToArray(),again.Sections.Get<Allocation>("vat").Rows.ToArray());
            Assert.Equal(saved.Sections.Modified,again.Sections.Modified);
            Assert.Equal(2,again.Links.Items.Count(x=>x.FieldId==74));
        }
    }

    /// <summary>Отказ второй реализации не публикует даже успешную первую строку.</summary>
    [Theory]
    [InlineData(true,183)]
    [InlineData(false,184)]
    public async Task AllOrNothing(bool missing,int currency)
    {
        var definition=SzDefinitions.DomesticForm();
        var store=SzTests.Store(definition);
        var original=store.Seed(31,AccessTests.Body);
        var session=new DocumentSession<Domestic>(definition,store,original,31,101);
        await Assert.ThrowsAsync<DocumentRuleException>(async ()=>
            session.Change(await BasisImport.AddAsync(session.Input,2294,74,Source(41,2070),new Directory(missing,currency),default)));
        Assert.Same(original.Content,session.Input);
        Assert.Empty(session.Input.Links.Items);
        Assert.Empty(session.Input.Sections.Get<Allocation>("vat").Rows);
        Assert.Equal(0,store.DocumentRequests);
    }

    /// <summary>Без явного договора типа произвольный черновик не создаёт связь без поля.</summary>
    [Fact]
    public void NoAuthorityFromDraft()
    {
        var rule=new BasisRule(74,[2070,2078],true);
        var source=new DocumentLinks(31,[],[rule]);
        var invoice=new BasisChoice(41,2070){Action=BasisAction.Attach};
        Assert.Throws<DocumentRuleException>(()=>source.Set(74,invoice));
        Assert.Throws<DocumentRuleException>(()=>source.RestoreInput(new Dictionary<int,BasisChoice[]>{[74]=[new(51,2078),invoice]}));
        var links=new DocumentLinks(31,[],SzDefinitions.DomesticForm().Bases);
        Assert.Throws<DocumentRuleException>(()=>links.Companion(74,invoice));
        Assert.Throws<DocumentRuleException>(()=>links.Set(74,new BasisChoice(51,2078)).Companion(74,invoice with {Type=2283}));
        Assert.False(source.Matches(new(31,[],[rule with {CompanionType=2070}])));
    }
}
