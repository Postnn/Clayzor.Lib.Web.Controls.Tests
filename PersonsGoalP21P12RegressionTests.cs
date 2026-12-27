using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Select;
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

/// <summary>Регрессии отдельного Goal исправлений P21/P12.</summary>
public sealed class PersonsGoalP21P12RegressionTests
{
    /// <summary>Инициализирует сопоставления русских имён колонок.</summary>
    public PersonsGoalP21P12RegressionTests() => DapperColumnMapper.Initialize();

    /// <summary>Пустой ответ не является подтверждением удаления исходных пар.</summary>
    [Fact]
    public async Task EmptyResponsibleResponseWithoutConfirmationDoesNotDelete()
    {
        await using var ctx = RenderSections(out var page, out var connection, out var provider, out _, false, true,
            Access(7, 2), Script.Rows(ResponsibleSection()), Script.Rows(ResponsibleRow(4), ResponsibleRow(8)),
            Script.Rows(), Current((4, true), (8, false)), Access(7, 2), Write(), Write(),
            Access(7, 2), Script.Rows(ResponsibleSection()), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 8", page.Markup));
        var pending = await StartResponsibleReturn(page, [4, 8], "[]");
        if (!pending.IsCompleted)
        {
            provider.WaitForElement(".mud-dialog");
            await provider.FindAll("button").Single(button => button.TextContent.Contains("Отмена")).ClickAsync();
        }
        Assert.Empty(connection.CommandLog.Where(sql => sql == SQLQueries.DELETE_ResponsibleEmployee));
        Assert.Equal(ClaySelectReturnDecision.Rejected, await pending);
        Assert.Contains("Сотрудник 4", page.Markup);
        Assert.Contains("Сотрудник 8", page.Markup);
    }

    /// <summary>Неполное восстановление selectedid не разрешает вернуть часть исходного набора.</summary>
    [Fact]
    public async Task IncompleteInitialSelectionCannotBeReturned()
    {
        await using var ctx = RenderUsersSelection("4,8", out var page, out var connection,
            Script.Rows(), Script.Rows(Script.Row(("Id", 4), ("Name", "Сотрудник 4"))), Script.Rows(), Script.Rows());
        page.WaitForAssertion(() => Assert.True(connection.CommandLog.Count >= 4));
        var save = page.FindAll("button").Single(button => button.TextContent.Trim() == "Сохранить");
        Assert.True(save.HasAttribute("disabled"));
        Assert.Contains("Повторить", page.Markup);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>SQL-ошибка начального набора допускает только повторное чтение, затем полный набор можно вернуть.</summary>
    [Fact]
    public async Task InitialSelectionSqlFailureCanRetryWithoutReturningPartialSet()
    {
        await using var ctx = RenderUsersSelection("4,8", out var page, out var connection,
            Script.Rows(), Script.Error(SqlExceptionFactory.Create(50000, "names")), Script.Rows(), Script.Rows(),
            Script.Rows(Script.Row(("Id", 4), ("Name", "Сотрудник 4")), Script.Row(("Id", 8), ("Name", "Сотрудник 8"))));
        page.WaitForAssertion(() => Assert.True(connection.CommandLog.Count >= 4));
        Assert.True(page.FindAll("button").Single(button => button.TextContent.Trim() == "Сохранить").HasAttribute("disabled"));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        await page.Find("button[aria-label='Повторить чтение']").ClickAsync();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("#users-selected-grid button[aria-label='Исключить']").Count));
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Сохранить").ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        var result = JsonSerializer.SerializeToElement(call.Arguments[1]);
        Assert.Equal([4, 8], result.EnumerateArray().Select(item => item.GetProperty("value").GetInt32()).ToArray());
    }

