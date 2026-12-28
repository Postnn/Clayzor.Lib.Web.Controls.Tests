using System.Text.Json;
using Bunit;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Components.Routing;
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

/// <summary>S21. Передача реальных адресов и результатов между компонентами с изолированным транспортом.</summary>
public sealed class StoreDossierTests
{
    /// <summary>Одинаковый Link не подменяет ключ склада. Повтор результата не перечитывает секцию.</summary>
    [Theory, InlineData(101), InlineData(201)]
    public async Task Edit(int key)
    {
        var section = Section(15, "Stores", "@editor");
        section["UrlParameters"] = "personId=@id";
        if (key == 201) { section["EditForm"] = "@editor"; section["FormUrl"] = "@unused"; }
        await using var ctx = Render(out var page, out var db, true,
            Access(7, 2), Script.Rows(section, Section(1, "Info")),
            Script.Rows(Row(10, 1, "", "Основное лицо"), Row(101, 15, "Счета", "А", 7, "Организация"),
                Row(201, 15, "Склады", "Б", 7, "Организация")),
            Access(7, 2), Script.Rows(section), Script.Rows(Row(key, 15, "Склады", "После возврата")));
        const string selector = "button[aria-label='Изменить запись']";
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(selector).Count));
        Assert.Equal(2, page.FindAll("a[href$='Dossier.aspx?id=7']").Count);
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var before = db.CommandLog.Count;
        var pending = page.FindAll(selector)[key == 101 ? 0 : 1].ClickAsync(new MouseEventArgs());
        var open = ctx.JSInterop.VerifyInvoke("claySelectAdvancedSearch.open");
        var id = (string)open.Arguments[1]!;
        var url = (string)open.Arguments[0]!;
        foreach (var part in new[] { "kind=7", "personId=7", "id=" + key, "sectionId=15", "hideOldVer=true", "return=1", "returnFormat=items" })
            Assert.Contains(part, url);
        await using var child = new BunitContext();
        var nav = new FakeNavigationManager();
        nav.NavigateTo(url + "&returnOrigin=http://localhost&returnAck=1&requestId=" + id);
        var writes = 0;
        var remote = new ScriptedConnection(new(), false) { AllowTransactions = true, Respond = cmd =>
        {
            if (cmd.CommandText == "sp_Лица_InsUpd_Склады")
            {
                writes++;
                return StoreWriteTests.Result(key);
            }
            if (cmd.CommandText.Contains("DATEADD"))
            {
                var row = StoreWriteTests.Row(key);
                row.Rows![0]["Name"] = writes == 0 ? "До" : "Dock";
                return row;
            }
            if (cmd.CommandText.Contains("КорневойРесурс"))
                return Script.Rows(Script.Row(("Id",21),("Root",4),("Name","Тип")));
            return Script.Rows();
        }};
        StoreActionTests.Setup(child, nav, remote);
        var send = child.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true);
        var card = child.Render<StoreEditor>();
        card.WaitForElement("#store-name").Input("Dock");
        var save = card.FindAll(".clay-form-toolbar-button").Single(x => x.TextContent.Trim()=="OK").ClickAsync(new MouseEventArgs());
        try
        {
            var call = child.JSInterop.VerifyInvoke("claySelectAdvancedSearch.returnValue");
            Assert.Equal(id, call.Arguments[0]);
            var payload = JsonSerializer.SerializeToElement(call.Arguments[1]);
            Assert.Equal(key, payload[0].GetProperty("value").GetInt32());
            Assert.Equal("Accepted", await page.InvokeAsync(() => receiver.ApplyAsync(id, 1, payload)));
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            await receiver.ApplyAsync(id, 1, payload);
            page.WaitForAssertion(() => Assert.Contains("После возврата", page.Markup));
            Assert.Contains("Основное лицо", page.Markup);
            Assert.Equal(before + 3, db.CommandLog.Count);
        }
        finally { send.SetResult(true); await save; }
        Assert.Equal(1, writes);
        Assert.Equal(1, remote.CommittedTransactions);
    }

    /// <summary>Отмена и устаревшее окно не вызывают чтение или запись.</summary>
    [Fact]
    public async Task StaleAndCancel()
    {
        await using var ctx = Render(out var page, out var db, true, Access(7, 2),
            Script.Rows(Section(15, "Stores", "@editor")),
            Script.Rows(Row(101, 15, "Счета", "А"), Row(201, 15, "Склады", "Б")));
        var receiver = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        const string selector = "button[aria-label='Изменить запись']";
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(selector).Count));
        var before = db.CommandLog.Count;
        var first = page.FindAll(selector)[0].ClickAsync(new MouseEventArgs());
        var second = page.FindAll(selector)[1].ClickAsync(new MouseEventArgs());
        var calls = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"];
        var old = (string)calls[0].Arguments[1]!;
        var current = (string)calls[1].Arguments[1]!;
        var payload = JsonSerializer.SerializeToElement(new[] { new { value = 101, label = "А" } });
        Assert.Equal("Stale", await page.InvokeAsync(() => receiver.ApplyAsync(old, 1, payload)));
        await receiver.CancelAsync(old);
        await receiver.CancelAsync(current);
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(before, db.CommandLog.Count);
    }

    /// <summary>Отказ по уровню доступа и отсутствие настройки редактора исключают открытие окна.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task Denied(bool configured)
    {
        var section = Section(15, "Stores", "@editor");
        if (configured) section["MinLevelChecked"] = 3;
        await using var ctx = Render(out var page, out var db, configured, Access(7, 2),
            Script.Rows(Section(1, "Info"), section),
            Script.Rows(Row(10, 1, "", "Основное лицо"), Row(101, 15, "Счета", "Склад")));
        page.WaitForAssertion(() => Assert.Contains("Основное лицо", page.Markup));
        Assert.Empty(page.FindAll("button[aria-label='Изменить запись']:not([disabled])"));
        if (!configured) Assert.Contains("URI_editor", page.Markup);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        Assert.Equal(0, db.CommittedTransactions);
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, bool configured, params ScriptEntry[] scripts) =>
        Dossier(out page, out connection, configured, false, PrintUrl, scripts);

    private const string PrintUrl = "http://localhost/virtual/StorePerson.aspx?clid=75";

    /// <summary>S21-03. Фактический URL из меню передаётся приёмнику без повторной сборки.</summary>
    [Theory]
    [InlineData("project")]
    [InlineData("none")]
    [InlineData("lost-project")]
    [InlineData("denied")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("print")]
    public async Task Requisites(string scenario)
    {
        ScriptEntry Snapshot(bool project, int level = 2) => Script.Rows(Script.Row(("PersonId", 7),
            ("AccessLevel", level), ("Verified", true), ("BusinessProjectId", project ? 42 : null)));
        var address = scenario switch
        {
            "missing" => null,
            "duplicate" => PrintUrl + "&PERSONID=88",
            _ => PrintUrl
        };
        var check = Snapshot(scenario != "lost-project", scenario == "denied" ? 0 : 2);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (scenario == "project")
            check = new ScriptEntry { Rows = check.Rows, Started = started, Release = release };
        IRenderedComponent<PersonDossierSections> page;
        ScriptedConnection db;
        await using var parent = scenario == "print"
            ? Dossier(out page, out db, true, true, address, Snapshot(true), Script.Rows(Section(7, "Props")),
                Script.Rows(Row(1, 7, "Поле", "значение")), Script.Rows(), check, Snapshot(false))
            : Dossier(out page, out db, true, true, address,
                Snapshot(scenario != "none"), Script.Rows(), Script.Rows(), check, Snapshot(false));
        const string menu = "[role=menubar] button[title='Лицо']";
        const string open = "clayFormWindow.open";
        await page.WaitForElement(menu).ClickAsync();
        var before = db.CommandLog.Count;
        var button = page.FindAll("[role=menu] button").SingleOrDefault(x =>
            x.TextContent.Trim() == (scenario == "print" ? "Печать" : "Реквизиты"));
        if (scenario == "none") Assert.Null(button);
        else if (scenario is "missing" or "duplicate")
        {
            Assert.True(button!.HasAttribute("disabled"));
            Assert.Contains("Нет адреса", button.GetAttribute("title"));
        }
        else
        {
            var pending = button!.ClickAsync(new MouseEventArgs());
            if (scenario == "project")
            {
                try
                {
                    await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Empty(parent.JSInterop.Invocations[open]);
                    if (!page.FindAll("[role=menu]").Any()) await page.Find(menu).ClickAsync();
                    var repeat = page.FindAll("[role=menu] button").Single(x => x.TextContent.Trim()=="Реквизиты");
                    if (!repeat.HasAttribute("disabled")) await repeat.ClickAsync(new MouseEventArgs());
                    Assert.Equal(before + 1, db.CommandLog.Count);
                }
                finally { release.TrySetResult(); }
            }
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal(scenario == "print" ? 1 : 0, parent.JSInterop.Invocations["window.print"].Count);
        if (scenario != "project")
        {
            Assert.Empty(parent.JSInterop.Invocations[open]);
            if (scenario is "none" or "missing" or "duplicate") Assert.Equal(before, db.CommandLog.Count);
            else if (scenario != "print") Assert.Equal(before + 1, db.CommandLog.Count);
            return;
        }
        var call = Assert.Single(parent.JSInterop.Invocations[open]);
        Assert.Equal("_storePerson7", call.Arguments[1]);
        var url = Assert.IsType<string>(call.Arguments[0]);
        Assert.Equal("/virtual/StorePerson.aspx", new Uri(url).AbsolutePath);
        var query = QueryHelpers.ParseQuery(new Uri(url).Query);
        Assert.Equal("7", Assert.Single(query["personId"].ToArray()));
        Assert.Equal("75", query["clid"].ToString());
        Assert.False(query.ContainsKey("id"));

        await using var child = new BunitContext();
        var nav = new FakeNavigationManager("http://localhost/virtual/");
        nav.NavigateTo(url);
        ScriptEntry Person() => Script.Rows(Script.Row(("Id",7),("Ru","Организация 7"),("En","Firm 7")));
        var data = new ScriptedConnection(new([Person(), Script.Rows(), Script.Rows(),
            Person(), Script.Rows(), Script.Rows()]), false);
        StoreActionTests.Setup(child, nav, data);
        var router = child.Render<Router>(p => p.Add(x => x.AppAssembly, typeof(StorePerson).Assembly)
            .Add(x => x.Found, (RouteData route) => content =>
            {
                content.OpenComponent(0, route.PageType);
                content.CloseComponent();
            }));
        var form = router.WaitForComponent<StorePerson>();
        form.WaitForAssertion(() => Assert.Contains("Организация 7", form.Markup));
        Assert.Equal(url, nav.Uri);
        Assert.Equal(3, data.CommandLog.Count);
        Assert.Empty(child.JSInterop.Invocations[open]);
        child.JSInterop.Setup<bool>(open,_=>true).SetResult(true);
        form.Find("[data-print=isName] [role=checkbox]").Click();
        await form.Find(".store-print").ClickAsync(new MouseEventArgs());
        var target = Assert.Single(child.JSInterop.Invocations[open]);
        var report = new Uri(Assert.IsType<string>(target.Arguments[0]));
        Assert.Equal("store-requisites", target.Arguments[1]);
        Assert.Equal("reports.invalid", report.Host);
        Assert.StartsWith("?/Persons/PersonRequisites&", report.Query);
        var parameters = QueryHelpers.ParseQuery(report.Query);
        Assert.Equal("7", Assert.Single(parameters["personId"].ToArray()));
        Assert.Equal("1", parameters["isName"].ToString());
        Assert.Equal("ru", parameters["lang"].ToString());
        Assert.Equal(6, data.CommandLog.Count);
        Assert.All(data.ParameterLog, args => Assert.Equal(7, args["Person"]));
        Assert.Equal(0, data.CommittedTransactions);
        // Проверка следующей команды после успешного открытия. Проект уже отозван.
        if (!page.FindAll("[role=menu]").Any()) await page.Find(menu).ClickAsync();
        await page.FindAll("[role=menu] button").Single(x=>x.TextContent.Trim()=="Реквизиты")
            .ClickAsync(new MouseEventArgs());
        Assert.Equal(before + 2, db.CommandLog.Count);
        Assert.Single(parent.JSInterop.Invocations[open]);
    }

    private static BunitContext Dossier(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, bool configured, bool menu, string? print, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), false);
        var scripted = connection;
        var errors = new ClayErrorService();
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(configured
            ? new Dictionary<string, string?> { ["URI_editor"] = "http://localhost/Store.aspx?kind=7", ["URI_store_person"] = print }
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
            .Add(component => component.CurrentUser, new Employee { Id = 54, Language = "ru" })
            .Add(component => component.HideOldVersion, true)
            .Add(component => component.ShowMainMenu, menu));
        return ctx;
    }

    private static ScriptEntry Access(int id, int level) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static Dictionary<string, object?> Section(int id, string view, string? edit = null) => Script.Row(
        ("Id", id), ("PersonType", 1), ("ViewName", view), ("Caption", $"Раздел {id}"),
        ("MinLevelChecked", 0), ("MinLevelNotChecked", 0), ("FormUrl", edit), ("UrlParameters", null), ("EditForm", null));
    private static Dictionary<string, object?> Row(int id, int tab, string caption, string value,
        int link = 0, string? linkText = null, string? author = null, DateTime? changed = null) => Script.Row(
        ("Код", id), ("Надпись", caption), ("Поле", value), ("КодВкладки", tab), ("Порядок", id),
        ("Sprt", 0), ("Ссылка", link), ("ТекстСсылки", linkText), ("Изменил", author), ("Изменено", changed));
}
