using Clayzor.Lib.Entities.Documents;
using Xunit;
namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Секции имеют общую ссылку на владельца, но независимые наборы.</summary>
public class SzMapTests
{
    /// <summary>Два поля позиций одной ЭФ не являются скалярными значениями.</summary>
    [Fact]
    public void TwoSectionsShareOwnerColumn()
    {
        var map=new DocumentMap<object>(2294,()=>new(),
            DocumentField<object>.Section<int>(1440,64,"vat"),
            DocumentField<object>.Section<int>(1471,67,"budget"));
        var a=new DocumentFieldInfo(1440,2294,"КодДокумента",64,false,Multiple:true);
        var b=a with { Id=1471,Kind=67 };
        Assert.Throws<DocumentRuleException>(()=>map.Resolve([a,b with { Column="Int1" }]));
        Assert.Throws<DocumentRuleException>(()=>map.Resolve([a,b,a with { Id=99 }]));
        Assert.Equal(2,map.Resolve([a,b]).Fields.Count);
    }
}
