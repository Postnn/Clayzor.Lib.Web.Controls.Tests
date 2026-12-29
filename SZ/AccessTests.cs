using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Kesco.App.Web.Docs.SZ;
using Xunit;
namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Параметры адреса могут только сузить исходный доступ.</summary>
public class AccessTests
{
    internal static Domestic Body=>new() {Payer=1,Recipient=2,Amount=120,Currency=183,Account=3,Purpose="Проверка",Due=new(2026,1,2)};

    /// <summary>Однократная передача между мастером и редактором, включая повтор и устаревшее состояние.</summary>
    [Fact]
    public void SeedUsesTheExactTransition()
    {
        var launch=new Launch();
        var key=launch.Offer(new(2294,101,2,null,null));
        Assert.Null(launch.Take("other"));
        Assert.Null(launch.Take(key));
        key=launch.Offer(new(2328,101,1,null,null));
        Assert.Equal(2328,launch.Take(key)!.Type);
        Assert.Null(launch.Take(key));
        var parsed=Prefill.Parse(new("http://localhost/app/sz1.aspx?Id=31&DocId=44&fieldId=63&noSign=0"));
        Assert.Equal(44,parsed.Input.Source);
        Assert.Equal("http://localhost/app/sz1.aspx?Id=31&noSign=0",parsed.Address);
        var incomplete=Prefill.Parse(new("http://localhost/app/sz1.aspx?auto=1&DocId=44&contractId=44"));
        Assert.NotNull(incomplete.Input.Hint);
        Assert.Null(incomplete.Input.Source);
        Assert.Equal("http://localhost/app/sz1.aspx",incomplete.Address);
        foreach(var query in new[]{"id=2&Id=3","id=31&parentID=1","DocId=-1","fieldID=74","id=31&auto=1","ID=31&docid=8"})
            Assert.Throws<FormatException>(()=>Prefill.Parse(new("http://localhost/sz1.aspx?"+query)));
    }

    /// <summary>Отдельные ограничения не изменяют версию прав, сравниваемую перед записью.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestrictedAddress(bool readOnly)
    {
        var definition=SzDefinitions.DomesticForm();
        var store=SzTests.Store(definition);
        store.Seed(31,Body);
        var actor=new Vacation.VacationFixture();
        var reader=new Reader<Domestic>(definition,store,actor,null!,new(),null!);
        var address=new Uri("http://localhost/sz1.aspx?id=31&"+(readOnly?"readonly=yes&noSign=0":"noSign=1"));
        var page=await reader.Open(new DocumentEntry(31,false),null,address,default);
        var session=page.Session;
        Assert.Equal(!readOnly,session.Editable);
        Assert.Equal(readOnly,session.Signature(SignatureKind.Ordinary).Allowed);
        if(!readOnly)
        {
            session.Change(session.Input with {Body=Body with {Purpose="Изменено"}});
            Assert.False((await session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        }
        else Assert.Throws<DocumentRuleException>(()=>session.Change(session.Input));
        var result=await session.ExecuteAsync(readOnly?DocumentIntent.Sign:DocumentIntent.Apply,new Answers());
        Assert.True(result.Succeeded,result.Message);
        Assert.Equal(readOnly?(0,1):(1,0),(store.CoreWrites,store.SignWrites));
    }
}
