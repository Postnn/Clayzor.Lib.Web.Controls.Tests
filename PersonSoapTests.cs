using System.Data;
using System.Data.Common;
using System.Security.Claims;
using System.Text;
using System.Xml.Linq;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.DBSelect.Persons;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>SOAP Persons, изолированные контексты HTTP и SQL без зарегистрированного маршрута.</summary>
public sealed partial class PersonSoapTests
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Ns = "http://tempuri.org/";

    /// <summary>Сопоставление колонок штатной модели.</summary>
    public PersonSoapTests() => DapperColumnMapper.Initialize();

    private static ScriptEntry EmployeeResponse(DbCommand command, int employeeId) =>
        command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
            ? Script.Rows(Script.Row(("КодСотрудника", employeeId), ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)))
            : Script.Rows();

    private static async Task<XElement?> Invoke(string method, ScriptedConnection connection,
        (string Name, object Value)[] input, int status = 200, string? action = null,
        bool authenticated = true, bool known = true, ScriptedConnection? documents = null, int employeeId = 4)
    {
        using var users = new ScriptedConnection(new(), false) { Respond = cmd => known ? EmployeeResponse(cmd, employeeId) : Script.Rows() };
        using var usersDb = new DbManager("Server=fixture", null, () => users);
        using var personsDb = new DbManager("Server=fixture", null, () => connection);
        using var docsDb = new DbManager("Server=fixture", null, () => documents ?? throw new InvalidOperationException());
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        if (authenticated)
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, $"DOMAIN\\fixture{employeeId}")], "fixture"));
        context.Request.Method = "POST";
        context.Request.Path = "/srv.asmx";
        context.Request.ContentType = "text/xml; charset=utf-8";
        context.Request.Headers["SOAPAction"] = "\"http://tempuri.org/" + (action ?? method) + "\"";
        var body = new XElement(Soap + "Envelope", new XElement(Soap + "Body",
            new XElement(Ns + method, input.Select(p => new XElement(Ns + p.Name, p.Value)))));
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body.ToString()));
        context.Response.Body = new MemoryStream();
        var response = await PersonSoapAdapter.HandleAsync(context, usersDb, personsDb, docsDb, default);
        await response.ExecuteAsync(context);
        Assert.Equal(status, context.Response.StatusCode);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        if (status is 401 or 403) return null;
        context.Response.Body.Position = 0;
        var raw = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Contains(status == 200 ? "<" + method + "Response " : "<soap:Fault>", raw);
        var envelope = XElement.Parse(raw);
        Assert.Equal(Soap + "Envelope", envelope.Name);
        var result = Assert.Single(envelope.Element(Soap + "Body")!.Elements());
        Assert.Equal(status == 200 ? Ns + (method + "Response") : Soap + "Fault", result.Name);
        Assert.DoesNotContain("fixture", raw);
        foreach (var sql in connection.CommandLog.Where(x => x.Contains("@Actor")))
        {
            using var reader = new StringReader(sql);
            _ = new Microsoft.SqlServer.TransactSql.ScriptDom.TSql100Parser(true).Parse(reader, out var errors);
            Assert.Empty(errors);
        }
        return result;
    }

    private static Dictionary<string, object?> Face(int id) =>
        Script.Row(("КодЛица", id), ("Кличка", $"А <Б> & \"{id}\""), ("ИНН", $"00{id}"));

    private static async Task<XElement> Search(ScriptedConnection connection, string text, string parameters)
    {
        var response = await Invoke("Search", connection, [("searchText", text), ("searchParams", parameters)]);
        var field = Assert.Single(response!.Elements());
        Assert.Equal(Ns + "SearchResult", field.Name);
        Assert.Empty(field.Elements());
        var root = XElement.Parse(field.Value);
        Assert.Equal("SearchResult", root.Name);
        Assert.Equal(["Name", "INN"], root.Elements("Column").Select(x => (string?)x.Attribute("name")));
        return root;
    }

    /// <summary>S01-A/C. Одна выборка, независимые границы сетки, подсказки и XML.</summary>
    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(12)]
    [InlineData(13)]
    public async Task ThreeSearchLimits(int count)
    {
        var items = Enumerable.Range(1, count).Select(Face).ToArray();
        using var db = new ScriptedConnection(new([
            new ScriptEntry { ReaderFactory = () =>
            {
                var total = new DataTable();
                total.Columns.Add("Total", typeof(int));
                total.Rows.Add(count);
                var rows = new DataTable();
                rows.Columns.Add("КодЛица", typeof(int));
                rows.Columns.Add("Кличка", typeof(string));
                rows.Columns.Add("ИНН", typeof(string));
                foreach (var item in items) rows.Rows.Add(item["КодЛица"], item["Кличка"], item["ИНН"]);
                return new DataTableReader([total, rows]);
            } },
            Script.Rows(items.Take(10).ToArray()), Script.Rows(items)]), false);
        using var manager = new DbManager("Server=fixture", null, () => db);
        var web = await PersonSearchData.SearchAsync(manager, new PersonSearchQuery { Search = "А" },
            new PersonSearchPageRequest(1, 30, PersonSearchSortField.Nickname, false));
        Assert.Equal(count, web.TotalCount);
        Assert.Equal(count, web.Rows.Count);
        Assert.Same(DBNull.Value, db.ParameterLog[0]["PersonSelectTop"]);
        var hint = await new PersonSelectDataSource(manager).SearchAsync(new() { SearchText = "А", Limit = 9 });
        Assert.Equal(9, hint.Items.Count);
        Assert.Equal(count > 9, hint.HasMore);
        Assert.Equal(10, db.ParameterLog[1]["PersonSelectTop"]);
        var xml = await Search(db, "А", "header=А <Б>&footer=Ещё");
        Assert.Equal(count > 12, (bool)xml.Attribute("showAdvancedSearchRow")!);
        Assert.Equal(count > 12 ? 0 : count, xml.Elements("Row").Count());
        Assert.Equal(13, db.ParameterLog[2]["Take"]);
        Assert.Equal("А <Б>", (string?)xml.Attribute("caption"));
        if (count < 13) Assert.Equal(items[0]["Кличка"], (string?)xml.Element("Row")!.Attribute("Name"));
    }

    /// <summary>S01-A. Обязательное ограничение не расширяется рекомендациями.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(13)]
    public async Task HardLimit(int count)
    {
        using var db = new ScriptedConnection(new([Script.Rows(Enumerable.Range(1, count).Select(Face).ToArray())]), false);
        var ids = string.Join(",", Enumerable.Range(1, 13));
        var xml = await Search(db, "001", "idlimit=" + ids + "&idrecommended=90&footer=Еще");
        Assert.Null(xml.Attribute("advancedSearchRowCaption"));
        Assert.Equal(count == 0, (bool)xml.Attribute("showAdvancedSearchRow")!);
        Assert.Equal(count, xml.Elements("Row").Count());
        var args = Assert.Single(db.ParameterLog);
        Assert.Equal(true, args["Limited"]);
        Assert.Equal("001", args["Text"]);
        Assert.Equal(1, args["Code"]);
        Assert.Equal(13, args["Ids13"]);
    }

    /// <summary>S01-B. Направление связи, непустая рекомендация и резерв.</summary>
    [Theory]
    [InlineData(21, 1, true)]
    [InlineData(22, 2, false)]
    public async Task Recommended(int type, int direction, bool found)
    {
        using var db = new ScriptedConnection(new([found ? Script.Rows(Face(7)) : Script.Rows(), Script.Rows(Face(42))]), false);
        var xml = await Search(db, "А", $"personlink=8&personlinktype={type}&idrecommended=7&personarea=2&personvalidat=20240229&persontunion=1");
        Assert.Equal(found ? 7 : 42, (int)xml.Element("Row")!.Attribute("ID")!);
        Assert.Equal(!found, (bool)xml.Attribute("showAdvancedSearchRow")!);
        Assert.Equal(found ? 1 : 2, db.CommandLog.Count);
        Assert.All(db.ParameterLog, args =>
        {
            Assert.Equal(direction, args["Direction"]);
            Assert.Equal(2, args["Relation"]);
            Assert.Equal(new DateTime(2024, 2, 29), args["ValidAt"]);
            Assert.Equal(true, args["UnionOnly"]);
            Assert.Equal(2, args["Area"]);
            Assert.Equal(4, args["Actor"]);
        });
        if (!found) Assert.Equal(false, db.ParameterLog[1]["Limited"]);
    }

    /// <summary>Неизвестный метод, противоречивый запрос и отказ доступа не читают лица.</summary>
    [Fact]
    public async Task RejectBeforeReading()
    {
        using var db = new ScriptedConnection(new(), false);
        (string, object)[] args = [("searchText", "А"), ("searchParams", "idlimit=1,x")];
        await Invoke("Search", db, args, 401, authenticated: false);
        await Invoke("Search", db, args, 403, known: false);
        await Invoke("Search", db, args, 500);
        await Invoke("Search", db, args, 500, action: "SearchBIK");
        await Invoke("GetSQL_PersonLink", db, [], 500);
        Assert.Empty(db.CommandLog);
    }

    /// <summary>S02/S03. Разные поля, четыре фильтра, строковый префикс и полный счётчик.</summary>
    [Theory]
    [InlineData("SearchBIK", "001", 0)]
    [InlineData("SearchBIK", "001", 1)]
    [InlineData("SearchBIK", "001", 2)]
    [InlineData("SearchSWIFT", " AB ", 2)]
    [InlineData("SearchSWIFT", "ab01", 1)]
    [InlineData("SearchSWIFT", "", 15)]
    public async Task BankPrefix(string method, string prefix, int count)
    {
        using var db = new ScriptedConnection(new([Script.Rows(Script.Row(("Matches", count), ("Id", count == 1 ? 7 : 0)))]), false);
        var response = await Invoke(method, db, [("searchText", prefix),
            ("searchParams", "personcheck=1&persontype=1&personallbproject=1&personexcept=42")]);
        Assert.Equal([Ns + (method + "Result"), Ns + "id"], response!.Elements().Select(x => x.Name));
        Assert.Equal(count, (int)response.Elements().First());
        Assert.Equal(count == 1 ? 7 : 0, (int)response.Elements().Last());
        var args = Assert.Single(db.ParameterLog);
        Assert.Equal(method == "SearchSWIFT", args["Swift"]);
        Assert.Equal(42, args["Excluded"]);
        Assert.Equal(1, args["Verified"]);
        Assert.Equal(true, args["Project"]);
        Assert.Equal(1, args["Kind"]);
        Assert.Equal(prefix, args["Text"]);
        Assert.Contains("fn_SplitWords", Assert.Single(db.CommandLog));
    }

    /// <summary>S04. Внешний идентификатор не заменяет псевдоним или сотрудника.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Кириллица & \"Б\"")]
    [InlineData("12345678901234567890123456789012345678901234567890")]
    public async Task Caption(string? name)
    {
        using var db = new ScriptedConnection(new([name is null ? Script.Rows() : Script.Rows(Script.Row(("Value", name)))]), false);
        var result = await Invoke("GetCaption", db, [("id", 72)]);
        Assert.Equal(string.IsNullOrEmpty(name) ? "#72" : name, (string?)result!.Element(Ns + "GetCaptionResult"));
        Assert.Equal(72, Assert.Single(db.ParameterLog)["Id"]);
        Assert.Contains("varchar(50)", Assert.Single(db.CommandLog));
    }

    /// <summary>S05. Настройки документа на DS_doc не смешиваются с контекстом сотрудника.</summary>
    [Fact]
    public async Task DocumentContext()
    {
        using var db = new ScriptedConnection(new(), false);
        foreach (var (actor, ids, expected) in new (int, int[], string)[]
            { (4, [], ""), (4, [17], "17"), (5, [82], "82"), (4, [17, 18], ""), (4, [18], "18") })
        {
            using var doc = new ScriptedConnection(new([Script.Rows(ids.Select(id => Script.Row(("Value", id.ToString()))).ToArray())]), false);
            var result = await Invoke("GetPersonID", db, [], documents: doc, employeeId: actor);
            Assert.Equal(expected, (string?)result!.Element(Ns + "GetPersonIDResult"));
            Assert.Contains("vwНастройки", Assert.Single(doc.CommandLog));
            Assert.Equal(actor, Assert.Single(doc.ParameterLog)["Actor"]);
        }
        Assert.Empty(db.CommandLog);
    }

    /// <summary>Ошибку чтения не выдаём за пустой результат или ноль.</summary>
    [Theory]
    [InlineData("Search")]
    [InlineData("SearchBIK")]
    [InlineData("SearchSWIFT")]
    [InlineData("GetCaption")]
    [InlineData("GetPersonID")]
    public async Task ReadFailure(string method)
    {
        (string, object)[] inputs = method switch
        {
            "GetPersonID" => [],
            "GetCaption" => [("id", 3)],
            _ => [("searchText", "01"), ("searchParams", "")]
        };
        using var db = new ScriptedConnection(new([Script.Error(SqlExceptionFactory.Create(207, "fixture"))]), false);
        await Invoke(method, db, inputs, 403, known: false);
        Assert.Empty(db.CommandLog);
        var result = await Invoke(method, db, inputs, 500, documents: db);
        Assert.Equal("soap:Server", (string?)result!.Element("faultcode"));
        Assert.Single(db.CommandLog);
    }

    /// <summary>Два банка на одной фикстуре. Исключение и смена поля меняют счётчик и id.</summary>
    [Theory]
    [InlineData("SearchBIK", "001", "", 2, 0)]
    [InlineData("SearchBIK", "001", "personexcept=42", 1, 7)]
    [InlineData("SearchSWIFT", " AB ", "", 2, 0)]
    [InlineData("SearchSWIFT", "AB", "personexcept=7", 1, 42)]
    [InlineData("SearchSWIFT", "001", "", 0, 0)]
    [InlineData("SearchSWIFT", "ab01", "", 1, 7)]
    [InlineData("SearchSWIFT", "", "", 2, 0)]
    public async Task ExcludeBank(string method, string prefix, string filters, int expected, int id)
    {
        using var db = new ScriptedConnection(new(), false)
        {
            Respond = cmd =>
            {
                var banks = new[] { (Id: 7, Bik: "00101", Swift: "AB01"), (Id: 42, Bik: "00102", Swift: "AB02") };
                object? Get(string key) => cmd.Parameters.Cast<DbParameter>().Single(p => p.ParameterName == key).Value;
                var text = ((string)Get("Text")!).Trim();
                var matches = banks.Where(b => !Equals(b.Id, Get("Excluded")) &&
                    ((bool)Get("Swift")! ? b.Swift : b.Bik).StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToArray();
                return Script.Rows(Script.Row(("Matches", matches.Length), ("Id", matches.Length == 1 ? matches[0].Id : 0)));
            }
        };
        var xml = await Invoke(method, db, [("searchText", prefix), ("searchParams", filters)]);
        Assert.Equal(expected, (int)xml!.Elements().First());
        Assert.Equal(id, (int)xml.Elements().Last());
        var sql = Assert.Single(db.CommandLog);
        Assert.Contains("@Swift = 1 AND p.SWIFT LIKE @prefix", sql);
        Assert.Contains("@Swift = 0 AND p.БИК LIKE @prefix", sql);
        Assert.Contains("p.КодЛица <> @Excluded", sql);
        Assert.Contains("CASE WHEN COUNT(*) = 1 THEN MIN(p.КодЛица) ELSE 0 END", sql);
    }

    /// <summary>Неоднозначная скалярная подпись не выдаётся за отсутствие лица.</summary>
    [Fact]
    public async Task DuplicateCaptionFails()
    {
        using var db = new ScriptedConnection(new([Script.Rows(Script.Row(("Value", "А")), Script.Row(("Value", "Б")))]), false);
        await Invoke("GetCaption", db, [("id", 72)], 500);
    }
}
