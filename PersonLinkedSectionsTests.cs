using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P31: ключи связей, объединение вкладок и безопасность вложенных данных.</summary>
public sealed class PersonLinkedSectionsTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public PersonLinkedSectionsTests() => DapperColumnMapper.Initialize();

    /// <summary>Одинаковые подписи используют Link для перехода и Id для правки.</summary>
    [Fact]
    public async Task LinksUseLinkForNavigationAndIdForEdit()
    {
        await using var ctx = Render(out var page, out _, true,
            Access(7, 2), Script.Rows(Section(10, "Links")),
            Script.Rows(Row(100, 10, 7, "Одинаковое", "Связь А"), Row(101, 10, 8, "Одинаковое", "Связь Б")));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("a[href$='Dossier.aspx?id=7'],a[href$='Dossier.aspx?id=8']").Count));
        await StartEdit(page, 101);
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        Assert.Contains("id=101", call.Arguments[0]?.ToString());
        Assert.Contains("sectionId=10", call.Arguments[0]?.ToString());
        Assert.DoesNotContain("id=8&", call.Arguments[0]?.ToString());
    }

    /// <summary>LinksEmpls объединяет 11/12, различает 200/300 и после refresh не создаёт дубликатов.</summary>
    [Fact]
    public async Task LinkedUsersCombineTabsAndRefreshWithoutDuplicates()
    {
        await using var ctx = Render(out var page, out var connection, false,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")),
            Script.Rows(Row(100, 11, 7, "Работник", "Организация", 200), Row(101, 12, 8, "Сотрудник", "Должность", 300)),
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")),
            Script.Rows(Row(102, 11, 7, "Работник", "Организация", 200), Row(103, 12, 8, "Сотрудник", "Должность", 300)));
        page.WaitForAssertion(() => Assert.Contains("Нет сотрудника.", page.Markup));
        Assert.Contains("У сотрудника нет должности.", page.Markup);
        Assert.Equal(2, StateData(page).Rows.Count);
        Assert.DoesNotContain("GetContactsForPersonLinks", string.Join(';', connection.CommandLog));
        await Invoke(page, "RefreshAsync", 12);
        Assert.Equal(2, StateData(page).Rows.Count);
        Assert.Equal([102, 103], StateData(page).Rows.Select(row => row.Id).Order().ToArray());
    }

    /// <summary>Отказ связанного лица не раскрывает подробности в подсказке.</summary>
    [Fact]
    public async Task HiddenLinkedPersonDoesNotRevealHint()
    {
        await using var ctx = Render(out var page, out _, false,
            Access(7, 2), Script.Rows(Section(10, "Links")), Script.Rows(Row(100, 10, 7, "Связанное", "Связь")),
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 0), ("Verified", false))));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("a[href$='Dossier.aspx?id=7']")));
        await page.Find("span[data-person-id='7']").MouseEnterAsync();
        Assert.Null(CurrentInfo(page.FindComponent<PersonInfoHint>()));
        Assert.DoesNotContain("Сотрудник:", page.Markup);
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, bool edit, params ScriptEntry[] scripts)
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
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(edit
            ? new Dictionary<string, string?> { ["URI_link_form"] = "http://localhost/Link.aspx" } : []).Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => scripted));
        ctx.Services.AddSingleton(new DbManager("Server=persons", errors, () => scripted));
        ctx.Render<MudPopoverProvider>();
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, 1)
            .Add(component => component.CurrentUser, new Employee { Id = 4, Language = "ru" })
            .Add(component => component.ShowMainMenu, false));
        return ctx;
    }

    private static async Task StartEdit(IRenderedComponent<PersonDossierSections> page, int id)
    {
        var data = StateData(page);
        var row = data.Rows.Single(row => row.Id == id);
        var method = page.Instance.GetType().GetMethod("EditPropsAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => { _ = (Task)method.Invoke(page.Instance, [data.Definition, row])!; });
    }

    private static async Task Invoke(IRenderedComponent<PersonDossierSections> page, string name, int id)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, [id])!);
    }

    private static PersonInfo? CurrentInfo(IRenderedComponent<PersonInfoHint> hint) =>
        typeof(PersonInfoHint).GetField("_info", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(hint.Instance) as PersonInfo;

    private static PersonDossierSectionData StateData(IRenderedComponent<PersonDossierSections> page)
    {
        var states = (System.Collections.IEnumerable)page.Instance.GetType().GetField("_states",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
        var state = states.Cast<object>().Single();
        return (PersonDossierSectionData)state.GetType().GetProperty("Data")!.GetValue(state)!;
    }

    private static ScriptEntry Access(int id, int level) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static Dictionary<string, object?> Section(int id, string view) => Script.Row(("Id", id), ("PersonType", 1),
        ("ViewName", view), ("Caption", $"Раздел {id}"), ("MinLevelChecked", 0), ("MinLevelNotChecked", 0),
        ("FormUrl", "@link_form"));
    private static Dictionary<string, object?> Row(int id, int tab, int link, string linkText, string field, int order = 0) =>
        Script.Row(("Код", id), ("КодВкладки", tab), ("Ссылка", link), ("ТекстСсылки", linkText),
            ("Поле", field), ("Порядок", order));
}