    /// <summary>Повреждённый selectedid запрещает возврат и не запускает чтение подписей.</summary>
    [Fact]
    public async Task DamagedInitialSelectionCannotBeReturned()
    {
        await using var ctx = RenderUsersSelection("4,bad,8", out var page, out var connection,
            Script.Rows(), Script.Rows(), Script.Rows());
        page.WaitForAssertion(() => Assert.Equal(3, connection.CommandLog.Count));
        Assert.Contains("Некорректный список", page.Markup);
        Assert.True(page.FindAll("button").Single(button => button.TextContent.Trim() == "Сохранить").HasAttribute("disabled"));
        Assert.Empty(page.FindAll("button[aria-label='Повторить чтение']"));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Штатная пустая выборка Users остаётся осознанным действием пользователя.</summary>
    [Fact]
    public async Task EmptyInitialSelectionRemainsValid()
    {
        await using var ctx = RenderUsersSelection("", out var page, out var connection,
            Script.Rows(), Script.Rows(), Script.Rows());
        page.WaitForAssertion(() => Assert.Equal(3, connection.CommandLog.Count));
        var save = page.FindAll("button").Single(button => button.TextContent.Trim() == "Сохранить");
        Assert.False(save.HasAttribute("disabled"));
        await save.ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(0, JsonSerializer.SerializeToElement(call.Arguments[1]).GetArrayLength());
    }

    /// <summary>Снятие себя через Users и подтверждение записывает один DELETE, затем очищает всё досье.</summary>
    [Fact]
    public async Task SelfRemovalThroughDossierWritesOnceAndClearsParent()
    {
        DapperColumnMapper.Initialize();
        using var users = new ScriptedConnection(new([Script.Rows(),
            Script.Rows(Script.Row(("Name", "PersonDSectionsJ"), ("Value", "12"))), Script.Rows()]), true);
        using var persons = new ScriptedConnection(new([
            Access(7, 2), Script.Rows(Script.Row(("Id", 7), ("Name", "Досье организации"), ("CardType", 1))),
            Access(7, 2), Script.Rows(ResponsibleSection()), Script.Rows(ResponsibleRow(4), ResponsibleRow(8)),
            Current((4, true), (8, false)), Access(7, 2),
            Script.Rows(Script.Row(("КодСотрудника", 8))), Write(), Access(7, 0)
        ]), true) { AllowTransactions = true };
        var errors = new ClayErrorService();
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_user_search"] = "http://localhost/Users/search" }).Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => users));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => persons));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/Dossier.aspx?id=7&PersonMainMenu=false");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        var provider = ctx.Render<MudDialogProvider>();
        var page = ctx.Render<Kesco.App.Web.Persons.Components.Pages.Dossier>();
        page.WaitForAssertion(() => Assert.Contains("Сотрудник 8", page.Markup));

        var opening = page.Find("button[aria-label='Изменить ответственных сотрудников']").ClickAsync();
        page.WaitForAssertion(() => Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        var open = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"].Single();
        var address = new Uri(open.Arguments[0]!.ToString()!);
        Assert.Equal("4,8", Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(address.Query)["selectedid"]);
        Assert.Equal("items", Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(address.Query)["returnFormat"]);
        var requestId = open.Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        Task<string>? applying = null;
        await page.InvokeAsync(() =>
        {
            applying = service.ApplyAsync(requestId, 1,
                JsonSerializer.SerializeToElement(new[] { new { value = 8, label = "Сотрудник 8" } }));
        });
        provider.WaitForElement(".mud-dialog");
        Assert.Contains("Будут сняты: 4", provider.Markup);
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Подтвердить изменение")).ClickAsync();
        Assert.Equal("Accepted", await applying!);
        await opening;
        page.WaitForAssertion(() => Assert.Contains("Лицо недоступно.", page.Markup));
        Assert.DoesNotContain("Досье организации", page.Markup);
        Assert.Empty(page.FindComponents<PersonDossierSections>());
        Assert.Empty(page.FindAll("[role=menubar] > li > [role=menuitem]"));
        Assert.Equal(1, persons.CommandLog.Count(sql => sql == SQLQueries.DELETE_ResponsibleEmployee));
        var delete = persons.CommandLog.FindIndex(sql => sql == SQLQueries.DELETE_ResponsibleEmployee);
        Assert.Equal(4, persons.ParameterLog[delete]["EmployeeId"]);
        Assert.Equal(1, persons.CommittedTransactions);
        Assert.Equal(10, persons.CommandLog.Count);
    }

    /// <summary>Reload получает свежие роли и удаляет меню после их отзыва.</summary>
    [Fact]
    public async Task ReloadUsesFreshRolesAndRemovesRevokedMenu()
    {
        await using var ctx = RenderSections(out var page, out var connection, out _, out _, true, false,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Row(7, "начальная")), Script.Rows(),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Row(7, "с ролью")), CurrentEmployee(),
            Script.Rows(Script.Row(("RoleId", 11), ("PersonId", 7))),
            Script.Rows(Script.Row(("Id", 2), ("Caption", "Новая команда"), ("RolesAccess", "11"))),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Row(7, "без роли")), CurrentEmployee(), Script.Rows(),
            Script.Rows(Script.Row(("Id", 2), ("Caption", "Новая команда"), ("RolesAccess", "11"))));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("[role=menubar] > li > [role=menuitem]").Count));
        await Invoke(page, "ReloadAsync");
        Assert.Contains(SQLQueries.SELECT_ТекущиеРолиДляСотрудника, connection.CommandLog);
        var grants = (IEnumerable<EmployeeRoleGrant>)typeof(Employee).GetField("_roleGrants",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance.CurrentUser)!;
        var grant = Assert.Single(grants);
        Assert.Equal(11, grant.RoleId);
        Assert.Equal(7, grant.PersonId);
        Assert.True(page.Instance.CurrentUser.HasRole(Роли.Администратор_Лиц, EmployeeRoleScope.PersonOrGlobal, 7));
        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll("[role=menubar] > li > [role=menuitem]").Count));
        await page.WaitForElement("[role=menubar] button[title='Добавить к лицу']").ClickAsync();
        Assert.Contains("Новая команда", page.Markup);
        await Invoke(page, "ReloadAsync");
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("[role=menubar] > li > [role=menuitem]").Count));
    }

    /// <summary>Начальные отсутствие лица и отказ очищают досье и не запускают меню.</summary>
    [Fact]
    public async Task InitialMissingAndDeniedSkipMenu()
    {
        await using var missingCtx = RenderSections(out var missing, out var missingConnection, out _, out var missingMessages, true, true,
            Script.Rows());
        missing.WaitForAssertion(() => Assert.Equal("Лицо не найдено.", Assert.Single(missingMessages)));
        Assert.Single(missingConnection.CommandLog);
        Assert.Empty(missing.FindAll("[role=menubar]"));

        await using var deniedCtx = RenderSections(out var denied, out var deniedConnection, out _, out var deniedMessages, true, true,
            Access(7, 0));
        denied.WaitForAssertion(() => Assert.Equal("Лицо недоступно.", Assert.Single(deniedMessages)));
        Assert.Single(deniedConnection.CommandLog);
        Assert.Empty(denied.FindAll("[role=menubar]"));
    }

    /// <summary>Частичный Refresh при отзыве доступа очищает всё досье без связанного чтения меню.</summary>
    [Fact]
    public async Task RefreshAccessLossClearsDossierAndSkipsMenu()
    {
        await using var ctx = RenderSections(out var page, out var connection, out _, out var unavailable, true, true,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Row(7, "прежние данные")),
            Script.Rows(Script.Row(("Id", 1), ("Caption", "Старая команда"), ("RolesAccess", null))), Access(7, 0));
        page.WaitForAssertion(() => Assert.Contains("прежние данные", page.Markup));
        await Invoke(page, "RefreshAsync", 7);
        Assert.Equal("Лицо недоступно.", Assert.Single(unavailable));
        Assert.DoesNotContain("прежние данные", page.Markup);
        Assert.Empty(page.FindAll("[role=menubar] > li > [role=menuitem]"));
        Assert.Equal(5, connection.CommandLog.Count);
    }

    /// <summary>Ошибка меню сохраняет прочитанную секцию и удаляет старые динамические команды.</summary>
    [Fact]
    public async Task MenuFailureKeepsSectionsWithoutStaleDynamicCommands()
    {
        await using var ctx = RenderSections(out var page, out _, out _, out _, true, true,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Row(7, "доступные данные")),
            Script.Error(SqlExceptionFactory.Create(50000, "menu")));
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить меню", page.Markup));
        Assert.Contains("доступные данные", page.Markup);
        Assert.Equal(2, page.FindAll("[role=menubar] > li > [role=menuitem]").Count);
    }

    /// <summary>Дубликаты ID отклоняются до транзакции вместо молчаливой нормализации.</summary>
    [Fact]
    public async Task DuplicateResponsibleIdsAreRejectedBeforeDml()
    {
        using var connection = new ScriptedConnection(new([Current((4, true)), Access(7, 2),
            Script.Rows(Script.Row(("КодСотрудника", 4)))]), false) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        var result = await ResponsibleEmployeeWriteData.MergeAsync(db, new(7, 4, [4], [4, 4]));
        Assert.Equal(ResponsibleWriteStatus.Denied, result);
        Assert.Empty(connection.CommandLog);
    }

    /// <summary>Потеря доступа при Reload очищает старые секции и меню без нового чтения меню.</summary>
    [Fact]
    public async Task ReloadAccessLossClearsDossierAndSkipsMenu()
    {
        await using var ctx = RenderSections(out var page, out var connection, out _, out var unavailable, true, true,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Row(7, "закрытое содержимое")),
            Script.Rows(Script.Row(("Id", 1), ("Caption", "Старая команда"), ("RolesAccess", null))),
            Access(7, 0), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("закрытое содержимое", page.Markup));
        await Invoke(page, "ReloadAsync");
        Assert.Equal("Лицо недоступно.", Assert.Single(unavailable));
        Assert.DoesNotContain("закрытое содержимое", page.Markup);
        Assert.Empty(page.FindAll("[role=menubar] > li > [role=menuitem]"));
        Assert.Equal(5, connection.CommandLog.Count);
    }

    private static BunitContext RenderUsersSelection(string selectedId,
        out IRenderedComponent<Kesco.App.Web.Users.Components.Pages.Search> page,
        out ScriptedConnection connection, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), false);
        var scripted = connection;
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(new ClayAppSettings());
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => scripted));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        var configuration = new ConfigurationBuilder().Build();
        ctx.Services.AddSingleton<IConfiguration>(configuration);
        ctx.Services.AddClayTree(configuration);
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/Search.aspx?return=2&requestId=12345678123456781234567812345678&returnOrigin=http://localhost&selectedid=" + selectedId);
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        page = ctx.Render<Kesco.App.Web.Users.Components.Pages.Search>();
        return ctx;
    }

    private static BunitContext RenderSections(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, out IRenderedComponent<MudDialogProvider> provider,
        out List<string> unavailable, bool showMenu, bool emulateIdentity = true, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), emulateIdentity) { AllowTransactions = true };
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
        var notifications = new List<string>();
        unavailable = notifications;
        provider = ctx.Render<MudDialogProvider>();
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, 1)
            .Add(component => component.CurrentUser, new Employee { Id = 4, Language = "ru" })
            .Add(component => component.ShowMainMenu, showMenu)
            .Add(component => component.Unavailable, message => notifications.Add(message)));
        return ctx;
    }

    private static async Task<Task<ClaySelectReturnDecision>> StartResponsibleReturn(
        IRenderedComponent<PersonDossierSections> page, int[] expected, string json)
    {
        var method = page.Instance.GetType().GetMethod("ApplyResponsibleEmployeesAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Task<ClaySelectReturnDecision>? pending = null;
        await page.InvokeAsync(() =>
        {
            pending = (Task<ClaySelectReturnDecision>)method.Invoke(page.Instance,
                [12, expected, 0L, JsonDocument.Parse(json).RootElement.Clone(), CancellationToken.None])!;
        });
        return pending!;
    }

    private static async Task Invoke(IRenderedComponent<PersonDossierSections> page, string name, params object[] args)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, args)!);
    }

    private static ScriptEntry Access(int id, int level) => Script.Rows(
        Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static Dictionary<string, object?> Section(int id) => Script.Row(("Id", id), ("PersonType", 1),
        ("ViewName", "DefaultSectionView"), ("Caption", "Раздел"), ("MinLevelChecked", 0), ("MinLevelNotChecked", 0));
    private static Dictionary<string, object?> ResponsibleSection() => Script.Row(("Id", 12), ("PersonType", 1),
        ("ViewName", "ResponsibleEmpls"), ("Caption", "Ответственные"), ("MinLevelChecked", 0), ("MinLevelNotChecked", 0));
    private static Dictionary<string, object?> Row(int tab, string text) => Script.Row(("Код", 1),
        ("Надпись", "Поле"), ("Поле", text), ("КодВкладки", tab), ("Порядок", 1));
    private static Dictionary<string, object?> ResponsibleRow(int id) => Script.Row(("Код", id),
        ("Надпись", "Сотрудник"), ("Поле", $"Сотрудник {id}"), ("КодВкладки", 12), ("Порядок", 1));
    private static ScriptEntry Current(params (int Id, bool Personal)[] rows) => Script.Rows(rows.Select(row =>
        Script.Row(("EmployeeId", row.Id), ("Personal", row.Personal))).ToArray());
    private static ScriptEntry Write() => new() { AffectedRows = 1 };
    private static ScriptEntry CurrentEmployee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
}
