using Bunit;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P13: меню, ссылки и возвраты.</summary>
public sealed class PersonDossierP13Tests
{
    /// <summary>Инициализирует карты сущностей.</summary>
    public PersonDossierP13Tests() => DapperColumnMapper.Initialize();

    /// <summary>Два запрещённых пункта исключаются без удаления доступных соседей.</summary>
    [Fact]
    public async Task RolesFilterKeepsAllowedNeighbours()
    {
        var user = new Employee { Id = 4 };
        user.SetRoleGrants([new EmployeeRoleGrant { RoleId = 71, PersonId = 0 }]);
        using var connection = new ScriptedConnection(new([Script.Rows(
            Script.Row(("Id", 1), ("Caption", "Разрешено"), ("RolesAccess", "71")),
            Script.Row(("Id", 2), ("Caption", "Закрыто 1"), ("RolesAccess", "72")),
            Script.Row(("Id", 3), ("Caption", "Закрыто 2"), ("RolesAccess", "73")),
            Script.Row(("Id", 4), ("Caption", "Без роли"), ("RolesAccess", null)))]), false);
        using var db = new DbManager("Server=persons", null, () => connection);
        var items = await PersonDossierMenuData.ReadAsync(db, 7, 1, user);
        Assert.Equal([1, 4], items.Select(item => item.Id));
    }

    /// <summary>Роль конкретного лица не открывает меню другого лица, ошибочные роли закрыты.</summary>
    [Fact]
    public async Task RolesUseCurrentPersonScope()
    {
        var user = new Employee { Id = 4 };
        user.SetRoleGrants([new EmployeeRoleGrant { RoleId = 11, PersonId = 7 }]);
        using var first = new ScriptedConnection(new([Script.Rows(Script.Row(("Id", 1), ("Caption", "Меню"), ("RolesAccess", "11")))]), false);
        using var second = new ScriptedConnection(new([Script.Rows(Script.Row(("Id", 1), ("Caption", "Меню"), ("RolesAccess", "11")))]), false);
        using var invalid = new ScriptedConnection(new([Script.Rows(Script.Row(("Id", 1), ("Caption", "Меню"), ("RolesAccess", "bad")))]), false);
        using var db1 = new DbManager("Server=persons", null, () => first);
        using var db2 = new DbManager("Server=persons", null, () => second);
        using var db3 = new DbManager("Server=persons", null, () => invalid);
        Assert.Single(await PersonDossierMenuData.ReadAsync(db1, 7, 1, user));
        Assert.Empty(await PersonDossierMenuData.ReadAsync(db2, 8, 1, user));
        Assert.Empty(await PersonDossierMenuData.ReadAsync(db3, 7, 1, user));
    }

