using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Kesco.App.Web.Users.Services;
using Microsoft.AspNetCore.WebUtilities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using System.Security.Claims;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки адресации V4 и обязательных полей замещения.</summary>
public class UsersDialogTests
{
    /// <summary>Календарные границы и порядок фокуса.</summary>
    [Fact]
    public void ReplacementValidation()
    {
        var row = new EmployeeReplacement { EmployeeId = 42 };
        Assert.Equal("StartDate", row.Validate()?.Field);
        row.StartDate = new DateTime(2026, 12, 31, 23, 59, 0);
        Assert.Equal("ReturnDate", row.Validate()?.Field);
        row.ReturnDate = row.StartDate.Value.Date.AddDays(1);
        Assert.Equal("DeputyId", row.Validate()?.Field);
        row.DeputyId = 42;
        Assert.Equal("DocumentId", row.Validate()?.Field);
        row.DocumentId = 9;
        Assert.Equal("Notes", row.Validate()?.Field);
        row.Notes = "Отпуск";
        Assert.Equal("DeputyId", row.Validate()?.Field);
        row.DeputyId = 43;
        foreach (var days in new[] { -1, 0, 1, 30, 31 })
        {
            row.ReturnDate = row.StartDate.Value.Date.AddDays(days);
            Assert.Equal(days is 1 or 30, row.Validate() == null);
        }
    }

    /// <summary>Изоляция вкладок и однократное выполнение команд.</summary>
    [Fact]
    public async Task DialogTransport()
    {
        var registry = new ClayDialogRegistry(TimeProvider.System);
        var received = new List<ClayDialogMessage>();
        string Open() => registry.Register("owner", "field", "grid", m => { received.Add(m); return Task.CompletedTask; });
        var a = Open();
        var b = Open();
        async Task<int> Post(string key, string control, string value, string command = "", string client = "")
        {
            var c = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner")], "test")) };
            c.Request.Method = "POST";
            c.Request.ContentType = "application/x-www-form-urlencoded";
            c.Request.Form = new FormCollection(new Dictionary<string, StringValues> {
                ["callbackKey"] = key, ["control"] = control, ["value"] = value, ["command"] = command,
                ["clientname"] = client, ["multiReturn"] = "2", ["escaped"] = "1", ["valueText"] = "%u0418%u0432%u0430%u043D" });
            var result = await ClayDialogResult.HandleAsync(c, registry, new ConfigurationBuilder().Build(), NullLogger<ClayDialogRegistry>.Instance, default);
            return (result as IStatusCodeHttpResult)?.StatusCode ?? 200;
        }
        Assert.False(await registry.DeliverAsync("other", a, new("focus", "field")));
        Assert.False(await registry.DeliverAsync("owner", a, new("GridRefresh", "other")));
        Assert.True(await registry.DeliverAsync("owner", a, new("GridRefresh", "grid")));
        Assert.Equal("GridRefresh", Assert.Single(received).Kind);
        Assert.Equal(200, await Post(a, "window", "", "refreshForce"));
        Assert.Equal(200, await Post(a, "window", "", "error"));
        Assert.Equal(200, await Post(a, "field", "", client: "test"));
        Assert.Equal(200, await Post(a, "field", """[{"value":"0","label":""}]"""));
        Assert.Equal("select", received.Last().Kind);
        Assert.Equal("Иван", received.Last().ValueText);
        Assert.True(received.Last().Multiple);
        Assert.Equal(404, await Post(a, "field", "0"));
        Assert.Equal(200, await Post(b, "field", "0"));
        Assert.Equal("focus", received.Last().Kind);
        var k = Open();
        Assert.Equal(200, await Post(k, k, "1", "checksimilar"));
        Assert.Equal("checksimilar", received.Last().Kind);
        var close = Open();
        Assert.Equal(200, await Post(close, "window", "", "pageclose"));
        Assert.Equal(404, await Post(close, "field", "0"));
    }

