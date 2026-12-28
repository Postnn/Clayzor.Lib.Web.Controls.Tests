using System.Data;
using System.Globalization;
using Clayzor.Lib.Entities.Documents;
using Dapper;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Эталонный вектор параметров V4 составлен до реализации адаптера.</summary>
public sealed class DocumentSlotTests
{
    private static Dictionary<string, object?> Sample()
    {
        Dictionary<string, object?> values = [];
        var next = 30;
        void Keys(string name, int count)
        {
            for (int i = 1; i <= count; i++) values[name + i] = ++next;
        }

        Keys("КодЛица",6);
        Keys("КодСклада",4);
        Keys("КодРесурса",2);
        Keys("КодСотрудника",3);
        Keys("КодРасположения",2);
        foreach (var column in new[] { "КодБазисаПоставки", "КодВидаТранспорта", "КодМестаХранения",
            "КодЕдиницыИзмерения", "КодСтавкиНДС", "КодТУзла1", "КодТУзла2", "КодТерритории", "КодСтатьиБюджета" })
            values.Add(column, ++next);
        for (int i=2;i<=5;i++) values.Add("Дата"+i,new DateTime(2028,2,i,12,30,0));
        values.Add("Flag1",(byte)1);
        values.Add("Flag2",(byte)0);
        Keys("Int",7);
        foreach(var (length,count) in new[]{ (50,13), (100,6), (300,9), (1000,2) })
            for (int i=1;i<=count;i++) values.Add($"Text{length}_{i}",$" №{length}  {i} ");
        for (int i=1;i<=9;i++) values.Add("Money"+i,-i-0.1234m);
        values.Add("Decimal1",0.00000001m);
        values.Add("Decimal2",9999999999.99999999m);
        values.Add("Float1",-0.25d);
        values.Add("ТекстДокумента","Абзац\nСимволы <&>");
        return values;
    }

    /// <summary>Значения не теряют соседей при чтении, записи и формировании Dapper-параметров.</summary>
    [Theory]
    [InlineData("ru-RU")]
    [InlineData("en-US")]
    [InlineData("et-EE")]
    public void AllSlotsRoundTrip(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var expected = Sample();
            Assert.Equal(82,expected.Count);
            expected["КодЗаявки"]=77;
            var vector=DocumentValues.Read(expected);
            Assert.Equal(expected.Keys.Order(), DocumentValues.Names.Order());
            foreach (var (name,value) in expected)
            {
                Assert.Equal(value,vector[name]);
                var altered = vector.With(name,value is string ? "" : null);
                Assert.False(altered.Same(vector));
                var args = new DynamicParameters();
                altered.Bind(args);
                foreach(var (other,original) in expected)
                    Assert.Equal(other == name ? altered[name] : original, args.Get<object?>("@"+other));
                Assert.True(altered.With(name,value).Same(vector));
            }
            Assert.Equal((byte)1,vector.With("Flag2",(byte)1)["Flag1"]);
            Assert.Equal((byte)0,vector.With("Flag2",(byte)1).With("Flag2",(byte)0)["Flag2"]);
            Assert.Equal(0,vector.With("Int1",0)["Int1"]);
            Assert.Equal("   ",vector.With("Text50_1","   ")["Text50_1"]);
            Assert.Equal(-922337203685477.5808m, vector.With("Money1",-922337203685477.5808m)["Money1"]);
            Assert.Throws<DocumentRuleException>(()=>vector.With("Money1",922337203685477.5808m));
            Assert.Throws<DocumentRuleException>(()=>vector.With("Decimal1",0.000000001m));
            Assert.Throws<DocumentRuleException>(()=>vector.With("Text50_1",new string('я',51)));
            Assert.Throws<DocumentRuleException>(()=>vector.With("Text100_1","Ж💡"));
            Assert.Throws<DocumentRuleException>(()=>vector.With("Text50_3",null));
            Assert.Throws<DocumentRuleException>(()=>vector.With("Float1",double.NaN));
            Assert.Throws<DocumentRuleException>(()=>vector.With("КодДокумента",9));
            Assert.Throws<DocumentRuleException>(()=>DocumentValues.Read(Sample()));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    private sealed record Flags(bool? A, bool? B);
    private static readonly DocumentMap<Flags> Map = new(87, () => new(null,null),
        DocumentField<Flags>.Bind<bool?>(1, "Flag1", 6, x=>x.A, (x,v)=>x with { A=v }),
        DocumentField<Flags>.Bind<bool?>(2, "Flag2", 6, x=>x.B, (x,v)=>x with { B=v }));

    /// <summary>Изменяется только второй флаг. Невидимый код расположения переживает запись.</summary>
    [Fact]
    public void Flag2CannotOverwriteFlag1OrHiddenColumn()
    {
        DocumentFieldInfo a = new(1,87,"Flag1",6,false);
        DocumentFieldInfo b = new(2,87,"Flag2",6,false);
        var schema=Map.Resolve([a,b,new(3,87,"КодРасположения2",9,false)]);
        var values=DocumentValues.Empty.With("КодРасположения2",91).With("Flag1",(byte)0).With("Flag2",(byte)0);
        var loaded=schema.Read(values);
        var written=schema.Write(loaded with { B=true },values);
        Assert.Equal((byte)0,written["Flag1"]);
        Assert.Equal((byte)1,written["Flag2"]);
        Assert.Equal(91,written["КодРасположения2"]);
        Assert.Equal(new Flags(false,true),schema.Read(written));
        Assert.Equal(new Flags(null,null),schema.Read(DocumentValues.Empty));
        Assert.False(values.Same(values.With("КодРасположения2",92)));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a,a,b]));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a,b with { Column="Flag1" }]));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a,b with { Column="Money1" }]));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a,b with { DocumentType=42 }]));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a,b with { Kind=9 }]));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a,b with { Scale=4 }]));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a]));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a,b,new(9,87,"Int1",7,true)]));
        Assert.Throws<DocumentRuleException>(()=>Map.Resolve([a,b,new(6,87,"",7,false)]));
    }
}