    /// <summary>URL сохраняет query, кодирует кириллицу и поддерживает специальные реквизиты.</summary>
    [Fact]
    public void LinksKeepQueryAndEncodeParameters()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["URI_store"] = "http://localhost/Store.aspx?tab=1"
        }).Build();
        var link = PersonDossierLinks.Resolve("@store", "name=Счет&sectionId=@id", 9, 7, 1, config);
        Assert.Equal(1, link.Address.Count(c => c == '?'));
        Assert.Contains("%D0%A1%D1%87%D0%B5%D1%82", link.Address);
        Assert.Contains("sectionId=7", link.Address);
        Assert.Contains("type=1", PersonDossierLinks.Resolve(null, null, 9, 7, 1, config).Address);
        Assert.Contains("type=2&act=1", PersonDossierLinks.Resolve("aspect.aspx", null, 10, 7, 2, config).Address);
        Assert.Contains("idclient=7", PersonDossierLinks.Resolve("/Form.aspx", null, 1, 7, 1, config).Address);
        Assert.False(PersonDossierLinks.Resolve("@missing", null, 1, 7, 1, config).Available);
    }

    /// <summary>Отмена не меняет досье, подтверждённое изменение вызывает один общий возврат.</summary>
    [Fact]
    public async Task CancelAndAcceptUseSingleReturnHandler()
    {
        await using var ctx = RenderSections(out var page, out var connection, null, true,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(), Script.Rows(),
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(), Script.Rows());
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindComponents<ClayMenu>()));
        var before = connection.CommandLog.Count;
        var cancel = await InvokeDecision(page, "ApplyChangeAsync", JsonDocument.Parse("[]").RootElement.Clone());
        Assert.Equal("Rejected", cancel);
        Assert.Equal(before, connection.CommandLog.Count);
        var accepted = await InvokeDecision(page, "ApplyChangeAsync",
            JsonDocument.Parse("[{\"value\":90,\"label\":\"Ресурс\"}]").RootElement.Clone());
        Assert.Equal("Accepted", accepted);
        Assert.Equal(before + 4, connection.CommandLog.Count);
    }

    /// <summary>Справка использует зарегистрированный путь и один раз подключает F1.</summary>
    [Fact]
    public async Task HelpRegistersTopicAndF1Once()
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(new ClayAppSettings { UriWikiHelp = "https://example.test/forms" });
        var page = ctx.Render<ClayFormHelpButton>(parameters => parameters
            .Add(component => component.Form, new ClayFormHelp("persons/dossier")));
        Assert.Contains("https://example.test/forms/persons/dossier", page.Markup);
        Assert.Single(ctx.JSInterop.Invocations["ClayFormHelp.register"]);
        page.Render(parameters => parameters.Add(component => component.Form, new ClayFormHelp("persons/dossier")));
        Assert.Single(ctx.JSInterop.Invocations["ClayFormHelp.register"]);
        await ctx.DisposeAsync();
    }

    /// <summary>Встроенный режим не создаёт главное меню.</summary>
    [Fact]
    public async Task EmbeddedModeOmitsMainMenu()
    {
        await using var ctx = RenderSections(out var page, out _, null, false,
            Access(7, 0));
        page.WaitForAssertion(() => Assert.Empty(page.FindComponents<ClayMenu>()));
    }

    /// <summary>Клик ресурса один раз открывает его ID через общий механизм окон.</summary>
    [Fact]
    public async Task ResourceOpensOnceWithCurrentId()
    {
        await using var ctx = RenderSections(out var page, out _, "http://localhost/Resource.aspx", false,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(Resource(1, 19, 90)),
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(Resource(2, 19, 91)));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("button[aria-label='Открыть ресурс']")));
        await InvokeSection(page, "RefreshAsync", 19);
        page.Find("button[aria-label='Открыть ресурс']").Click();
        var calls = ctx.JSInterop.Invocations["clayFormWindow.open"];
        var call = Assert.Single(calls);
        Assert.Contains("id=91", call.Arguments[0]?.ToString());
    }

    /// <summary>Оба режима DateOld описывают отображение, а не хранение реквизитов.</summary>
    [Fact]
    public async Task HistoryMenuDescribesDisplayModes()
    {
        await using var ctx = RenderSections(out var page, out _, null, true,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(), Script.Rows());
        var popovers = ctx.Render<MudPopoverProvider>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindComponents<MudMenu>()));
        var menu = page.FindComponents<MudMenu>().Last();
        await menu.InvokeAsync(() => menu.Instance.OpenMenuAsync(new EventArgs(), false));
        Assert.Contains("Показать недействующие реквизиты", popovers.Markup);
        Assert.Contains("Показать недействующие реквизиты, склады и счета", popovers.Markup);
        Assert.DoesNotContain("Хранить старые реквизиты", popovers.Markup);
    }

    private static async Task InvokeSection(IRenderedComponent<PersonDossierSections> page, string name, params object[] args)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, args)!);
    }

    private static async Task<string> InvokeDecision(IRenderedComponent<PersonDossierSections> page, string name,
        JsonElement value)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return await page.InvokeAsync(async () =>
            (await (Task<ClaySelectReturnDecision>)method.Invoke(page.Instance, [value, CancellationToken.None])!).ToString());
    }

    private static BunitContext RenderSections(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, string? resource, bool showMenu = false, params ScriptEntry[] scripts)
    {
        var settings = new Dictionary<string, string?>();
        if (resource is not null) settings["URI_resource_form"] = resource;
        var ctx = BaseServices(out connection, settings, scripts);
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, 1)
            .Add(component => component.CurrentUser, new Employee { Id = 4 })
            .Add(component => component.ShowMainMenu, showMenu));
        return ctx;
    }

    private static BunitContext BaseServices(out ScriptedConnection connection,
        Dictionary<string, string?> settings, params ScriptEntry[] scripts)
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
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => scripted));
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        return ctx;
    }

    private static ScriptEntry Access(int id, int level) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static Dictionary<string, object?> Section(int id) => Script.Row(
        ("Id", id), ("PersonType", 1), ("ViewName", "Stores"), ("Caption", $"Раздел {id}"),
        ("MinLevelChecked", 0), ("MinLevelNotChecked", 0));
    private static Dictionary<string, object?> Resource(int id, int tab, int resourceId) => Script.Row(
        ("Код", id), ("Надпись", "Ресурс"), ("Поле", $"<span class='resourceRef' data-id='{resourceId}'>Ресурс</span>"),
        ("КодВкладки", tab), ("Порядок", id));
}
