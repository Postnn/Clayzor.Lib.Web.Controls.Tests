using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>
/// Проверяет передачу начального поискового текста из URL в форму сотрудников.
/// </summary>
public sealed class UsersSearchTests
{
    /// <summary>Штатное дерево читает обе ветви, восстанавливает отдел и записывает совместимое состояние.</summary>
    [Fact]
    public async Task OrganisationsRestoreBothBranchesAndSaveSelectedDepartment()
    {
        DapperColumnMapper.Initialize();
        static Dictionary<string, object?> Node(int id, int? parent) =>
            Script.Row(("_id", id), ("_parent", (object?)parent ?? DBNull.Value), ("_text", $"Узел {id}"),
                ("_haschildren", parent == null ? 1 : 0));
        static ScriptEntry State(string json) =>
            Script.Rows(Script.Row(("Параметр", "UsersTreeState"), ("Значение", json)));
        var commands = new Queue<ScriptEntry>([
            Script.Rows(), Script.Rows(Node(1, null), Node(2, null)),
            State("""{"core":{"open":[1,"2"],"selected":["11"]}}"""),
            Script.Rows(Script.Row(("КодСотрудника", 7), ("Сотрудник", "Примеров Иван"))),
            Script.Rows(Node(11, 1)), Script.Rows(Node(22, 2)),
            Script.NonQuery(), State("""{"core":{"open":["1","2"],"selected":["22"]}}"""),
            Script.Rows(), Script.NonQuery(), State("""{"core":{"open":["2"],"selected":["22"]}}""")
        ]);
        var connection = new ScriptedConnection(commands);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        var errorService = new ClayErrorService();
        ctx.Services.AddSingleton<ClayErrorService>(errorService);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errorService);
        ctx.Services.AddSingleton(new ClayAppSettings());
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["URI_styles"] = "https://example.org/Styles/" }).Build();
        ctx.Services.AddSingleton<IConfiguration>(configuration);
        ctx.Services.AddClayTree(configuration);
        ctx.Services.AddSingleton(new DbManager("Server=test", errorService, () => connection));
        ctx.Services.AddSingleton(new Clayzor.Lib.Web.Controls.Services.ClayFormWindowService(ctx.JSInterop.JSRuntime));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/search?clid=42");
        ctx.Services.AddSingleton<NavigationManager>(navigation);

        var page = ctx.Render<Search>();
        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll(".users-tree-icon").Count));
        Assert.Equal(2, page.FindAll("img[src='https://example.org/Styles/House.gif']").Count);
        Assert.Equal(2, page.FindAll("img[src='https://example.org/Styles/Users.gif']").Count);
        Assert.NotNull(page.Find("[data-clay-tree-node='11'][aria-selected='true']"));
        Assert.Contains("Примеров Иван", page.Markup);
        Assert.Equal(11, connection.ParameterLog[3]["КодПодразделения"]);
        await page.InvokeAsync(() => page.Find("[data-clay-tree-node='22'] [data-clay-tree-caption]")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        page.WaitForAssertion(() => Assert.Equal(9, connection.CommandLog.Count));
        var tree = page.FindComponent<ClayTreeView>();
        await page.InvokeAsync(() => tree.Instance.CollapseNodeAsync("1"));
        Assert.Empty(commands);
        foreach (var index in new[] { 6, 9 })
        {
            Assert.Contains("[vwНастройки]", connection.CommandLog[index]);
            Assert.Equal(42, connection.ParameterLog[index]["clid"]);
            Assert.Equal("UsersTreeState", connection.ParameterLog[index]["name"]);
        }
        Assert.Equal("""{"core":{"open":["2"],"selected":["22"]}}""", connection.ParameterLog[9]["value"]);
    }

    /// <summary>
    /// Параметр search отображается в поле и применяется уже к первой серверной загрузке.
    /// </summary>
    [Theory]
    [InlineData("/search", true)]
    [InlineData("/search", false)]
    [InlineData("/Search.aspx", true)]
    [InlineData("/Search.aspx", false)]
    [InlineData("/search", false, true)]
    public async Task InitialSearch_AppliesToFieldAndFirstSqlLoad(string path, bool sharedEmployee, bool items = false)
    {
        DapperColumnMapper.Initialize();
        var commands = new Queue<ScriptEntry>();
        commands.Enqueue(Script.Rows(Script.Row(("КодСотрудника", 3), ("Сотрудник", "Примеров Наблюдатель"),
            ("КодОбщегоСотрудника", sharedEmployee ? 8 : DBNull.Value),
            ("ОбщийСотрудник", sharedEmployee ? "Тестов Общий" : ""))));
        commands.Enqueue(Script.Rows());
        commands.Enqueue(Script.Rows());
        commands.Enqueue(Script.Rows()); // UsersTreeState
        var connection = new ScriptedConnection(commands);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        var errorService = new ClayErrorService();
        ctx.Services.AddSingleton<ClayErrorService>(errorService);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errorService);
        ctx.Services.AddSingleton(new ClayAppSettings());
        var configuration = new ConfigurationBuilder().Build();
        ctx.Services.AddSingleton<IConfiguration>(configuration);
        ctx.Services.AddClayTree(configuration);
        ctx.Services.AddSingleton(new DbManager("Server=test", errorService, () => connection));
        ctx.Services.AddSingleton(new Clayzor.Lib.Web.Controls.Services.ClayFormWindowService(ctx.JSInterop.JSRuntime));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost" + path + "?return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost&search=Примеров&userstate=3" + (items ? "&returnFormat=items" : ""));
        ctx.Services.AddSingleton<NavigationManager>(navigation);

        var page = ctx.Render<Search>();

        page.WaitForAssertion(() => Assert.Contains("Примеров Наблюдатель", page.Markup));
        Assert.Empty(page.FindAll(".clay-page-bar .users-search-input"));
        var resultsPanel = page.Find(".clay-tree-panel-details .clay-search-panel.mud-paper");
        Assert.NotNull(resultsPanel.QuerySelector(".clay-search-controls .clay-checkbox"));
        Assert.NotNull(resultsPanel.QuerySelector(".users-search-input input"));
        Assert.NotNull(resultsPanel.QuerySelector(".clay-search-matches #users-search-grid.clay-search-embedded"));
        var searchField = page.Find(".clay-tree-panel-details .clay-search-results .users-search-input .clay-text input");
        Assert.Equal("Примеров", searchField.GetAttribute("value"));
        Assert.Equal("Поиск по ФИО и номеру телефона", searchField.GetAttribute("placeholder"));
        Assert.Equal("dbo.sp_Сотрудники_Поиск", connection.CommandLog[0]);
        var parameters = connection.ParameterLog[0];
        Assert.Equal("Примеров", parameters["Search"]);
        Assert.Equal("012", parameters["Состояние"]);
        Assert.Equal(DBNull.Value, parameters["КодПодразделения"]);
        Assert.DoesNotContain("ВключаяПодчиненныеПодразделения", parameters.Keys);
        Assert.Equal(sharedEmployee, page.Markup.Contains("Тестов Общий"));
        Assert.Equal(sharedEmployee, page.Markup.Contains("http://localhost/user?id=8"));
        Assert.Equal(Icons.Material.Filled.ArrowBack,
            page.FindComponents<ClayButton>().Single(button => button.Instance.Text == "Выбрать").Instance.Icon);
        var headers = page.FindAll("#users-search-grid thead th").Select(cell => cell.TextContent.Trim())
            .Where(text => text.Length > 0);
        Assert.Equal(sharedEmployee ? new[] { "Сотрудник", "Группа посменной работы" } : ["Сотрудник"], headers);
        var originalRoute = navigation.Uri;
        var links = page.FindAll("#users-search-grid tbody a");
        Assert.Equal(sharedEmployee ? 2 : 1, links.Count);
        Assert.All(links, link => Assert.Equal("_blank", link.GetAttribute("target")));
        var ids = sharedEmployee ? new[] { 3, 8 } : [3];
        foreach (var id in ids)
            await page.InvokeAsync(() => page.Find($"#users-search-grid tbody a[href='http://localhost/user?id={id}']")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        var windows = ctx.JSInterop.Invocations["clayFormWindow.open"];
        Assert.Equal(ids.Select(id => $"http://localhost/user?id={id}"), windows.Select(call => call.Arguments[0]));
        Assert.Equal(ids.Select(id => $"users-employee-{id}"), windows.Select(call => call.Arguments[1]));
        Assert.Equal(originalRoute, navigation.Uri);
        page.WaitForAssertion(() =>
        {
            Assert.NotNull(page.Find(".inventory-list-page.users-search-layout"));
            var panel = page.FindComponent<ClayTreePanel>();
            Assert.NotNull(panel.Find("[role='separator'][aria-orientation='vertical']"));
            var tree = page.FindComponent<ClayTreeView>();
            Assert.True(tree.Instance.Options.ShowLines);
            Assert.Equal("Организации", tree.Instance.Options.PanelTitle);
            Assert.Equal("Организации", tree.Find("[role='tree']").GetAttribute("aria-label"));
            Assert.Equal("Организации", tree.Find(".clay-tree-panel-title").TextContent);
            Assert.Same(tree.Instance, tree.FindComponent<ClayTreeQuickSearch>().Instance.Tree);
            Assert.NotNull(tree.Find("button[aria-label='Обновить дерево']"));
        });
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        await page.Find("button[aria-label='Выбрать']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        var result = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]).Arguments[1];
        if (!items) Assert.Equal(3, result);
        else
        {
            var json = System.Text.Json.JsonSerializer.SerializeToElement(result);
            Assert.Equal(1, json.GetArrayLength());
            Assert.Equal(3, json[0].GetProperty("value").GetInt32());
            Assert.Equal("Примеров Наблюдатель", json[0].GetProperty("label").GetString());
        }
    }

    /// <summary>Пустая команда и узел ноль обходятся без SQL, параметры подразделения типизированы.</summary>
    [Fact]
    public async Task EmployeeSearchDepartment_UsesFlagOnlyForValidDepartment()
    {
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()]));
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        Assert.Empty(await EmployeeSearchData.SearchAsync(db, "", null, "invalid", true));
        Assert.Empty(await EmployeeSearchData.SearchAsync(db, "", 0, "0", true));
        Assert.Empty(connection.CommandLog);
        Assert.Empty(await EmployeeSearchData.SearchAsync(db, "", 19, "invalid", false));
        var parameters = Assert.Single(connection.ParameterLog);
        Assert.Equal(19, parameters["КодПодразделения"]);
        Assert.Equal((byte)0, parameters["ВключаяПодчиненныеПодразделения"]);
        Assert.Equal(DBNull.Value, parameters["Состояние"]);
    }

    /// <summary>Искажённые подписи процедуры восстанавливаются по ключам без изменения порядка и корректных имён.</summary>
    [Fact]
    public async Task EmployeeSearchRepairsDamagedEmployeeAndSharedNames()
    {
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(
                Script.Row(("КодСотрудника", 3), ("Сотрудник", "?????"), ("КодОбщегоСотрудника", 8), ("ОбщийСотрудник", "??????")),
                Script.Row(("КодСотрудника", 2), ("Сотрудник", "Подпись процедуры"), ("КодОбщегоСотрудника", DBNull.Value), ("ОбщийСотрудник", DBNull.Value))),
            Script.Rows(
                Script.Row(("Id", 8), ("Name", "Общий сотрудник"), ("NameEn", DBNull.Value)),
                Script.Row(("Id", 3), ("Name", "Примеров Иван"), ("NameEn", DBNull.Value))),
        ]));
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);

        var result = await EmployeeSearchData.SearchAsync(db, "Иван", null, null, true);

        Assert.Equal(new[] { 3, 2 }, result.Select(row => row.Id));
        Assert.Equal("Примеров Иван", result[0].Name);
        Assert.Equal("Общий сотрудник", result[0].SharedName);
        Assert.Equal("Подпись процедуры", result[1].Name);
        Assert.Equal(2, connection.CommandLog.Count);
    }

    /// <summary>Начальный выбор без дублей сохраняет порядок после исключения и добавления.</summary>
    [Fact]
    public async Task MultiSelectReturnsRemainingEmployeesInOrderOnlyOnce()
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 3), ("Сотрудник", "Третий"))),
            Script.Rows(),
            Script.Rows(Script.Row(("Id", 1), ("Name", "Первый")), Script.Row(("Id", 2), ("Name", "Второй"))),
            Script.Rows(),
            Script.Rows(), // UsersTreeState
        ]));
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(new ClayAppSettings());
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => connection));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        var configuration = new ConfigurationBuilder().Build();
        ctx.Services.AddSingleton<IConfiguration>(configuration);
        ctx.Services.AddClayTree(configuration);
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/Search.aspx?return=2&requestId=12345678123456781234567812345678&returnOrigin=http://localhost&selectedid=1,2,1&search=Третий");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);

        var page = ctx.Render<Search>();

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("#users-selected-grid button[aria-label='Исключить']").Count));
        Assert.Equal(Icons.Material.Filled.ArrowBack,
            page.FindComponents<ClayButton>().Single(button => button.Instance.Text == "Выбрать").Instance.Icon);
        Assert.NotNull(page.Find(".users-selected-employees #users-selected-grid"));
        Assert.Equal(2, page.FindAll(".users-selected-employees .users-selection-actions button").Count);
        await page.Find("#users-selected-grid button[aria-label='Исключить']").ClickAsync();
        await page.Find("#users-search-grid button[aria-label='Выбрать']").ClickAsync();
        await page.Find("#users-search-grid button[aria-label='Выбрать']").ClickAsync();
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Сохранить").ClickAsync();

        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal("12345678123456781234567812345678", call.Arguments[0]);
        var actual = System.Text.Json.JsonSerializer.Serialize(call.Arguments[1]);
        var expected = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            new { value = 2, label = "Второй" }, new { value = 3, label = "Третий" },
        });
        Assert.Equal(expected, actual);
        Assert.True(page.FindAll("button").Single(button => button.TextContent.Trim() == "Сохранить").HasAttribute("disabled"));
    }

    /// <summary>
    /// Страница сотрудника читает id из query string и загружает запись по параметризованному SQL.
    /// </summary>
    [Fact]
    public async Task EmployeeDetails_LoadsEmployeeByQueryId()
    {
        DapperColumnMapper.Initialize();
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Тестов Оператор"), ("Employee", "Test Operator"))),
            Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Тестов Оператор"), ("Employee", "Test Operator"))),
            Script.Rows(Script.Row(("Value", 0))),
            Script.Rows(Script.Row(("Value", 0))),
        ]));
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var errorService = new ClayErrorService();
        ctx.Services.AddSingleton<ClayErrorService>(errorService);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errorService);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new DbManager("Server=test", errorService, () => connection));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/user?id=4");
        ctx.Services.AddSingleton<NavigationManager>(navigation);

        var page = ctx.Render<EmployeeDetails>();

        page.WaitForAssertion(() => Assert.Contains("Тестов Оператор", page.Markup));
        Assert.Equal(4, page.Instance.Id);
        Assert.Contains("КодСотрудника = @Id", Assert.Single(connection.CommandLog,
            sql => sql == SQLQueries.SELECT_СотрудникПоИдентификатору));
        var values = page.FindComponents<MudTextField<string>>()
            .Select(field => field.Find("input").GetAttribute("value")).ToList();
        Assert.Equal(["4", "Тестов Оператор", "Test Operator"], values);
    }

    /// <summary>
    /// Новый сотрудник применяется до завершения старого запроса, а поздний ответ его не перезаписывает.
    /// </summary>
    [Fact]
    public async Task EmployeeDetails_LatePreviousResultDoesNotOverwriteNewEmployee()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                                                   System.Reflection.BindingFlags.NonPublic;
        var loadMethod = typeof(EmployeeDetails).GetMethod("LoadEmployeeAsync", flags)!;
        var loadVersionField = typeof(EmployeeDetails).GetField("_loadVersion", flags)!;
        var employeeField = typeof(EmployeeDetails).GetField("_employee", flags)!;
        var deferred = new DeferredEmployeeDetails();
        loadVersionField.SetValue(deferred, 1);

        var firstLoad = (Task)loadMethod.Invoke(deferred, [4, 1])!;
        await deferred.FirstStarted.Task;
        loadVersionField.SetValue(deferred, 2);
        var secondLoad = (Task)loadMethod.Invoke(deferred, [5, 2])!;
        await deferred.SecondStarted.Task;
        deferred.Second.SetResult(new Clayzor.Lib.Entities.Inventory.Employee
        {
            Id = 5,
            Name = "Проверочкин Рецензент",
            NameEn = "Review User",
        });
        await secondLoad;
        Assert.Equal(5, ((Clayzor.Lib.Entities.Inventory.Employee)employeeField.GetValue(deferred)!).Id);

        deferred.First.SetResult(new Clayzor.Lib.Entities.Inventory.Employee
        {
            Id = 4,
            Name = "Тестов Оператор",
            NameEn = "Test Operator",
        });
        await firstLoad;

        var current = (Clayzor.Lib.Entities.Inventory.Employee)employeeField.GetValue(deferred)!;
        Assert.Equal(5, current.Id);
        Assert.Equal("Проверочкин Рецензент", current.Name);
    }

    /// <summary>
    /// Поздний ответ прежнего запроса не скрывает индикатор загрузки нового сотрудника.
    /// </summary>
    [Fact]
    public async Task EmployeeDetails_LatePreviousResultKeepsNewLoadingIndicator()
    {
        var (ctx, navigation) = CreateDeferredEmployeeContext();
        await using var _ = ctx;
        var page = ctx.Render<DeferredEmployeeDetails>();
        var deferred = page.Instance;
        await deferred.FirstStarted.Task;

        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/user?id=5"));
        await deferred.SecondStarted.Task;
        deferred.First.SetResult(new Clayzor.Lib.Entities.Inventory.Employee
        {
            Id = 4,
            Name = "Тестов Оператор",
            NameEn = "Test Operator",
        });
        await page.InvokeAsync(() => Task.CompletedTask);
        await page.InvokeAsync(() => Task.CompletedTask);

        Assert.True(page.FindComponent<MudOverlay>().Instance.GetState(x => x.Visible));
        Assert.DoesNotContain("Тестов Оператор", page.Markup);
        deferred.Second.SetResult(new Clayzor.Lib.Entities.Inventory.Employee
        {
            Id = 5,
            Name = "Проверочкин Рецензент",
            NameEn = "Review User",
        });
        page.WaitForAssertion(() => Assert.Contains("Проверочкин Рецензент", page.Markup));
        Assert.False(page.FindComponent<MudOverlay>().Instance.GetState(x => x.Visible));
    }

    private static (BunitContext Context, FakeNavigationManager Navigation) CreateDeferredEmployeeContext()
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var errorService = new ClayErrorService();
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Тестов Оператор"), ("Employee", "Test Operator"))),
            Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Тестов Оператор"), ("Employee", "Test Operator"))),
            Script.Rows(Script.Row(("Value", 0))), Script.Rows(Script.Row(("Value", 0))),
            Script.Rows(Script.Row(("Value", 0))), Script.Rows(Script.Row(("Value", 0)))
        ]));
        ctx.Services.AddSingleton<ClayErrorService>(errorService);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errorService);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new DbManager("Server=test", errorService, () => connection));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/user?id=4");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        return (ctx, navigation);
    }

    private sealed class DeferredEmployeeDetails : EmployeeDetails
    {
        public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Clayzor.Lib.Entities.Inventory.Employee?> First { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Clayzor.Lib.Entities.Inventory.Employee?> Second { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task<Clayzor.Lib.Entities.Inventory.Employee?> GetEmployeeAsync(int id)
        {
            if (id == 4)
            {
                FirstStarted.TrySetResult();
                return First.Task;
            }
            SecondStarted.TrySetResult();
            return Second.Task;
        }
    }
}