    /// <summary>Проверки F05 без изменения реальных рабочих мест.</summary>
    [Fact]
    public void WorkplaceDecisions()
    {
        const string group = "<GroupId>4</GroupId><GroupName>Смена А</GroupName>";
        const string peer = "<Occupant><Id>3</Id><Name>Петров</Name><PersonId>32</PersonId></Occupant>";
        const string other = "<Occupant><Id>5</Id><Name>Смена Б</Name></Occupant>";
        EmployeeWorkplace State(string body, int? source = 1, int? target = 2) =>
            (EmployeeWorkplace)Activator.CreateInstance(typeof(EmployeeWorkplace),
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null, [$"<State><Employee>Иванов</Employee><PlaceType>1</PlaceType>{body}</State>", 42, source, target], null)!;
        Assert.True(State("", null, null).Check().Blocked);
        Assert.True(State("", 1, 1).Check().Unchanged);
        Assert.Null(State("", null).Check().Message);
        Assert.Contains("Петров", State(peer).Check().Message);
        Assert.Contains("Смена Б", State(other).Check().Message);
        Assert.True(State(group + other).Check().Blocked);
        Assert.Null(State(group + other.Replace(">5<", ">4<")).Check().Message);
        Assert.Contains("Смена А", State(group + peer).Check().Message);
        Assert.True(State("<Protected>1</Protected>").Check().Blocked);
        Assert.True(State("<Protected>1</Protected>", 1, null).Check().Blocked);
        Assert.Contains("Смена А", State(group + "<Place><Id>1</Id></Place>", 1, null).Check().Message);
        Assert.True(State("<Place><Id>2</Id></Place>", null).Check().Unchanged);
        Assert.False(State("<Place><Id>2</Id></Place>").Check().Unchanged);
    }

