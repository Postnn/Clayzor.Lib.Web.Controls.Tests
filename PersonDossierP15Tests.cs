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
        var markup = page.Markup;
        Assert.Equal(ClaySelectReturnDecision.Rejected, await Apply(page, 15, "[]"));
        Assert.Equal(before, connection.CommandLog.Count);
        Assert.Equal(markup, page.Markup);

        Assert.Equal(ClaySelectReturnDecision.Accepted, await Apply(page, 15,
            "[{\"value\":101,\"label\":\"Счёт\"}]"));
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

    private static async Task<ClaySelectReturnDecision> Apply(IRenderedComponent<PersonDossierSections> page,
        int sectionId, string json)
    {
        var method = page.Instance.GetType().GetMethod("ApplySectionChangeAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return await page.InvokeAsync(async () => await (Task<ClaySelectReturnDecision>)method.Invoke(page.Instance,
            [sectionId, JsonDocument.Parse(json).RootElement.Clone(), CancellationToken.None])!);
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
}
