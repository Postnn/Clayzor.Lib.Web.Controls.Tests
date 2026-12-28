using Bunit;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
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
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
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
            ["URI_directory"] = "http://localhost/Directory.aspx?tab=1",
            ["URI_requisites_form"] = "http://localhost/Requisites/Index",
            ["URI_natural_form"] = "http://localhost/Natural/Index"
        }).Build();
        var baseUri = new Uri("http://localhost/Persons/");
        var link = PersonDossierLinks.Resolve("@directory", "name=Счет&sectionId=@id", 9, 7, 1, config, baseUri);
        Assert.Equal(1, link.Address.Count(c => c == '?'));
        Assert.Contains("%D0%A1%D1%87%D0%B5%D1%82", link.Address);
        Assert.Contains("sectionId=7", link.Address);
        Assert.Contains("type=1", PersonDossierLinks.Resolve(null, null, 9, 7, 1, config, baseUri).Address);
        Assert.Contains("type=2&act=1", PersonDossierLinks.Resolve("aspect.aspx", null, 10, 7, 2, config, baseUri).Address);
        var local = PersonDossierLinks.Resolve("/Dossier.aspx", null, 1, 7, 1, config, baseUri);
        Assert.Equal("http://localhost/Persons/Dossier.aspx?idclient=7", local.Address);
        Assert.Equal("http://localhost/Persons/Dossier.aspx?tab=1",
            PersonDossierLinks.Resolve("/Dossier.aspx?tab=1", null, 1, 7, 1, config, baseUri).Address);
        foreach (var route in new[] { "Card", "Card.aspx", "Card/Index", "Natural", "Natural.aspx", "Natural/Index" })
            Assert.Equal($"http://localhost/Persons/{route}?idclient=7",
                PersonDossierLinks.Resolve("/" + route, null, 1, 7, 1, config, baseUri).Address);
        Assert.False(PersonDossierLinks.Resolve("/Form.aspx", null, 1, 7, 1, config, baseUri).Available);
        Assert.False(PersonDossierLinks.Resolve("@missing", null, 1, 7, 1, config, baseUri).Available);
        var defaults = new ConfigurationBuilder().Build();
        Assert.Equal("http://localhost/Persons/Card.aspx?idclient=7",
            PersonDossierLinks.Resolve(null, null, 9, 7, 1, defaults, baseUri).Address);
        foreach (var route in new[] { "Contact.aspx", "Link.aspx" })
            Assert.Equal($"http://localhost/Persons/{route}?idclient=7",
                PersonDossierLinks.Resolve(route, null, 1, 7, 1, defaults, baseUri).Address);
        foreach (var side in new[] { "Parent", "Child" })
        foreach (var type in Enumerable.Range(1, 4))
        {
            var parameters = $"@link_{char.ToLowerInvariant(side[0])}{type}_Params";
            var target = PersonDossierLinks.Resolve("Link.aspx", parameters, 1, 7, 1, defaults, baseUri);
            Assert.Equal($"http://localhost/Persons/Link.aspx?PersonLink{side}=7&PersonLinkType={type}", target.Address);
            Assert.False(PersonDossierLinks.Resolve("https://example.test/Persons/Link.aspx", parameters, 1, 7, 1, defaults, baseUri).Available);
        }
        foreach (var route in new[] { "../Link.aspx", "//unknown/Link.aspx", "unknown.aspx" })
            Assert.False(PersonDossierLinks.Resolve(route, null, 1, 7, 1, defaults, baseUri).Available);
        Assert.True(PersonDossierLinks.Resolve("http://localhost/Store.aspx", null, 1, 7, 1, config, baseUri).Available);
        Assert.True(PersonDossierLinks.Resolve("http://localhost/Card.aspx", null, 1, 7, 1, config, baseUri).Available);
    }

    /// <summary>Отмена не меняет досье, подтверждённое изменение вызывает один общий возврат.</summary>
    [Fact]
    public async Task CancelAndAcceptUseSingleReturnHandler()
    {
        await using var ctx = RenderSections(out var page, out var connection, null, true,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(), Script.Rows(),
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(), Script.Rows());
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[role=menubar] > li > [role=menuitem]")));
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
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[role=menubar] > li > [role=menuitem]")));
    }

    /// <summary>Клик ресурса один раз открывает его ID через общий механизм окон.</summary>
    [Fact]
    public async Task ResourceOpensOnceWithCurrentId()
    {
        await using var ctx = RenderSections(out var page, out _, "http://localhost/Resource.aspx", false,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(Resource(1, 19, 90)),
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(Resource(2, 19, 91)));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("button[aria-label^='Открыть ресурс:']")));
        await InvokeSection(page, "RefreshAsync", 19);
        page.Find("button[aria-label^='Открыть ресурс:']").Click();
        var calls = ctx.JSInterop.Invocations["clayFormWindow.open"];
        var call = Assert.Single(calls);
        Assert.Contains("id=91", call.Arguments[0]?.ToString());
    }

    /// <summary>Отмена создания не закрывает новое меню владельца.</summary>
    [Fact]
    public async Task MenuKeepsViewOpenAfterLateCancel()
    {
        await using var ctx = RenderSections(out var page, out _, null, true,
            Access(7, 2), Script.Rows(), Script.Rows());
        await page.WaitForElement("button[title='Лицо']").ClickAsync();
        var pending = page.Find("button[title='Новое физическое лицо']").ClickAsync();
        page.WaitForAssertion(() => Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        var call = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
        Assert.Contains("/Natural.aspx?", call.Arguments[0]!.ToString());
        await page.Find("button[title='Вид']").ClickAsync();
        Assert.Equal(3, page.FindAll("[role=menuitemcheckbox]").Count);
        await ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>().CancelAsync(call.Arguments[1]!.ToString()!);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, page.FindAll("[role=menuitemcheckbox]").Count);
        await page.Find("button[title='Лицо']").ClickAsync();
        Assert.Single(page.FindAll("button[title='Поиск лица']"));
    }

    /// <summary>Поздняя проверка прав не открывает старую команду поверх нового выбора.</summary>
    [Fact]
    public async Task MenuIgnoresLatePermissionCheck()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var actor = Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1));
        await using var ctx = RenderSections(out var page, out _, null, true, Access(7, 2), Script.Rows(),
            Script.Rows(Script.Row(("Id", 1), ("Caption", "Контакт"), ("FormUrl", "Contact.aspx")),
                        Script.Row(("Id", 9), ("Caption", "Реквизиты"), ("FormUrl", null))),
            new ScriptEntry { Rows = [actor], Started = started, Release = release }, Script.Rows(actor), Script.Rows(), Script.Rows());
        var opened = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.JSInterop.SetupVoid("claySelectAdvancedSearch.open", invocation =>
        {
            opened.TrySetResult(invocation.Arguments[0]!.ToString()!);
            return true;
        }).SetVoidResult();
        var add = "button[title='Добавить к лицу']";
        await page.WaitForElement(add).ClickAsync();
        var first = page.Find("button[title='Контакт']").ClickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await page.Find(add).ClickAsync();
            var second = page.Find("button[title='Реквизиты']").ClickAsync();
            // Обе проверки используют один DbManager. Вторая команда уже принята, но ждёт подключения.
            Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
            release.TrySetResult();
            Assert.Contains("/Card.aspx?", await opened.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
            await ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>().CancelAsync(call.Arguments[1]!.ToString()!);
            await second.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); }
    }

    /// <summary>Назначения без строк доступны из меню, если роль допускает выбор.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public async Task EmptyAssignmentsKeepPermittedCommands(int level, bool canAssign)
    {
        await using var ctx = RenderSections(out var page, out _, null, true,
            Access(7, level), Script.Rows(
                Script.Row(("Id", 10), ("ViewName", "PersonTypes"), ("ListEditCommand", "choosetypes")),
                Script.Row(("Id", 12), ("ViewName", "ResponsibleEmpls"), ("ListEditCommand", null))),
            Script.Rows(), Script.Rows());
        await page.WaitForElement("button[title='Добавить к лицу']").ClickAsync();
        Assert.Empty(page.FindAll("[data-section-id]"));
        Assert.Single(page.FindAll("[role=menu] button[title='Типы лиц']"));
        Assert.Equal(canAssign, page.FindAll("[role=menu] button[title='Ответственные сотрудники']").Count == 1);
    }

    /// <summary>Оба режима DateOld описывают отображение, а не хранение реквизитов.</summary>
    [Fact]
    public async Task HistoryMenuDescribesDisplayModes()
    {
        await using var ctx = RenderSections(out var page, out _, null, true,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(), Script.Rows());
        await page.WaitForElement("[role=menubar] button[title='Вид']").ClickAsync();
        Assert.Contains("Показать недействующие реквизиты", page.Find("[role=menu]").TextContent);
        Assert.Contains("Показать недействующие реквизиты, склады и счета", page.Find("[role=menu]").TextContent);
        Assert.DoesNotContain("Хранить старые реквизиты", page.Find("[role=menu]").TextContent);
    }

    /// <summary>Редактор версии получает одиночный items, ID записи/секции и hideOldVer только при входном флаге.</summary>
    [Fact]
    public async Task PropsEditorUsesSingleItemsAndHideOldVersion()
    {
        await using var ctx = RenderSections(out var page, out _, null, false, Access(7, 0));
        page.Instance.HideOldVersion = true;
        var definition = new PersonDossierSection { Id = 6, ViewName = "Props", FormUrl = "http://localhost/Requisites/Index" };
        var row = new PersonDossierContextRow { Id = 77, Caption = "Дата@" };
        var pending = await StartSection(page, "EditPropsAsync", definition, row);
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var query = QueryHelpers.ParseQuery(new Uri(call.Arguments[0]!.ToString()!).Query);
        Assert.Equal("77", query["id"].ToString());
        Assert.Equal("6", query["sectionId"].ToString());
        Assert.Equal("true", query["hideOldVer"].ToString());
        Assert.Equal("1", query["return"].ToString());
        Assert.Equal("items", query["returnFormat"].ToString());
        Assert.Equal(false, call.Arguments[3]);
        Assert.Equal(true, call.Arguments[4]);
        await ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>().CancelAsync(call.Arguments[1]!.ToString()!);
        await pending;
    }

    /// <summary>Подтверждённое создание завершает возврат при сбое окна; повторяется только навигация по сохранённому ID.</summary>
    [Fact]
    public async Task CreatedPersonDoesNotRepeatSaveWhenNavigationFails()
    {
        await using var ctx = RenderSections(out var page, out var connection, null, false,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows());
        var open = ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true);
        open.SetResult(false);
        var decision = await InvokeDecision(page, "ApplyCreatedAsync",
            JsonDocument.Parse("[{\"value\":90,\"label\":\"Новое лицо\"}]").RootElement.Clone());
        Assert.Equal("Accepted", decision);
        page.WaitForAssertion(() => Assert.Contains("Лицо 90 создано", page.Markup));
        var reads = connection.CommandLog.Count;
        open.SetResult(true);
        page.Find("button[aria-label='Открыть созданное лицо']").Click();
        page.WaitForAssertion(() => Assert.DoesNotContain("Лицо 90 создано", page.Markup));
        Assert.Equal(reads, connection.CommandLog.Count);
        Assert.Equal(2, ctx.JSInterop.Invocations["clayFormWindow.open"].Count);
        Assert.All(ctx.JSInterop.Invocations["clayFormWindow.open"], call => Assert.Contains("id=90", call.Arguments[0]?.ToString()));
    }

    /// <summary>После успешной дочерней записи сбой чтения даёт отдельный повтор без повторной записи.</summary>
    [Fact]
    public async Task AcceptedChangeOffersReadRetry()
    {
        await using var ctx = RenderSections(out var page, out _, null, false,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(),
            Script.Error(SqlExceptionFactory.Create(207, "read failed")),
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(Resource(4, 19, 91)));
        var decision = await InvokeDecision(page, "ApplyChangeAsync",
            JsonDocument.Parse("[{\"value\":90,\"label\":\"Изменено\"}]").RootElement.Clone());
        Assert.Equal("Accepted", decision);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("button[aria-label='Повторить чтение']")));
        page.Find("button[aria-label='Повторить чтение']").Click();
        page.WaitForAssertion(() => Assert.Contains("Ресурс", page.Markup));
    }

    /// <summary>Разбираются только положительные ID непосредственно на a.resourceRef, включая двух соседей.</summary>
    [Fact]
    public void ResourceParserReadsIndependentAnchors()
    {
        var field = "Обычный <span data-id=\"17\">текст &lt;без кода&gt;</span>" +
            "<a class='other resourceRef' data-id='81'><b>Бумага</b></a>" +
            "<a data-id='82' class=\"resourceRef\">Плёнка</a>" +
            "<a class='resourceRef' data-id='-3'>Отрицательный</a><a class='resourceRef'>Без ID</a>";
        var resources = PersonResourceReferenceParser.Read(field);
        Assert.Equal([81, 82], resources.Select(item => item.Id));
        Assert.Equal(["Бумага", "Плёнка"], resources.Select(item => item.Caption));
        Assert.Empty(PersonResourceReferenceParser.Read("2 &lt; 3, resourceRef data-id=17"));
    }

    /// <summary>Две ссылки одной строки открывают собственные ID после обновления.</summary>
    [Fact]
    public async Task TwoResourcesOpenTheirOwnIds()
    {
        var row = Script.Row(("Код", 1), ("Надпись", "Ресурсы"),
            ("Поле", "<span data-id='17'>Договор</span><a class='resourceRef' data-id='81'>Бумага</a><a class='resourceRef' data-id='82'>Плёнка</a>"),
            ("КодВкладки", 19), ("Порядок", 1));
        await using var ctx = RenderSections(out var page, out _, "http://localhost/Resource.aspx", false,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(row));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("button[aria-label^='Открыть ресурс:']").Count));
        page.FindAll("button[aria-label^='Открыть ресурс:']")[1].Click();
        page.FindAll("button[aria-label^='Открыть ресурс:']")[0].Click();
        var calls = ctx.JSInterop.Invocations["clayFormWindow.open"];
        Assert.Equal(2, calls.Count);
        Assert.Contains("id=82", calls[0].Arguments[0]?.ToString());
        Assert.Contains("id=81", calls[1].Arguments[0]?.ToString());
        Assert.DoesNotContain("id=17", calls[0].Arguments[0]?.ToString());
    }

    /// <summary>Отсутствие общего скрипта оставляет кнопку справки и форму доступными.</summary>
    [Fact]
    public void HelpScriptFailureDoesNotDiscardForm()
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(new ClayAppSettings { UriWikiHelp = "https://example.test/forms" });
        ctx.JSInterop.SetupVoid("ClayFormHelp.register").SetException(new JSException("missing"));
        var page = ctx.Render<ClayFormHelpButton>(parameters => parameters
            .Add(component => component.Form, new ClayFormHelp("persons/dossier")));
        Assert.NotNull(page.Find("a[href='https://example.test/forms/persons/dossier']"));
    }

    /// <summary>При отсутствии внешней настройки доступен местный редактор реквизитов.</summary>
    [Fact]
    public async Task LocalEditorIsAvailableFromMenu()
    {
        await using var ctx = RenderSections(out var page, out _, null, true,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(),
            Script.Rows(Script.Row(("Id", 9), ("Caption", "Изменить реквизиты"), ("RolesAccess", null))));
        await page.WaitForElement("[role=menubar] button[title='Добавить к лицу']").ClickAsync();
        var item = page.WaitForElement("[role=menu] button[title='Изменить реквизиты']");
        Assert.False(item.HasAttribute("disabled"));
    }

    private static async Task<Task> StartSection(IRenderedComponent<PersonDossierSections> page, string name, params object[] args)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Task? operation = null;
        await page.InvokeAsync(() => { operation = (Task)method.Invoke(page.Instance, args)!; });
        return operation!;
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

    /// <summary>Из заголовка Info открывается лицо, без параметров исторической карточки. Возврат адресован владельцу.</summary>
    [Theory]
    [InlineData(1, "EditJuridical", "/Juridical.aspx")]
    [InlineData(2, "editnatural", "/Natural.aspx")]
    public async Task EditDossierIdentity(int type, string command, string path)
    {
        await using var ctx = BaseServices(out var db, new(), Access(7, 2),
            Script.Rows(Script.Row(("Id", 1), ("PersonType", type), ("Caption", "Основные данные"),
                ("ViewName", "Info"), ("ListEditCommand", command))),
            Script.Rows(Script.Row(("Код", 99), ("КодВкладки", 1), ("Поле", "Лицо"))), Script.Rows());
        var reloads = 0;
        var page = ctx.Render<PersonDossierSections>(args => args.Add(x => x.PersonId, 7)
            .Add(x => x.PersonType, type).Add(x => x.CurrentUser, new Employee { Id = 4 })
            .Add(x => x.Clid, 12).Add(x => x.PersonChanged, () => { reloads++; }));
        var opening = page.WaitForElement("button[aria-label='Изменить данные лица']").ClickAsync();
        page.WaitForAssertion(() => Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        var call = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
        var url = new Uri(call.Arguments[0]!.ToString()!);
        Assert.Equal(path, url.AbsolutePath);
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("7", query["personID"].ToString());
        Assert.Equal("1", query["sectionId"].ToString());
        Assert.Equal("12", query["clid"].ToString());
        Assert.Equal("items", query["returnFormat"].ToString());
        Assert.False(query.ContainsKey("id") || query.ContainsKey("act"));
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var key = call.Arguments[1]!.ToString()!;
        JsonElement Reply(int id) => JsonSerializer.SerializeToElement(new[] { new { value = id, label = "Лицо" } });
        Assert.Equal("Rejected", await service.ApplyAsync(key, 1, Reply(8)));
        Assert.Equal(0, reloads);
        Assert.Equal("Accepted", await service.ApplyAsync(key, 2, Reply(7)));
        await opening.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, reloads);
        Assert.Equal(0, db.CommittedTransactions);
    }

    /// <summary>P16. Отсутствие DS_Buh не блокирует данные других секций.</summary>
    [Fact]
    public async Task P16MissingAccountingKeepsResource()
    {
        await using var ctx = RenderSections(out var page, out _, "http://localhost/Resource", false,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(Resource(1, 19, 90)));
        page.WaitForElement("button[aria-label^='Открыть ресурс:']");
        Assert.DoesNotContain("задолженности недоступны", page.Markup);
    }

    /// <summary>P18. Кнопки вызывают разные получатели. Реквизиты открываются только для бизнес-проекта.</summary>
    [Theory]
    [InlineData("Печать", true)]
    [InlineData("Реквизиты", true)]
    [InlineData("Реквизиты", false)]
    [InlineData("Документы", true)]
    public async Task P18DocumentMenu(string command, bool project)
    {
        ScriptEntry Snapshot(bool hasProject) => Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2),
            ("Verified", true), ("BusinessProjectId", hasProject ? 42 : null)));
        var settings = new Dictionary<string, string?> { ["URI_store_person"] = "https://example.test/StorePerson.aspx" };
        await using var ctx = BaseServices(out _, settings, Snapshot(true), Script.Rows(Section(19)),
            Script.Rows(Resource(1, 19, 90)), Script.Rows(), Snapshot(project));
        var archive = new PersonArchiveP18Tests.Client("0");
        ctx.Services.AddSingleton<IPersonArchiveClient>(archive);
        var page = ctx.Render<PersonDossierSections>(args => args.Add(x => x.PersonId, 7)
            .Add(x => x.PersonType, 1).Add(x => x.CurrentUser, new Employee { Id = 4 }).Add(x => x.ShowMainMenu, true));
        await page.WaitForElement("[role=menubar] button[title='Лицо']").ClickAsync();
        await page.FindAll("[role=menu] button").Single(x => x.TextContent.Trim() == command).ClickAsync();
        var printCalls = ctx.JSInterop.Invocations["window.print"];
        Assert.Equal(command == "Печать" ? 1 : 0, printCalls.Count);
        if (command == "Печать") Assert.False(string.IsNullOrWhiteSpace(printCalls.Single().Arguments[0] as string));
        Assert.Equal(command == "Документы" ? 1 : 0, archive.Calls.Count);
        var calls = ctx.JSInterop.Invocations["clayFormWindow.open"];
        if (command == "Реквизиты" && project)
        {
            var call = Assert.Single(calls);
            Assert.Equal("https://example.test/StorePerson.aspx?personId=7", call.Arguments[0]);
            Assert.Equal("_storePerson7", call.Arguments[1]);
        }
        else Assert.Empty(calls);
    }

    /// <summary>P18. При появлении бизнес-проекта в текущем разделе появляется команда.</summary>
    [Fact]
    public async Task P18ProjectChangesDuringRefresh()
    {
        var project = Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true), ("BusinessProjectId", 4)));
        await using var ctx = RenderSections(out var page, out _, null, true,
            Access(7, 2), Script.Rows(Section(19)), Script.Rows(Resource(1, 19, 90)), Script.Rows(),
            project, Script.Rows(Section(19)), Script.Rows(Resource(2, 19, 91)), Script.Rows());
        await InvokeSection(page, "RefreshAsync", 19);
        await page.WaitForElement("[role=menubar] button[title='Лицо']").ClickAsync();
        Assert.Contains("Реквизиты", page.Find("[role=menu]").TextContent);
    }

    /// <summary>Редактирование видимых назначений из досье не удаляет скрытые типы.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe039EditTypesInDossier(bool allowed)
    {
        ScriptEntry Grant() => Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 4), ("Verified", true), ("PersonType", 1)));
        ScriptEntry Definition(bool edit = true) => Script.Rows(Script.Row(("Id", 10), ("ListEditCommand", edit ? "choosetypes" : ""), ("ViewName", "PersonTypes"),
            ("Caption", "Типы лиц"), ("PersonType", 1), ("MinLevelChecked", 2), ("MinLevelNotChecked", 2)));
        ScriptEntry Current() => Script.Rows(
            Script.Row(("TypeId", 1), ("EmployeeId", 0), ("Visible", true)),
            Script.Row(("TypeId", 2), ("EmployeeId", 0), ("Visible", true)),
            Script.Row(("TypeId", 9), ("EmployeeId", 0), ("Visible", false)));
        ScriptEntry Display(string text) => Script.Rows(Script.Row(("Код", 1), ("КодВкладки", 10),
            ("Надпись", "Тема"), ("Поле", text)));
        var available = PersonTypeSelectionTests.TypedRows(Enumerable.Range(1, 3).Select(i =>
            Script.Row(("Id", i), ("CatalogId", i), ("ThemeId", 7),
                ("CatalogName", $"Каталог {i}"), ("ThemeName", "Тема"))).ToArray());
        var employee = Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
        await using var ctx = BaseServices(out var db, new(), Grant(), Definition(), Display("До"), Script.Rows(), Grant(), Definition(), Current(), available,
            employee, Script.Rows(), Current(), Grant(), Definition(allowed), Script.Rows(Script.Row(("Id", 2)), Script.Row(("Id", 3))),
            new ScriptEntry { AffectedRows = 1 }, new ScriptEntry { AffectedRows = 1 }, Grant(), Definition(), Display("После"), employee, Script.Rows(), Script.Rows());
        var dialogs = ctx.Render<MudDialogProvider>();
        var page = ctx.Render<PersonDossierSections>(args => args.Add(x => x.PersonId, 7).Add(x => x.PersonType, 1)
            .Add(x => x.CurrentUser, new Employee { Id = 4 }).Add(x => x.ShowMainMenu, true));
        page.WaitForAssertion(() => Assert.Contains("До", page.Markup));
        var pending = page.Find("button[aria-label='Изменить типы лиц']").ClickAsync();
        dialogs.WaitForElement(".clay-checkbox");
        await dialogs.FindAll(".clay-checkbox")[0].ClickAsync();
        await dialogs.FindAll(".clay-checkbox")[2].ClickAsync();
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        if (!allowed)
        {
            Assert.DoesNotContain(SQLQueries.SP_PersonTypeWrite, db.CommandLog);
            Assert.Equal(0, db.CommittedTransactions);
            return;
        }
        Assert.Contains("После", page.Markup);
        var writes = db.CommandLog.Select((sql, i) => (sql, i)).Where(x => x.sql == SQLQueries.SP_PersonTypeWrite)
            .Select(x => db.ParameterLog[x.i]).ToArray();
        Assert.Equal([1, 3], writes.Select(x => (int)x["КодТипаЛица"]!));
        Assert.Equal([2, 1], writes.Select(x => (int)x["WhatDo"]!));
        Assert.Equal(1, db.CommittedTransactions);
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
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), false) { AllowTransactions = true };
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
        ("Код", id), ("Надпись", "Ресурс"), ("Поле", $"<a class='resourceRef' data-id='{resourceId}'>Ресурс</a>"),
        ("КодВкладки", tab), ("Порядок", id));

    /// <summary>Двойное подтверждение не отправляет второй запрос проверки лица.</summary>
    [Fact]
    public async Task Pe009VerifyOnce()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptEntry Snapshot(bool flag) => Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 4),
            ("Verified", flag), ("PersonType", 1), ("Nickname", "Лицо")));
        ScriptEntry Actor() => Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
        var write = new ScriptEntry { Rows = [], Started = started, Release = release,
            SetReaderOutputs = parameters => parameters.Cast<System.Data.Common.DbParameter>()
                .Single(x => x.Direction == System.Data.ParameterDirection.ReturnValue).Value = 7 };
        await using var ctx = RenderSections(out var page, out var db, null, true,
            Snapshot(false), Script.Rows(), Script.Rows(), Actor(), Script.Rows(), Snapshot(false), Snapshot(false), write,
            Snapshot(true), Script.Rows(), Actor(), Script.Rows(), Script.Rows());
        var button = page.WaitForElement("button[aria-label='Проверить лицо']");
        var action = page.FindComponents<ClayButton>().Single(x => x.Instance.Text == "Проверить лицо").Instance.OnClick;
        var pending = button.ClickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.True(page.Find("button[aria-label='Проверить лицо']").HasAttribute("disabled"));
            await page.InvokeAsync(() => action.InvokeAsync());
        }
        finally { release.SetResult(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(db.CommandLog, x => x == SQLQueries.SP_PersonJuridicalCardSave);
        Assert.NotNull(page.Find("button[aria-label='Снять проверку']"));
    }
}
