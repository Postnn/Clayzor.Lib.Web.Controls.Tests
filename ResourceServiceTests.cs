using System.Xml.Linq;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Resources;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Строковый контракт srv.asmx с настоящим DbManager и управляемыми результатами чтения.</summary>
public class ResourceServiceTests
{
    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=fixture", new FakeSqlErrorHandler(), () => connection);

    private static XElement ReadInner(string xml)
    {
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
        XNamespace schema = "http://tempuri.org/";
        var wrapped = new XElement(soap + "Envelope", new XElement(soap + "Body",
            new XElement(schema + "SearchResponse", new XElement(schema + "SearchResult", xml))));
        var value = XElement.Parse(wrapped.ToString()).Descendants(schema + "SearchResult").Single();
        Assert.Empty(value.Elements());
        return XElement.Parse(value.Value);
    }

    /// <summary>Порядок Node, имена атрибутов, лимиты и экранирование.</summary>
    [Theory]
    [InlineData(true,49)]
    [InlineData(true,50)]
    [InlineData(true,51)]
    [InlineData(false,11)]
    [InlineData(false,12)]
    [InlineData(false,13)]
    [InlineData(false,16)]
    public async Task SearchResponse(bool unit, int count)
    {
        var rows = Enumerable.Range(1, count).Reverse().Select(i => Script.Row(("Id", i),
            ("Name", $"Газ & «{i}»"), ("SymbolRus", "м²"), ("SymbolLat", "m\"<"))).ToArray();
        using var remote = new ScriptedConnection(new([Script.Rows(rows)]), false);
        using var local = new ScriptedConnection(new([Script.Rows(Script.Row(("word","газ")))]), false);
        using var db = Manager(remote);
        using var users = Manager(local);
        var parameters = unit ? "resource=207:2;11" : "root=2:16,7:16;3&ids=7:2,220:2;11";
        var root = ReadInner(await new ResourceServiceData(db, users).SearchAsync("Газ", parameters, unit, default));
        var limit = unit ? 50 : 12;
        var expected = Math.Min(limit, count);
        Assert.Equal("SearchResult", root.Name.LocalName);
        Assert.Equal(expected, (int)root.Attribute("count")!);
        Assert.Equal("Газ", (string?)root.Attribute("searchText"));
        Assert.Equal(parameters, (string?)root.Attribute("searchParams"));
        Assert.Equal("false", (string?)root.Attribute("showColumnNames"));
        Assert.Equal(count > limit ? "true" : "false", (string?)root.Attribute("showAdvancedSearchRow"));
        Assert.Equal(unit ? new[] { "Name", "SymbolRus", "SymbolLat" } : ["Name"],
            root.Elements("Column").Select(c => (string)c.Attribute("name")!));
        Assert.Equal(Enumerable.Range(1, count).Reverse().Take(expected),
            root.Elements("Row").Select(x => (int)x.Attribute("ID")!));
        var first = root.Elements("Row").First();
        Assert.Equal($"Газ & «{count}»", (string?)first.Attribute("Name"));
        Assert.Equal(unit ? 4 : 2, first.Attributes().Count());
        if (unit)
        {
            Assert.Equal("m\"<", (string?)first.Attribute("SymbolLat"));
            Assert.Equal(207, remote.ParameterLog.Single()["Resource"]);
            Assert.Empty(local.CommandLog);
        }
        else
        {
            Assert.Equal(2, remote.ParameterLog.Single()["RootCount"]);
            Assert.Contains("ORDER BY r.L", Assert.Single(remote.CommandLog));
            Assert.Single(local.CommandLog);
        }
    }

    /// <summary>Не запрашивает широкий список при ошибке в обязательном фильтре.</summary>
    [Theory]
    [InlineData(true,"resource=1:2,2:2;11")]
    [InlineData(true,"resource=0")]
    [InlineData(true,"resource=")]
    [InlineData(true,"id=1:2;0")]
    [InlineData(false,"root=100:16;3&bad=1")]
    [InlineData(false,"root=100:16;3&resourceRoot=200")]
    [InlineData(false,"_resourceRoot=100,200")]
    [InlineData(false,"ids=1:2;4")]
    [InlineData(false,"search=x;999")]
    public async Task MalformedFilter(bool unit, string parameter)
    {
        using var remote = new ScriptedConnection(new(), false);
        using var db = Manager(remote);
        await Assert.ThrowsAsync<FormatException>(() => new ResourceServiceData(db, db).SearchAsync("1", parameter, unit, default));
        Assert.Empty(remote.CommandLog);
    }

