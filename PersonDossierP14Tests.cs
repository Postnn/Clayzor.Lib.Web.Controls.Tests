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

/// <summary>Проверки P14: Info, Props и выбранная историческая версия.</summary>
public sealed class PersonDossierP14Tests
{
    /// <summary>Инициализирует сопоставления сущностей.</summary>
    public PersonDossierP14Tests() => DapperColumnMapper.Initialize();

    /// <summary>Основная строка, локализация и автор используют текст без HTML и локальную дату.</summary>
    [Fact]
    public async Task InfoLocalizesAndShowsAuthor()
    {
        await using var ctx = Render(out var page, out _, 1, "et",
            Access(7, 2), Script.Rows(Section(1, "Info")),
            Script.Rows(Context(1, 1, "", "<b>Организация</b>", 0, "Автор", new DateTime(2026, 1, 2, 12, 0, 0)),
                Context(2, 1, "ОГРН", "12345", 0)));
        page.WaitForAssertion(() => Assert.Contains("ГРН", page.Markup));
        Assert.Contains("Registration country", LocalizedInfo(page));
        Assert.DoesNotContain("<b>", page.Markup);
        await Invoke(page, "ToggleChangesAsync");
        Assert.Contains("Автор", page.Markup);
        Assert.Contains("2026-01-02T12:00:00.0000000Z", page.Markup);
    }

