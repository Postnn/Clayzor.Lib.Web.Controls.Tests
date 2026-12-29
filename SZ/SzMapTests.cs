using Clayzor.Lib.Entities.Documents;
using Xunit;
namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Секции имеют общую ссылку на владельца, но независимые наборы.</summary>
public class SzMapTests
{
    /// <summary>Смена физического договора секций в любом направлении запрещена.</summary>
    [Fact]
    public void StrictOwner()
    {
        var work=Documents.Example.WorkOrderDefinition.Create();
        var wrong=Documents.Example.WorkOrderDefinition.Metadata.Fields.Select(x=>
            x.Id is 4 or 5?x with {Column="КодДокумента"}:x);
        Assert.Throws<DocumentRuleException>(()=>work.Map.Resolve(wrong));
        var memo=Clayzor.Lib.Entities.Documents.SZ.SzDefinitions.DomesticForm();
        var missing=SzTests.Meta(2294).Fields.Select(x=>x.Id==1440?x with {Column=""}:x);
        Assert.Throws<DocumentRuleException>(()=>memo.Map.Resolve(missing));
    }

    /// <summary>Два поля позиций одной ЭФ не являются скалярными значениями.</summary>
    [Fact]
    public void TwoSectionsShareOwnerColumn()
    {
        var map=new DocumentMap<object>(2294,()=>new(),
            DocumentField<object>.Section<int>(1440,64,"vat",usesDocumentKey:true),
            DocumentField<object>.Section<int>(1471,67,"budget",usesDocumentKey:true));
        var a=new DocumentFieldInfo(1440,2294,"КодДокумента",64,false,Multiple:true);
        var b=a with { Id=1471,Kind=67 };
        Assert.Throws<DocumentRuleException>(()=>map.Resolve([a,b with { Column="Int1" }]));
        Assert.Throws<DocumentRuleException>(()=>map.Resolve([a,b,a with { Id=99 }]));
        Assert.Equal(2,map.Resolve([a,b]).Fields.Count);
    }
}