    /// <summary>Разные адреса F02 и C03, существующая строка запроса и кириллица.</summary>
    [Fact]
    public void DifferentRedirects()
    {
        var c = new DefaultHttpContext();
        c.Request.PathBase = "/Users";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["URI_person_form"] = "https://example.test/card?tab=1"
        }).Build();
        string PageUrl() => Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult>(
            UserRedirector.Page(c.Request, config)).Url;
        Assert.Equal("/Users/search", PageUrl());
        c.Request.QueryString = new QueryString("?id=");
        Assert.Equal("/Users/search", PageUrl());
        c.Request.QueryString = QueryString.Create("id", "42").Add("Foo", "Иван + Пётр");
        Assert.Equal("https://example.test/card?tab=1&employeeid=42", PageUrl());
        var url = UserRedirector.PersonUrl("https://example.test/card", c.Request.Query, 90);
        var query = QueryHelpers.ParseQuery(new Uri(url).Query);
        Assert.Equal("Иван + Пётр", query["foo"].ToString());
        Assert.Equal("90", query["id"].ToString());
        Assert.Equal("false", query["hideoldver"].ToString());
        Assert.Equal("/card?tab=1&employeeid=42", UserRedirector.PersonUrl("/card?tab=1",
            new QueryCollection(new Dictionary<string, StringValues> { ["id"]="42" }), null));
        c.Request.QueryString = new QueryString("?id=42&EmployeeId=91&HideOldVer=true");
        Assert.Contains("hideoldver=true", UserRedirector.PersonUrl("/card", c.Request.Query, 90));
        Assert.Equal("/card?employeeid=91&hideoldver=true", UserRedirector.PersonUrl("/card", c.Request.Query, null));
    }
    private sealed class DialogClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Сырые HTTP-формы V4, сигнал из безымянного аргумента, конкурирующие ответы и таймаут.</summary>
    [Fact]
    public async Task RawDialogRequests()
    {
        var clock = new DialogClock();
        var registry = new ClayDialogRegistry(clock);
        var results = new System.Collections.Concurrent.ConcurrentQueue<ClayDialogMessage>();
        string Open(string grid) => registry.Register("owner", "field", grid, message =>
        {
            results.Enqueue(message);
            return Task.CompletedTask;
        });
        var first = Open("employees");
        var second = Open("other");
        var config = new ConfigurationBuilder().Build();
        async Task<int> Send(string query, string? body = null, string owner = "owner")
        {
            var c = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, owner)], "test"))
            };
            c.Request.Scheme = "http";
            c.Request.Host = new HostString("localhost", 5022);
            c.Request.Method = body == null ? "GET" : "POST";
            c.Request.QueryString = new QueryString("?" + query);
            if (body != null)
            {
                c.Request.ContentType = "application/x-www-form-urlencoded";
                c.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
                c.Request.ContentLength = c.Request.Body.Length;
            }
            var result = await ClayDialogResult.HandleAsync(c, registry, config, NullLogger<ClayDialogRegistry>.Instance, default);
            Assert.Equal("no-store", c.Response.Headers.CacheControl.ToString());
            return (result as IStatusCodeHttpResult)?.StatusCode ?? 200;
        }
        string Signal(string key, string command = "GridRefresh") => "signal=1&" + Uri.EscapeDataString(
            System.Text.Json.JsonSerializer.Serialize(new { cmd = command, idp = key, gridId = "employees" }));
        Assert.Equal(200, await Send("version=1&" + Signal(first)));
        Assert.Empty(results);
        Assert.Equal(404, await Send(Signal(second)));
        Assert.Equal(404, await Send(Signal(first, "bad")));
        Assert.Equal(404, await Send(Signal(first), owner: "another"));
        Assert.Equal(200, await Send(Signal(first)));
        Assert.Equal("GridRefresh", Assert.Single(results).Kind);
        const string body = "control=field&escaped=1&multiReturn=1&value=%255B%257B%2522value%2522%253A%25221%2522%252C%2522label%2522%253A%2522%25u0418%2522%257D%255D";
        var statuses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ =>
            Task.Run(() => Send("callbackKey=" + first, body))));
        Assert.Equal(1, statuses.Count(x => x == 200));
        Assert.Equal(11, statuses.Count(x => x == 404));
        Assert.Equal(2, results.Count);
        Assert.Contains("И", results.Last().Value);
        Assert.False(results.Last().Multiple);
        Assert.Equal(404, await Send(Signal(first)));
        clock.Now = clock.Now.AddMinutes(30);
        Assert.Equal(404, await Send("callbackKey=" + second, body));
        Assert.Equal(2, results.Count);
    }
    /// <summary>Проверяет команды и параметры DbManager без записи на стенде.</summary>
    [Theory]
    [InlineData(0, false, "INSERT")]
    [InlineData(7, false, "UPDATE")]
    [InlineData(7, true, "DELETE")]
    public async Task ReplacementCommands(int id, bool delete, string verb)
    {
        DapperColumnMapper.Initialize();
        var actor = new ScriptEntry { Rows = [new() { ["КодСотрудника"] = 4, ["Сотрудник"] = "Оператор" }] };
        using var conn = new ScriptedConnection(new([actor, new() { Scalar = 1 }]), false);
        using var docs = new ScriptedConnection(new([new() { Rows = [new() { ["ok"] = 1 }] }]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => conn);
        using var documents = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => docs);
        var row = new EmployeeReplacement
        {
            Id = id, EmployeeId = 42, PersonId = 15, DeputyId = 33, DocumentId = 66,
            Notes = "Командировка", ChangedAt = id == 0 ? null : new DateTime(2026, 12, 1),
            StartDate = new DateTime(2026, 12, 17, 23, 45, 0), ReturnDate = new DateTime(2026, 12, 18)
        };
        Assert.Null(await row.SaveAsync(db, documents, "operator", 4, delete));
        Assert.Equal(2, conn.CommandLog.Count);
        var sql = conn.CommandLog.Last();
        Assert.Contains(verb + (delete ? " FROM" : "") + " dbo.ЗамещенияСотрудников", sql);
        Assert.Contains("fn_Подчинённые", sql);
        var args = conn.ParameterLog.Last();
        Assert.Equal(42, args["EmployeeId"]);
        Assert.Equal(4, args["ActorId"]);
        if (id > 0)
        {
            Assert.Equal(7, args["Id"]);
            Assert.Equal(row.ChangedAt, args["ChangedAt"]);
        }
        if (delete) Assert.Empty(docs.CommandLog);
        else
        {
            Assert.Equal(15, Assert.Single(docs.ParameterLog)["PersonId"]);
            Assert.Equal(row.StartDate.Value.Date, args["StartDate"]);
            Assert.Equal(33, args["DeputyId"]);
            Assert.Equal(66, args["DocumentId"]);
            Assert.Equal("Командировка", args["Notes"]);
        }
    }

    /// <summary>Смена A на B, отказ подтверждения и повторная проверка снимка при конфликте.</summary>
    [Fact]
    public async Task WorkplaceCommands()
    {
        const string state = "<State><Employee>Иванов</Employee><PlaceType>1</PlaceType><Place><Id>1</Id></Place><Place><Id>2</Id></Place><Occupant><Id>3</Id><Name>Петров</Name><PersonId>32</PersonId></Occupant></State>";
        using var conn = new ScriptedConnection(new([new() { Rows = [new() { ["xml"] = state }] },
            new() { Rows = [new() { ["Value"] = 1 }] }, new() { Scalar = 0 }]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => conn);
        var row = await EmployeeWorkplace.ReadAsync(db, 42, 1, 2);
        Assert.NotNull(row);
        Assert.False(await row.SaveAsync(db, "operator", 4, false));
        Assert.Single(conn.CommandLog);
        Assert.False(await row.SaveAsync(db, "operator", 4, true));
        Assert.Equal(3, conn.CommandLog.Count);
        var args = conn.ParameterLog.Last();
        Assert.Equal(1, args["Source"]);
        Assert.Equal(2, args["Target"]);
        Assert.Equal(state, args["Expected"]);
        Assert.Contains("DELETE dbo.РабочиеМеста WHERE КодСотрудника=@EmployeeId AND КодРасположения=@Source", conn.CommandLog.Last());
    }
}