    /// <summary>Одноимённые группы не сливаются, карандаш открывает выбранную версию.</summary>
    [Fact]
    public async Task PropsKeepGroupsAndEditSelectedVersion()
    {
        await using var ctx = Render(out var page, out _, 188, "ru",
            Access(7, 2), Script.Rows(Section(9, "Props", "http://localhost/Card/Index")),
            Script.Rows(Context(1, 9, "ОПФ", "Первая", 1), Context(2, 9, "ОПФ", "Вторая", 2),
                Context(10, 9, "Дата@", "1980-01-01#2050-01-01", 1),
                Context(20, 9, "Дата@", "2020-01-01#2021-01-01", 2)));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("button[aria-label='Изменить выбранную версию']").Count));
        Assert.Contains("Первая", page.Markup);
        Assert.Contains("Вторая", page.Markup);
        Assert.Contains("Действует", page.Markup);
        Assert.Contains("С 01.01.2020 До 31.12.2020", page.Markup);
        await Start(page, "EditPropsAsync", GetSection(page), GetRow(page, 20));
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        Assert.Contains("id=20", call.Arguments[0]?.ToString());
        var url = new Uri(call.Arguments[0]!.ToString()!);
        Assert.EndsWith("/Requisites.aspx", url.AbsolutePath);
        var request = Kesco.App.Web.Persons.Services.JuridicalRequisitesRequest.Parse(url);
        Assert.Equal(20, request.CardId);
        Assert.Equal(7, request.PersonId);
        Assert.Equal(1, request.OperationTypeId);
        Assert.Contains("sectionId=9", call.Arguments[0]?.ToString());
    }

    /// <summary>Возврат редактора сохраняет DateOld, обновляет Props и показывает дату последнего изменения.</summary>
    [Fact]
    public async Task PropsReturnKeepsHistoryAndRefreshesDates()
    {
        var preferences = PersonEditorPreferences.Default with { DateOld = 1, ShowChanged = true };
        await using var ctx = RenderWithPreferences(out var page, out var connection, 188, "ru", preferences,
            Access(7, 2), Script.Rows(Section(9, "Props", "http://localhost/Card/Index")),
            Script.Rows(Context(20, 9, "ОПФ", "До возврата", 2)),
            Access(7, 2), Script.Rows(Section(9, "Props", "http://localhost/Card/Index")),
            Script.Rows(Context(20, 9, "Дата@", "2022-01-01#2023-01-01", 2, "Автор", new DateTime(2026, 2, 3, 12, 0, 0))));
        page.WaitForAssertion(() => Assert.Contains("До возврата", page.Markup));
        Assert.Equal(1, Convert.ToInt32(connection.ParameterLog[2]["DateOld"]));

        var method = page.Instance.GetType().GetMethod("ApplyChangeAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var decision = await page.InvokeAsync(async () => await (Task<ClaySelectReturnDecision>)method.Invoke(page.Instance,
            [JsonDocument.Parse("[{\"value\":20,\"label\":\"Версия\"}]").RootElement.Clone(), CancellationToken.None])!);

        Assert.Equal(ClaySelectReturnDecision.Accepted, decision);
        page.WaitForAssertion(() => Assert.Contains("С 01.01.2022 До 31.12.2022", page.Markup));
        Assert.DoesNotContain("До возврата", page.Markup);
        Assert.Contains("Автор", page.Markup);
        Assert.Contains("2026-02-03T12:00:00.0000000Z", page.Markup);
        Assert.Equal(1, Convert.ToInt32(connection.ParameterLog[^1]["DateOld"]));
    }

    /// <summary>Пустая секция Info полностью скрыта.</summary>
    [Fact]
    public async Task EmptyInfoIsHidden()
    {
        await using var ctx = Render(out var page, out _, 188, "ru",
            Access(7, 2), Script.Rows(Section(1, "Info")), Script.Rows());
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-section-id='1']")));
    }

    private static string LocalizedInfo(IRenderedComponent<PersonDossierSections> page)
    {
        var row = GetRow(page, 2);
        row.Caption = "СТРАНА РЕГИСТРАЦИИ";
        var method = page.Instance.GetType().GetMethod("LocalizedInfoCaption",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return (string)method.Invoke(page.Instance, [row])!;
    }

    private static PersonDossierSection GetSection(IRenderedComponent<PersonDossierSections> page) =>
        StateData(page).Definition;

    private static PersonDossierContextRow GetRow(IRenderedComponent<PersonDossierSections> page, int id) =>
        StateData(page).Rows.Single(row => row.Id == id);

    private static PersonDossierSectionData StateData(IRenderedComponent<PersonDossierSections> page)
    {
        var states = (System.Collections.IEnumerable)page.Instance.GetType().GetField("_states",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
        var state = states.Cast<object>().Single();
        return (PersonDossierSectionData)state.GetType().GetProperty("Data")!.GetValue(state)!;
    }

    private static async Task Start(IRenderedComponent<PersonDossierSections> page, string name, params object[] args)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => { _ = (Task)method.Invoke(page.Instance, args)!; });
    }

    private static async Task Invoke(IRenderedComponent<PersonDossierSections> page, string name, params object[] args)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        if (method.ReturnType == typeof(void))
            await page.InvokeAsync(() => method.Invoke(page.Instance, args));
        else
            await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, args)!);
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page, out ScriptedConnection connection,
        int territory, string language, params ScriptEntry[] scripts) =>
        RenderCore(out page, out connection, territory, language, null, scripts);

    private static BunitContext RenderWithPreferences(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, int territory, string language, PersonEditorPreferences preferences,
        params ScriptEntry[] scripts) => RenderCore(out page, out connection, territory, language, preferences, scripts);

    private static BunitContext RenderCore(out IRenderedComponent<PersonDossierSections> page, out ScriptedConnection connection,
        int territory, string language, PersonEditorPreferences? preferences, params ScriptEntry[] scripts)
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
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => scripted));
        page = ctx.Render<PersonDossierSections>(parameters =>
        {
            parameters.Add(component => component.PersonId, 7)
                .Add(component => component.PersonType, 1)
                .Add(component => component.TerritoryId, territory)
                .Add(component => component.CurrentUser, new Employee { Id = 4, Language = language })
                .Add(component => component.ShowMainMenu, false);
            if (preferences is not null) parameters.Add(component => component.Preferences, preferences);
        });
        return ctx;
    }

    private static ScriptEntry Access(int id, int level) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static Dictionary<string, object?> Section(int id, string view, string? edit = null) => Script.Row(
        ("Id", id), ("PersonType", 1), ("ViewName", view), ("Caption", $"Раздел {id}"),
        ("MinLevelChecked", 0), ("MinLevelNotChecked", 0), ("EditForm", edit));
    private static Dictionary<string, object?> Context(int id, int tab, string caption, string value, double sprt,
        string? author = null, DateTime? changed = null) => Script.Row(
        ("Код", id), ("Надпись", caption), ("Поле", value), ("КодВкладки", tab), ("Порядок", id),
        ("Sprt", sprt), ("Изменил", author), ("Изменено", changed));
}