    /// <summary>Код упаковки, код единицы и нулевая точность независимы.</summary>
    [Fact]
    public async Task FullInfoPreservesUnits()
    {
        static Dictionary<string,object?> Pack(int id, object unit) => Script.Row(("Id", 42),
            ("Name", "Услуга & \"тип\""), ("LatinName", "Service"), ("Scale", 0), ("IsService", true),
            ("UnitId", 7), ("UnitName", "Основная"), ("SymbolRus", "шт"), ("SymbolLat", "pcs"),
            ("ExtraId", id), ("ExtraUnitId", unit), ("ExtraScale", 0), ("ExtraName", "Блок"),
            ("ExtraRus", "<кг>"), ("ExtraLat", "kg"), ("Gross", 123));
        using var connection = new ScriptedConnection(new([Script.Rows(Pack(901,20), Pack(902,DBNull.Value)),
            Script.Rows(Script.Row(("Id",3),("IsService",false))), Script.Rows()]), false);
        using var db = Manager(connection);
        var service = new ResourceServiceData(db, db);
        var item = ReadInner(await service.FullInfoAsync(42,default));
        Assert.Equal("Resource", item.Name.LocalName);
        Assert.Equal("Услуга & \"тип\"", (string?)item.Attribute("Name"));
        Assert.Equal("", (string?)item.Attribute("Description"));
        Assert.Equal("True", (string?)item.Attribute("Usluga"));
        Assert.Equal("0", (string?)item.Attribute("UnitScale"));
        Assert.Equal(new[] {"Unit","ExUnit","ExUnit"}, item.Elements().Select(x => x.Name.LocalName));
        var extra = item.Elements("ExUnit").First();
        Assert.Equal("901", (string?)extra.Attribute("ID"));
        Assert.Equal("0", (string?)extra.Attribute("UnitScale"));
        Assert.Equal("20", (string?)extra.Element("Unit")!.Attribute("ID"));
        Assert.Equal("<кг>", (string?)extra.Element("Unit")!.Attribute("SymbolRus"));
        Assert.Empty(item.Elements("ExUnit").Last().Elements());
        Assert.DoesNotContain("Gross",item.ToString());
        var root = ReadInner(await service.FullInfoAsync(3,default));
        Assert.Equal("False", (string?)root.Attribute("Usluga"));
        Assert.Empty(root.Elements());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.FullInfoAsync(99,default));
    }

    /// <summary>Подпись не кеширует пропуски и не маскирует ошибку хранилища.</summary>
    [Fact]
    public async Task CaptionHandlesAbsenceAndFailure()
    {
        using var connection = new ScriptedConnection(new([Script.Rows(), new() { Exception = new InvalidOperationException("db") },
            Script.Rows(Script.Row(("Name","Рус & \"газ\""))), Script.Rows(Script.Row(("Name","")))]),false);
        using var db = Manager(connection);
        var service = new ResourceServiceData(db,db);
        Assert.Equal("#42",await service.CaptionAsync(42,default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CaptionAsync(42,default));
        Assert.Equal("Рус & \"газ\"",await service.CaptionAsync(42,default));
        Assert.Equal("",await service.CaptionAsync(42,default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.CaptionAsync(0,default));
        Assert.Equal(4,connection.CommandLog.Count);
    }

    /// <summary>Валюты в порядке источника, без кодов классификатора и подставных строк.</summary>
    [Fact]
    public async Task CurrencyShapeAndOrder()
    {
        using var connection = new ScriptedConnection(new([Script.Rows(
            Script.Row(("Id",3),("Name","Я"),("SymbolRus","Я"),("OKV",12)),
            Script.Row(("Id",2),("Name","А"),("SymbolRus","А"),("OKV",43))), Script.Rows()]),false);
        using var db = Manager(connection);
        var service = new ResourceServiceData(db,db);
        var root = ReadInner(await service.CurrenciesAsync(default));
        Assert.Equal("CurrencyList",root.Name.LocalName);
        Assert.Equal(new[] {3,2},root.Elements("Currency").Select(x => (int)x.Attribute("ID")!));
        Assert.Equal("Я",(string?)root.Elements().First().Attribute("Symbol"));
        Assert.DoesNotContain("OKV",root.ToString());
        Assert.Contains("INNER JOIN dbo.ЕдиницыИзмерения",connection.CommandLog.First());
        Assert.Contains("ORDER BY r.L",connection.CommandLog.First());
        Assert.Empty(ReadInner(await service.CurrenciesAsync(default)).Elements());
    }
}
