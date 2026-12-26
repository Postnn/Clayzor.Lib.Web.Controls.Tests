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
    [InlineData("GetFullName")]
    [InlineData("GetType")]
    [InlineData("GetInn")]
    [InlineData("GetInfo")]
    [InlineData("GetContactInfo")]
    [InlineData("GetContactTypes")]
    [InlineData("RW_GetCaption")]
    [InlineData("RW_GetFormatCaption")]
    [InlineData("RW_Search")]
    [InlineData("IsCountryInCustomUnion")]
    [InlineData("Contact")]
    public async Task ReadFailure(string method)
    {
        (string, object)[] inputs = method switch
        {
            "GetPersonID" or "GetContactTypes" => [],
            "IsCountryInCustomUnion" => [("idCountry", 7)],
            "Contact" => [("АдресИндекс", ""), ("АдресОбласть", ""), ("АдресГород", ""), ("Адрес", ""), ("КодСтраны", 7)],
            "GetFullName" or "GetInfo" => [("id", 7), ("date", "")],
            "GetCaption" or "GetType" or "GetInn" or "GetContactInfo" or "RW_GetCaption" or "RW_GetFormatCaption" => [("id", 3)],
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

    /// <summary>S06. Граница полуоткрытого периода и неоднозначное название.</summary>
    [Theory]
    [InlineData("28.02.2024", "Предыдущее")]
    [InlineData("20240229", "Следующее")]
    [InlineData("2024-03-01", "#7")]
    [InlineData("2024-03-02", "#7")]
    [InlineData("2024-03-03", "#7")]
    [InlineData("2024-03-04", "Псевдоним ФЛ")]
    public async Task VersionName(string date, string expected)
    {
        using var db = new ScriptedConnection(new(), false)
        {
            Respond = command =>
            {
                var day = (DateTime)command.Parameters.Cast<DbParameter>().Single(x => x.ParameterName == "Day").Value!;
                var row = Script.Row(("FullName", day.Day == 28 ? "Предыдущее" : "Следующее"));
                return day.Day switch
                {
                    1 => Script.Rows(), 2 => Script.Rows(row, row), 3 => Script.Rows(Script.Row(("FullName", ""))),
                    4 => Script.Rows(Script.Row(("FullName", "Псевдоним ФЛ"))), _ => Script.Rows(row)
                };
            }
        };
        var xml = await Invoke("GetFullName", db, [("id", 7), ("date", date)]);
        Assert.Equal(expected, (string?)xml!.Element(Ns + "GetFullNameResult"));
        var sql = Assert.Single(db.CommandLog);
        Assert.Contains("NULLIF(j.КраткоеНазваниеРус,''),j.КраткоеНазваниеЛат", sql);
        Assert.Contains("j.От <= @Day AND j.До > @Day", sql);
        Assert.Contains("n.От <= @Day AND n.До > @Day", sql);
    }

    /// <summary>S07–S08. Значения из представления, отсутствие записи, пустая строка и резерв.</summary>
    [Theory]
    [InlineData("GetType", 1, "1")]
    [InlineData("GetType", 2, "2")]
    [InlineData("GetType", null, "-1")]
    [InlineData("GetInn", "001234", "001234")]
    [InlineData("GetInn", "12345678901234567890123456789012345678901234567890", "12345678901234567890123456789012345678901234567890")]
    [InlineData("GetInn", "", "")]
    [InlineData("GetInn", "-1", "#7")]
    [InlineData("GetInn", null, "#7")]
    public async Task Scalar(string method, object? value, string expected)
    {
        using var db = new ScriptedConnection(new([value == null ? Script.Rows() : Script.Rows(Script.Row(("Value", value)))]), false);
        var xml = await Invoke(method, db, [("id", 7)]);
        Assert.Equal(expected, (string?)xml!.Element(Ns + (method + "Result")));
        Assert.Contains(method == "GetType" ? "CONVERT(int,ТипЛица)" : "ISNULL(ИНН,'-1')", Assert.Single(db.CommandLog));
    }

    /// <summary>S09. Все семь выходов без поля Result, включая отсутствие карточки и пересечение.</summary>
    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "")]
    [InlineData(1, "Latin")]
    [InlineData(1, "Физлицо")]
    [InlineData(2, "Дубликат")]
    public async Task Info(int count, string address)
    {
        var row = Script.Row(("FullName", "Лицо"), ("Inn", "001"), ("CorAccount", "002"),
            ("Bik", "003"), ("BProject", "0"), ("Kpp", address == "" ? "" : "04"), ("JAddress", address));
        using var db = new ScriptedConnection(new([Script.Rows(Enumerable.Repeat(row, count).ToArray())]), false);
        var xml = await Invoke("GetInfo", db, [("id", 7), ("date", "2024-02-29")]);
        Assert.Equal(["fullName", "inn", "corAccount", "bik", "bProject", "kpp", "jAddress"],
            xml!.Elements().Select(x => x.Name.LocalName));
        string[] expected = count == 1 ? ["Лицо", "001", "002", "003", "0", address == "" ? "" : "04", address]
            : ["#7", "", "", "", "", "", ""];
        Assert.Equal(expected, xml.Elements().Select(x => x.Value));
        Assert.Equal(new DateTime(2024, 2, 29), Assert.Single(db.ParameterLog)["Day"]);
        var sql = Assert.Single(db.CommandLog);
        Assert.Contains("AND j.От <= @Day AND j.До > @Day", sql);
        Assert.Contains("AND n.От <= @Day AND n.До > @Day", sql);
        Assert.Contains("j.АдресЮридическийЛат", sql);
        Assert.Contains("n.АдресЮридическийЛат", sql);
    }

    /// <summary>S10. Контакты обрабатываются в порядке источника.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Contacts(bool any)
    {
        static Dictionary<string, object?> Row(int k, string v) => Script.Row(("Kind", k), ("Value", v));
        using var db = new ScriptedConnection(new([any ? Script.Rows(Row(13, ""), Row(20, "002"), Row(5, "Чужой"),
            Row(13, "Первый"), Row(20, "001"), Row(13, "Другой")) : Script.Rows()]), false);
        var xml = await Invoke("GetContactInfo", db, [("id", 7)]);
        Assert.Equal(["workPhones", "postAddress"], xml!.Elements().Select(x => x.Name.LocalName));
        Assert.Equal(any ? "002, 001" : "", xml.Elements().First().Value);
        Assert.Equal(any ? "Первый" : "", xml.Elements().Last().Value);
        Assert.DoesNotContain("ORDER BY", Assert.Single(db.CommandLog));
    }

    /// <summary>S11. Разбор пар без завершающего разделителя.</summary>
    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "20;Телефон")]
    [InlineData(2, "20;Телефон;13;Адрес")]
    public async Task ContactTypes(int count, string expected)
    {
        var rows = new[] { Script.Row(("Kind", 20), ("Value", "Телефон")), Script.Row(("Kind", 13), ("Value", "Адрес")) };
        using var db = new ScriptedConnection(new([Script.Rows(rows.Take(count).ToArray())]), false);
        var xml = await Invoke("GetContactTypes", db, []);
        var value = xml!.Element(Ns + "GetContactTypesResult")!.Value;
        Assert.Equal(expected, value);
        var pairs = value.Split(';', StringSplitOptions.RemoveEmptyEntries).Chunk(2).ToArray();
        Assert.Equal(count, pairs.Length);
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(rows[i]["Kind"], int.Parse(pairs[i][0]));
            Assert.Equal(rows[i]["Value"], pairs[i][1]);
        }
    }

    /// <summary>S12–S13. Внешний ключ МПС и результат форматирования SQL.</summary>
    [Theory]
    [InlineData(42, "Тест", false)]
    [InlineData(77, "Тест", false)]
    [InlineData(77, "", false)]
    [InlineData(77, null, false)]
    [InlineData(42, "Тест(000042)", true)]
    [InlineData(123456, "Тест(123456)", true)]
    [InlineData(42, "(000042)", true)]
    [InlineData(1234567, "Тест(******)", true)]
    [InlineData(77, null, true)]
    [InlineData(77, "123456789012345678901234567890123456789012345678901234567890", false)]
    public async Task Station(int id, string? sqlValue, bool formatted)
    {
        using var db = new ScriptedConnection(new([sqlValue is null ? Script.Rows() : Script.Rows(Script.Row(("Alias", sqlValue)))]), false);
        var method = formatted ? "RW_GetFormatCaption" : "RW_GetCaption";
        var xml = await Invoke(method, db, [("id", id)]);
        Assert.Equal(string.IsNullOrEmpty(sqlValue) ? $"#{id}" : sqlValue, xml!.Element(Ns + (method + "Result"))!.Value);
        var args = Assert.Single(db.ParameterLog);
        Assert.Equal(id, args["Id"]);
        Assert.Equal(formatted, args["Formatted"]);
        var sql = Assert.Single(db.CommandLog);
        Assert.Contains("varchar(60)", sql);
        Assert.Contains("REPLACE(STR(КодМПС,6),' ','0')", sql);
        Assert.Contains("КодМПС = @Id", sql);
    }

    /// <summary>S14. Фильтры дороги и списка остаются в цифровой и резервной ветвях.</summary>
    [Theory]
    [InlineData("Тест", "rwstationroad=-1", 50, 50)]
    [InlineData("Тест", "rwstationroad=-1", 51, 50)]
    [InlineData("Тест", "rwstationroad=1", 2, 1)]
    [InlineData("000002", "rwstationroad=1&idlimit=1,2", 2, 0)]
    [InlineData("000002", "rwstationroad=2&idlimit=2", 2, 1)]
    [InlineData("000002", "rwstationroad=2&idlimit=1&idrecommended=2", 2, 0)]
    [InlineData("Нет", "rwstationroad=1&idrecommended=1,2", 2, 1)]
    public async Task Rails(string text, string parameters, int count, int expected)
    {
        using var db = new ScriptedConnection(new(), false)
        {
            Respond = cmd =>
            {
                var args = cmd.Parameters.Cast<DbParameter>().ToDictionary(p => p.ParameterName, p => p.Value);
                var ids = args.Where(p => p.Key.StartsWith("Ids") && p.Value is int).Select(p => (int)p.Value!).ToArray();
                var rows = Enumerable.Range(1, count).Where(i => ((int)args["RailWay"]! == -1 || Equals(args["RailWay"], i % 2 == 1 ? 1 : 2))
                    && (!(bool)args["Limited"]! || ids.Contains(i))
                    && ((bool)args["Fallback"]! || (args["Code"] is int code ? i == code : Equals(args["Text"], "Тест"))))
                    .Take((int)args["Take"]!)
                    .Select(i => Script.Row(("Code", i), ("Station", "Тест & К"), ("Road", i % 2 == 1 ? "А" : "Б")));
                return Script.Rows(rows.ToArray());
            }
        };
        var xml = await Invoke("RW_Search", db, [("searchText", text), ("searchParams", parameters + "&header=Заголовок&footer=Еще")]);
        var root = XElement.Parse(xml!.Element(Ns + "RW_SearchResult")!.Value);
        Assert.Equal("Заголовок", (string?)root.Attribute("caption"));
        Assert.Equal(parameters.Contains("idlimit") ? null : "Еще", (string?)root.Attribute("advancedSearchRowCaption"));
        Assert.Equal(text == "Нет" || expected == 0, (bool)root.Attribute("showAdvancedSearchRow")!);
        Assert.Equal(["KodMps", "StantsiyaZhD", "ZheleznayaDoroga"], root.Elements("Column").Select(x => x.Attribute("name")!.Value));
        Assert.Equal(expected, root.Elements("Row").Count());
        Assert.All(root.Elements("Row"), x =>
        {
            Assert.Equal(x.Attribute("ID")!.Value, x.Attribute("KodMps")!.Value);
            Assert.Equal("Тест & К", x.Attribute("StantsiyaZhD")!.Value);
            if (text == "000002") Assert.Equal(2, (int)x.Attribute("ID")!);
            if (parameters.StartsWith("rwstationroad=1")) Assert.Equal("А", x.Attribute("ZheleznayaDoroga")!.Value);
            if (parameters.StartsWith("rwstationroad=2")) Assert.Equal("Б", x.Attribute("ZheleznayaDoroga")!.Value);
        });
        Assert.Equal(text == "Нет" ? 2 : 1, db.CommandLog.Count);
        Assert.All(db.CommandLog, sql =>
        {
            Assert.Contains("ORDER BY st.СтанцияЖД, rw.ЖелезнаяДорога", sql);
            Assert.Contains("st.КодМПС IN", sql);
            Assert.Contains("st.КодЖелезнойДороги = @RailWay", sql);
            Assert.Contains("TOP (@Take)", sql);
        });
    }

    /// <summary>S14. Смешанный ввод не превращается в запрос всех станций.</summary>
    [Fact]
    public async Task MixedCode()
    {
        using var db = new ScriptedConnection(new(), false);
        await Invoke("RW_Search", db, [("searchText", "А12"), ("searchParams", "")], 500);
        Assert.Empty(db.CommandLog);
    }

    /// <summary>S15. Счётчик остаётся числом.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task UnionCount(int count)
    {
        using var db = new ScriptedConnection(new([Script.Rows(Script.Row(("Count", count)))]), false);
        var xml = await Invoke("IsCountryInCustomUnion", db, [("idCountry", 77)]);
        Assert.Equal(count, (int)xml!.Element(Ns + "IsCountryInCustomUnionResult")!);
        Assert.Contains("COUNT(*)", Assert.Single(db.CommandLog));
        Assert.Equal(77, Assert.Single(db.ParameterLog)["Id"]);
    }

    /// <summary>S16. Два независимых формата чтения адреса, без записи.</summary>
    [Theory]
    [InlineData("001234", "Город", 188)]
    [InlineData("", "Gorod", 188)]
    [InlineData("", "", 0)]
    public async Task Address(string zip, string city, int country)
    {
        const string address = "Дом А & Б";
        using var db = new ScriptedConnection(new([Script.Rows(Script.Row(("Value", address)))]), false);
        var xml = await Invoke("Contact", db, [("АдресИндекс", zip), ("АдресОбласть", ""), ("АдресГород", city),
            ("Адрес", address), ("КодСтраны", country)]);
        Assert.Equal(address, (string?)xml!.Element(Ns + "ContactResult"));
        Assert.Contains("fn_Контакт(@АдресИндекс, @АдресОбласть, @АдресГород, '', @Адрес, @КодСтраны, 0)", Assert.Single(db.CommandLog));
        var args = Assert.Single(db.ParameterLog);
        Assert.Equal(zip, args["АдресИндекс"]);
        Assert.Equal(address, args["Адрес"]);
        Assert.Equal(city, args["АдресГород"]);
        Assert.Equal(country, args["КодСтраны"]);
        Assert.Equal("", args["АдресОбласть"]);
        using var web = new ScriptedConnection(new([Script.Rows(Script.Row(("Value", "Город, " + address)))]), false);
        using var manager = new DbManager("Server=fixture", null, () => web);
        var value = await PersonContactData.ComputeTextAsync(manager, new PersonContact
        {
            ContactTypeId = 13, Zip = zip, CountryId = country, CityName = city, CityNameRus = "Город", Address = address
        });
        Assert.Equal("Город, " + address, value);
        Assert.Contains("fn_Лица_ФормированиеКонтакта", Assert.Single(web.CommandLog));
        Assert.Equal("Город", Assert.Single(web.ParameterLog)["CityNameRus"]);
    }

    /// <summary>Пропущенный необязательный аргумент даты означает локальный день сервера.</summary>
    [Theory]
    [InlineData("GetFullName")]
    [InlineData("GetInfo")]
    public async Task MissingDate(string method)
    {
        using var db = new ScriptedConnection(new([Script.Rows()]), false);
        var before = DateTime.Today;
        await Invoke(method, db, [("id", 7)]);
        Assert.InRange((DateTime)Assert.Single(db.ParameterLog)["Day"]!, before, DateTime.Today);
    }
}
