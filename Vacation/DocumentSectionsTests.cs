using Clayzor.Lib.Entities.Documents;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Проверки одной коллекции и границ пакетного принятия независимо от типа формы.</summary>
public sealed class DocumentSectionsTests
{
    private sealed record Line(int Key,decimal Price,decimal Discount)
    {
        internal decimal Total => decimal.Round(Price*(1-Discount/100),2,MidpointRounding.AwayFromZero);
    }

    private static DocumentRow<Line> Row(string section,int id,int parent=31) =>
        new(Guid.NewGuid(),parent,section,id,42,new(id,100.05m,10m));

    private static DocumentSection<Line> Set(bool order=false,params DocumentRow<Line>[] rows) =>
        new("lines",31,SectionState.Complete,rows,unique:x=>x.Key.ToString(),
            validate:x=>x.Price<0 || x.Price!=decimal.Round(x.Price,2) || x.Discount is <0 or >100 ?
                "Проверьте цену и скидку." : null,ordered:order);

    /// <summary>Ни совпадение ID документа и позиции, ни другая секция не дают права на строку.</summary>
    [Fact]
    public void ParentSectionAndPrimaryKey()
    {
        var row=Row("lines",7);
        var other=Row("other",7);
        var foreign=Row("lines",31,81);
        var sections=new DocumentSections(Set(false,row),new DocumentSection<Line>("other",31,SectionState.Complete,[other]));
        var changed=sections.With(sections.Get<Line>("lines").Update(row.LocalId,row.Data with { Discount=100 }));
        Assert.Equal(0m,changed.Get<Line>("lines").Rows.Single().Data.Total);
        Assert.Equal(90.05m,sections.Get<Line>("lines").Rows.Single().Data.Total);
        Assert.False(changed.Get<Line>("other").Modified);
        Assert.Throws<DocumentRuleException>(()=>Set(false,row,foreign));
        Assert.Throws<DocumentRuleException>(()=>Set(false,row,other));
        Assert.Throws<DocumentRuleException>(()=>Set(false,row,row with { LocalId=Guid.NewGuid() }));
        Assert.Throws<DocumentRuleException>(()=>Set(false,row).Remove(other.LocalId));
        Assert.Throws<DocumentRuleException>(()=>Set(false,row).Update(foreign.LocalId,foreign.Data));
        Assert.Throws<DocumentRuleException>(()=>DocumentSection<Line>.ResolveId(7,31));
        Assert.Throws<DocumentRuleException>(()=>DocumentSection<Line>.ResolveId(0,null));
        Assert.Equal(7,DocumentSection<Line>.ResolveId(0,7));
        Assert.Equal(7,DocumentSection<Line>.ResolveId(7,null));
        Assert.Equal(7,DocumentSection<Line>.ResolveId(7,7));
        Assert.True(changed.Modified);
        Assert.False(changed.With(changed.Get<Line>("lines").Update(row.LocalId,row.Data)).Modified);
    }

    /// <summary>Неполная загрузка и конкурирующая вставка исключают итоговый план.</summary>
    [Fact]
    public void IncompleteIsNotEmpty()
    {
        var empty=Set();
        Assert.Empty(empty.Plan());
        Assert.False(empty.Matches(Set(false,Row("lines",7))));
        foreach(var state in new[] { SectionState.Unloaded,SectionState.Partial,SectionState.Failed })
        {
            var set=new DocumentSection<Line>("lines",31,state,[]);
            Assert.False(set.Matches(empty));
            Assert.False(set.Modified);
            Assert.NotEmpty(set.Validate());
            Assert.Throws<DocumentRuleException>(()=>set.Plan());
            Assert.Throws<DocumentRuleException>(()=>set.Add(new(1,10m,1m)));
            Assert.Throws<DocumentRuleException>(()=>set.Copy(x=>x));
        }
    }

    /// <summary>Редактирование и явное удаление переживают восстановление только на своём снимке.</summary>
    [Fact]
    public void RestoreSection()
    {
        var a=Row("lines",7);
        var b=Row("lines",8);
        var changed=Set(true,a,b).Update(a.LocalId,a.Data with { Discount=7m }).Remove(b.LocalId).Add(new(20,25m,0m));
        var input=new DocumentSections(changed).SaveInput();
        var original=Set(true,Row("lines",7),Row("lines",8));
        var restored=new DocumentSections(original).RestoreInput(input).Get<Line>("lines");
        Assert.Equal(changed.Rows.ToArray(),restored.Rows.ToArray());
        Assert.Equal(3,restored.Plan().Length);
        Assert.Throws<DocumentConflictException>(()=>new DocumentSections(Set(true,a)).RestoreInput(input));
        Assert.Throws<DocumentConflictException>(()=>original.RestoreInput(input["lines"].Replace("\"Removed\":[8]","\"Removed\":[]")));
        Assert.Throws<DocumentConflictException>(()=>new DocumentSections().RestoreInput(input));
    }

    /// <summary>Фильтр и перестановка проекции для печати не меняют исходный порядок.</summary>
    [Fact]
    public void PlanAndCopy()
    {
        var a=Row("lines",7);
        var b=Row("lines",9);
        var set=Set(true,a,b);
        var added=set.Add(new(11,10m,0));
        Assert.Empty(added.Remove(added.Rows.Last().LocalId).Plan());
        var changed=set.Update(a.LocalId,a.Data with { Price=150.01m });
        Assert.Equal(7,Assert.Single(changed.Plan()).Before!.Id);
        Assert.Equal(135.01m,changed.Rows[0].Data.Total);
        Assert.False(changed.Matches(Set(true,a,b with { Version=44 })));
        Assert.True(changed.Matches(Set(true,a,b)));
        var deleting=Set(false,a).Remove(a.LocalId);
        Assert.Empty(deleting.Rows);
        Assert.Null(Assert.Single(deleting.Plan()).After);
        Assert.Single(set.Update(a.LocalId,a.Data with { Price=100.005m }).Validate());
        Assert.Single(set.Add(a.Data).Validate());
        Assert.Single(set.Update(a.LocalId,a.Data with { Discount=101 }).Validate());
        var view=set.Rows.Where(x=>x.Id>0).OrderByDescending(x=>x.Id).ToArray();
        Assert.Equal(9,view[0].Id);
        Assert.False(set.Modified);
        var reordered=set.MoveAfter(a.LocalId,b.LocalId);
        Assert.Equal(2,reordered.Plan().Length);
        Assert.Equal(9,reordered.Rows[0].Id);
        Assert.False(reordered.MoveAfter(a.LocalId,Guid.Empty).Modified);
        var copy=changed.Copy(x=>x with { });
        Assert.Equal(0,copy.DocumentId);
        Assert.All(copy.Rows,x=> { Assert.Null(x.Id); Assert.Equal(0,x.Version); Assert.Equal(0,x.DocumentId); });
        Assert.NotEqual(a.LocalId,copy.Rows[0].LocalId);
        Assert.Equal(copy.Plan().ToArray(),copy.Plan().ToArray());
        var pending=copy.Rows.Select((x,i)=>new RowReceipt("lines",x.LocalId,100+i,1000+i)).ToArray();
        Assert.Throws<DocumentRuleException>(()=>copy.Accept(42,pending.Take(1).ToArray()));
        var saved=(DocumentSection<Line>)copy.Accept(42,pending);
        Assert.All(saved.Rows,row=>Assert.Equal(42,row.DocumentId));
        Assert.Empty(saved.Plan());
        Assert.Null(copy.Rows[0].Id);
        Assert.False(saved.Matches(Set(true,a,b)));
    }
}
