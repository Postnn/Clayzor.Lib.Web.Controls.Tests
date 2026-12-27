using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P15: Stores, CertificateNP и внешние редакторы.</summary>
public sealed class PersonDossierP15Tests
{
    /// <summary>Одинаковое связанное лицо в разных группах сохраняет собственные ID записей и ссылки.</summary>
    [Fact]
    public async Task StoresKeepGroupsAndRecordIds()
    {
        await using var ctx = Render(out var page, out _, true,
            Access(7, 2), Script.Rows(Section(15, "Stores", "@store_person")),
            Script.Rows(Row(101, 15, "Счета", "Основной", 7, "Организация"),
                Row(102, 15, "Счета", "Валютный", 7, "Организация"),
                Row(201, 15, "Склады", "Основной", 7, "Организация")));
        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll("button[aria-label='Изменить запись']").Count));
        Assert.Equal(3, page.FindAll("a[href$='Dossier.aspx?id=7']").Count);
        Assert.Contains("Счета", page.Markup);
        Assert.Contains("Склады", page.Markup);

        await Start(page, GetRow(page, 101));
        await Start(page, GetRow(page, 201));
        var calls = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"];
        Assert.Equal(2, calls.Count);
        Assert.Contains("id=101", calls[0].Arguments[0]?.ToString());
        Assert.Contains("sectionId=15", calls[0].Arguments[0]?.ToString());
        Assert.Contains("id=201", calls[1].Arguments[0]?.ToString());
        Assert.All(calls, call => Assert.Contains("kind=", call.Arguments[0]?.ToString()));
    }

    /// <summary>CertificateNP остаётся плоским списком и передаёт ID строки, а не связанного лица.</summary>
    [Fact]
    public async Task CertificateRecordsStayFlatAndOpenTheirOwnIds()
    {
        await using var ctx = Render(out var page, out _, true,
            Access(7, 2), Script.Rows(Section(16, "CertificateNP", "@store_person")),
            Script.Rows(Row(301, 16, "Свидетельство", "Первое"), Row(302, 16, "Свидетельство", "Второе")));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("button[aria-label='Изменить запись']").Count));
        Assert.Empty(page.FindAll("[data-section-id='16'] hr"));
        await Start(page, GetRow(page, 302));
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        Assert.Contains("id=302", call.Arguments[0]?.ToString());
        Assert.Contains("sectionId=16", call.Arguments[0]?.ToString());
    }

    /// <summary>Отсутствие URI отключает только редактор; остальные данные остаются доступны.</summary>
    [Fact]
    public async Task MissingExternalServiceDoesNotBlockSections()
    {
        await using var ctx = Render(out var page, out _, false,
            Access(7, 2), Script.Rows(Section(1, "Info"), Section(15, "Stores", "@store_person")),
            Script.Rows(Row(10, 1, "", "Основное лицо"), Row(101, 15, "Счета", "Счёт", 7, "Организация")));
        page.WaitForAssertion(() => Assert.Contains("Основное лицо", page.Markup));
        Assert.Contains("Счёт", page.Markup);
        Assert.True(page.Find("button[aria-label^='Не настроен параметр URI_store_person']").HasAttribute("disabled"));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
    }

    /// <summary>Отмена не меняет DOM и не вызывает SQL, успех обновляет только Stores и сохраняет Info.</summary>
    [Fact]
    public async Task SectionReturnRefreshesOnlyTargetAndCancelKeepsDom()
    {
        await using var ctx = Render(out var page, out var connection, true,
            Access(7, 2), Script.Rows(Section(1, "Info"), Section(15, "Stores", "@store_person")),
            Script.Rows(Row(10, 1, "", "Основное лицо"), Row(101, 15, "Счета", "До возврата", 7, "Организация")),
            Access(7, 2), Script.Rows(Section(15, "Stores", "@store_person")),
            Script.Rows(Row(101, 15, "Счета", "После возврата", 7, "Организация")));
        page.WaitForAssertion(() => Assert.Contains("До возврата", page.Markup));
        var before = connection.CommandLog.Count;
        var pending = page.Find("button[aria-label='Изменить запись']").ClickAsync();
        var key = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0].Arguments[1]!.ToString()!;
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var markup = page.Markup;
        Assert.Equal("Rejected", await receiver.ApplyAsync(key, 1, JsonDocument.Parse("[]").RootElement));
        Assert.Equal(before, connection.CommandLog.Count);
        Assert.Equal(markup, page.Markup);
        Assert.Equal("Accepted", await receiver.ApplyAsync(key, 2,
            JsonDocument.Parse("[{\"value\":101,\"label\":\"Счёт\"}]").RootElement));
        await pending;
        page.WaitForAssertion(() => Assert.Contains("После возврата", page.Markup));
        Assert.Contains("Основное лицо", page.Markup);
        Assert.Equal(before + 3, connection.CommandLog.Count);
    }

    /// <summary>P40-C. Два досье не разделяют флаг и результаты обновления одной секции.</summary>
    [Fact]
    public async Task P40SeparateDossierWindowsApplySectionOnce()
    {
        BunitContext Window(bool hide, out IRenderedComponent<PersonDossierSections> page, out ScriptedConnection db)
        {
            var ctx = Render(out page, out db, true,
                Access(7, 2), Script.Rows(Section(1, "Info"), Section(15, "Stores", "@store_person")),
                Script.Rows(Row(10, 1, "", "Основное лицо"), Row(101, 15, "Счета", "До возврата", 7, "Организация")),
                Access(7, 2), Script.Rows(Section(15, "Stores", "@store_person")),
                Script.Rows(Row(101, 15, "Счета", "После возврата", 7, "Организация")));
            page.Instance.HideOldVersion = Kesco.App.Web.Persons.Services.PersonDossierRequest.Parse(
                new Uri("http://localhost/Dossier.aspx?id=7" + (hide ? "&hideOldVer=true" : ""))).HideOldVersion;
            return ctx;
        }

        await using var first = Window(true, out var a, out var dbA);
        await using var second = Window(false, out var b, out var dbB);
        var openingA = a.Find("button[aria-label='Изменить запись']").ClickAsync();
        var openingB = b.Find("button[aria-label='Изменить запись']").ClickAsync();
        var callA = Assert.Single(first.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var callB = Assert.Single(second.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        Assert.Contains("hideOldVer=true", callA.Arguments[0]!.ToString());
        Assert.DoesNotContain("hideOldVer", callB.Arguments[0]!.ToString());
        var key = callA.Arguments[1]!.ToString()!;
        var serviceA = first.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var serviceB = second.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var value = JsonDocument.Parse("[{\"value\":101,\"label\":\"Счёт\"}]").RootElement.Clone();
        var beforeA = dbA.CommandLog.Count;
        var beforeB = dbB.CommandLog.Count;
        Assert.Equal("Stale", await serviceB.ApplyAsync(key, 1, value));
        Assert.Equal("Accepted", await serviceA.ApplyAsync(key, 1, value));
        await openingA.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Accepted", await serviceA.ApplyAsync(key, 1, value));
        await serviceB.CancelAsync(callB.Arguments[1]!.ToString()!);
        await openingB.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(beforeA + 3, dbA.CommandLog.Count);
        Assert.Equal(beforeB, dbB.CommandLog.Count);
        Assert.Contains("После возврата", a.Markup);
        Assert.Contains("Основное лицо", a.Markup);
        Assert.Contains("До возврата", b.Markup);
    }

    private static async Task Start(IRenderedComponent<PersonDossierSections> page, PersonDossierContextRow row)
    {
        var definition = StateData(page, row.TabId).Definition;
        var method = page.Instance.GetType().GetMethod("EditExternalAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => { _ = (Task)method.Invoke(page.Instance, [definition, row])!; });
    }

    private static PersonDossierContextRow GetRow(IRenderedComponent<PersonDossierSections> page, int id)
    {
        var states = (System.Collections.IEnumerable)page.Instance.GetType().GetField("_states",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
        return states.Cast<object>().Select(state => (PersonDossierSectionData)state.GetType().GetProperty("Data")!.GetValue(state)!)
            .SelectMany(data => data.Rows).Single(row => row.Id == id);
    }

    private static PersonDossierSectionData StateData(IRenderedComponent<PersonDossierSections> page, int id)
    {
        var states = (System.Collections.IEnumerable)page.Instance.GetType().GetField("_states",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
        var state = states.Cast<object>().Single(item => ((PersonDossierSectionData)item.GetType().GetProperty("Data")!
            .GetValue(item)!).Definition.Id == id);
        return (PersonDossierSectionData)state.GetType().GetProperty("Data")!.GetValue(state)!;
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, bool configured, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), false);
        var scripted = connection;
        var errors = new ClayErrorService();
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(configured
            ? new Dictionary<string, string?> { ["URI_store_person"] = "http://localhost/store.aspx?kind=Счет" }
            : []).Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => scripted));
        ctx.Services.AddSingleton(new DbManager("Server=persons", errors, () => scripted));
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, 1)
            .Add(component => component.TerritoryId, 188)
            .Add(component => component.CurrentUser, new Employee { Id = 4, Language = "ru" })
            .Add(component => component.ShowMainMenu, false));
        return ctx;
    }

    private static ScriptEntry Access(int id, int level) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static Dictionary<string, object?> Section(int id, string view, string? edit = null) => Script.Row(
        ("Id", id), ("PersonType", 1), ("ViewName", view), ("Caption", $"Раздел {id}"),
        ("MinLevelChecked", 0), ("MinLevelNotChecked", 0), ("FormUrl", edit));
    private static Dictionary<string, object?> Row(int id, int tab, string caption, string value,
        int link = 0, string? linkText = null, string? author = null, DateTime? changed = null) => Script.Row(
        ("Код", id), ("Надпись", caption), ("Поле", value), ("КодВкладки", tab), ("Порядок", id),
        ("Sprt", 0), ("Ссылка", link), ("ТекстСсылки", linkText), ("Изменил", author), ("Изменено", changed));

    /// <summary>Редактор Stores получает один ключ и ровно один канал, данные лица не повреждены.</summary>
    [Theory]
    [InlineData("personId=@id&id=@id")]
    [InlineData("ID=77&personId=@id")]
    [InlineData("personId=@id&return=0&RETURNFORMAT=legacy&sectionId=777&mvc=1&callbackUrl=old&requestId=bad")]
    public async Task Audit067Keys(string parameters)
    {
        var section = Section(15, "Stores", "@store_person");
        section["UrlParameters"] = parameters + "&idclient=7&clid=12&label=А%20%26%20Б";
        await using var ctx = Render(out var page, out _, true, Access(7, 2), Script.Rows(section),
            Script.Rows(Row(101, 15, "Счета", "Один"), Row(201, 15, "Склады", "Два")));
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("button[aria-label='Изменить запись']").Count));
        foreach (var (index, key) in new[] { (0, 101), (1, 201) })
        {
            var pending = page.FindAll("button[aria-label='Изменить запись']")[index].ClickAsync();
            var call = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][index];
            var url = new Uri(call.Arguments[0]!.ToString()!);
            var card = Kesco.App.Web.Stores.Services.StoreCardEntry.Parse(url);
            Assert.Equal(key, card.Id);
            Assert.Equal(15, card.SectionId);
            Assert.Equal(12, card.ClientId);
            var query = new Kesco.App.Web.Stores.Services.StoreParameters(url);
            Assert.Equal("7", query.Read("personId"));
            Assert.Equal("7", query.Read("idclient"));
            Assert.Equal("А & Б", query.Read("label"));
            Assert.Equal("items", query.Read("returnFormat"));
            Assert.Null(query.Read("requestId"));
            Assert.Null(query.Read("callbackUrl"));
            await receiver.CancelAsync(call.Arguments[1]!.ToString()!);
            await pending;
        }
    }

    /// <summary>Ответ для чужой записи или секции и массив из двух элементов не вызывают чтения.</summary>
    [Theory]
    [InlineData("[{\"value\":201}]")]
    [InlineData("[{\"value\":101,\"sectionId\":777}]")]
    [InlineData("[{\"value\":201},{\"value\":101}]")]
    [InlineData("[{\"value\":101,\"value\":101}]")]
    public async Task Audit068Invalid(string json)
    {
        await using var ctx = Render(out var page, out var db, true, Access(7, 2),
            Script.Rows(Section(15, "Stores", "@store_person")), Script.Rows(Row(101, 15, "Счета", "Один")),
            Access(7, 2), Script.Rows(Section(15, "Stores", "@store_person")), Script.Rows(Row(101, 15, "Счета", "Два")));
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var pending = page.WaitForElement("button[aria-label='Изменить запись']").ClickAsync();
        var key = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0].Arguments[1]!.ToString()!;
        var count = db.CommandLog.Count;
        var bad = await receiver.ApplyAsync(key, 1, JsonDocument.Parse(json).RootElement);
        Assert.Equal("Rejected", bad);
        Assert.Equal(count, db.CommandLog.Count);
        var value = JsonDocument.Parse("[{\"value\":101,\"sectionId\":15}]").RootElement;
        Assert.Equal("Accepted", await receiver.ApplyAsync(key, 2, value));
        await pending;
        Assert.Contains("Два", page.Markup);
        Assert.Equal("Accepted", await receiver.ApplyAsync(key, 2, value));
        Assert.Equal(count + 3, db.CommandLog.Count);
    }

    /// <summary>Чтение до записи завершается первым. Новое чтение применяется только после него.</summary>
    [Fact]
    public async Task Audit068Busy()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var block = new ScriptEntry { Started = started, Release = release, Rows = [Row(101, 15, "Счета", "Старый")] };
        await using var ctx = Render(out var page, out var db, true, Access(7, 2),
            Script.Rows(Section(15, "Stores", "@store_person")), Script.Rows(Row(101, 15, "Счета", "Один")),
            Access(7, 2), Script.Rows(Section(15, "Stores", "@store_person")), block,
            Access(7, 2), Script.Rows(Section(15, "Stores", "@store_person")), Script.Rows(Row(101, 15, "Счета", "Новый")));
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var pending = page.WaitForElement("button[aria-label='Изменить запись']").ClickAsync();
        var key = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0].Arguments[1]!.ToString()!;
        var reading = page.Find("button[aria-label='Обновить раздел']").ClickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            var value = JsonDocument.Parse("[{\"value\":101}]").RootElement;
            Assert.Equal("Accepted", await receiver.ApplyAsync(key, 1, value).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(6, db.CommandLog.Count);
        }
        finally { release.SetResult(); }
        await Task.WhenAll(reading, pending).WaitAsync(TimeSpan.FromSeconds(5));
        page.WaitForAssertion(() => Assert.Contains("Новый", page.Markup));
        Assert.DoesNotContain("Старый", page.Markup);
        Assert.Equal(9, db.CommandLog.Count);
    }

    /// <summary>Настоящий StoreEditor получает ACK даже при ошибке чтения. Повторяется только чтение в досье.</summary>
    [Fact]
    public async Task Audit068StoreEditorAndReadRetry()
    {
        var section = Section(15, "Stores", "@store_person");
        section["UrlParameters"] = "personId=@id&ID=77&sectionId=999&mvc=1&returnFormat=legacy&callbackUrl=old";
        await using var ctx = Render(out var page, out var db, true, Access(7, 2), Script.Rows(section),
            Script.Rows(Row(42, 15, "Счета", "Один")), Script.Error(SqlExceptionFactory.Create(-2, "timeout")),
            Access(7, 2), Script.Rows(section), Script.Rows(Row(42, 15, "Счета", "Сохранено")));
        var pending = page.WaitForElement("button[aria-label='Изменить запись']").ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var key = call.Arguments[1]!.ToString()!;
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var url = new Uri(call.Arguments[0]!.ToString()!);
        Assert.Equal(42, Kesco.App.Web.Stores.Services.StoreCardEntry.Parse(url).Id);
        await StoreGoalRepairTests.RoundTripFromDossier(url, key, payload =>
            page.InvokeAsync(() => receiver.ApplyAsync(key, 1, payload)));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("Не удалось обновить раздел", page.Markup);
        await page.Find("button[aria-label='Обновить раздел']").ClickAsync();
        Assert.Contains("Сохранено", page.Markup);
        Assert.Equal(7, db.CommandLog.Count);
        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
    }

    /// <summary>Смена объекта до возврата исключает применение. Отзыв доступа во время чтения убирает содержимое.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Audit068OwnerAndRevocation(bool change)
    {
        await using var ctx = Render(out var page, out var db, true, Access(7, 2),
            Script.Rows(Section(15, "Stores", "@store_person")), Script.Rows(Row(101, 15, "Счета", "Старая строка")),
            change ? Access(8, 2) : Access(7, 0), Script.Rows());
        var pending = page.WaitForElement("button[aria-label='Изменить запись']").ClickAsync();
        var key = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0].Arguments[1]!.ToString()!;
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        if (change) page.Render(args => args.Add(x => x.PersonId, 8));
        var payload = JsonSerializer.SerializeToElement(new[] { new { value = 101, label = "Счёт" } });
        var result = await page.InvokeAsync(() => receiver.ApplyAsync(key, 1, payload));
        Assert.Equal(change ? "Stale" : "Accepted", result);
        if (change) await receiver.CancelAsync(key);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("Старая строка", page.Markup);
        Assert.Equal(change ? 5 : 4, db.CommandLog.Count);
    }

    /// <summary>Одинаковые номера секции и строки у другого вида редактора не подтверждают владельца.</summary>
    [Fact]
    public async Task Audit068ReplacedSection()
    {
        await using var ctx = Render(out var page, out var db, true, Access(7, 2),
            Script.Rows(Section(15, "Stores", "@store_person")), Script.Rows(Row(101, 15, "Счета", "Счёт")),
            Access(7, 2), Script.Rows(Section(15, "CertificateNP", "@store_person")), Script.Rows(Row(101, 15, "НП", "Свидетельство")),
            Access(7, 2), Script.Rows(), Script.Rows());
        var pending = page.WaitForElement("button[aria-label='Изменить запись']").ClickAsync();
        var key = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0].Arguments[1]!.ToString()!;
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        await page.Find("button[aria-label='Обновить раздел']").ClickAsync();
        Assert.Contains("Свидетельство", page.Markup);
        var value = JsonSerializer.SerializeToElement(new[] { new { value = 101 } });
        var result = await page.InvokeAsync(() => receiver.ApplyAsync(key, 1, value));
        await receiver.CancelAsync(key);
        await pending;
        Assert.Equal("Stale", result);
        Assert.Equal(6, db.CommandLog.Count);
    }
}
