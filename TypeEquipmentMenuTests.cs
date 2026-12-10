using System.Security.Claims;
using Bunit;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using MudBlazor.Services;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Dapper;
using Microsoft.AspNetCore.WebUtilities;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed class TypeEquipmentMenuTests
{
    private const string TypeColumn = "КодТипаОборудования";
    private static readonly ClayGridDynamicContext Context = new(87, TypeColumn, 27, "codetype");

    /// <summary>Новое окно берёт тип из ссылки только из перечня доступных типов.</summary>
    [Theory]
    [InlineData(27, true)]
    [InlineData(99, false)]
    public async Task SharedModelsLinkRestoresOnlyAvailableType(int queryType, bool available)
    {
        using var connection = MenuConnection("en", Script.Rows(Script.Row(("Id", 27), ("MenuName", "SIM"))));
        await using var context = CreateMenuContext(connection);
        context.ComponentFactories.AddStub<ClayGrid<IClayGridRow>>();
        context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .NavigateTo($"/TypeEquipment/TypeEquipmentMenu?sharedType={queryType}&sharedId=7");
        var menu = context.Render<TypeEquipmentMenu>();

        if (available)
        {
            menu.WaitForAssertion(() => Assert.Equal("SIM", menu.Find("#type-equipment-models-heading").TextContent.Trim()));
            var grid = menu.FindComponent<Bunit.TestDoubles.Stub<ClayGrid<IClayGridRow>>>();
            var options = grid.Instance.Parameters.Get(p => p.Options);
            Assert.Equal(27, options.DynamicContext!.Value);
            Assert.Equal("27", options.SharedHostContext!["sharedType"]);
        }
        else
        {
            menu.WaitForAssertion(() => Assert.Contains("Тип оборудования из общей ссылки недоступен", menu.Markup));
            Assert.Empty(menu.FindAll("#type-equipment-models-heading"));
        }
    }

    /// <summary>Ошибка фильтра сохраняет обе панели и повторяет именно неудавшийся запрос.</summary>
    [Fact]
    public async Task FilterFailureKeepsBothPanesAndRetriesSameQuery()
    {
        using var connection = MenuConnection("en", Script.Rows(Script.Row(("Id", 1), ("MenuName", "initial"))),
            Script.Error(new InvalidOperationException()), new ScriptEntry { Rows = MenuRows("recovered") });
        await using var context = CreateMenuContext(connection);
        context.ComponentFactories.AddStub<ClayGrid<IClayGridRow>>();
        var menu = context.Render<TypeEquipmentMenu>();
        menu.WaitForAssertion(() => Assert.Contains("initial", menu.Markup));
        var grid = menu.FindComponent<ClayGrid<EquipmentType>>().Instance;
        await menu.InvokeAsync(() => grid.OnRowActivate.InvokeAsync(grid.Items!.Single()));
        var query = new ClayDataQuery { SearchText = "planned", SortColumns = [new("MenuName", true)] };

        await menu.InvokeAsync(() => grid.OnQueryChanged.InvokeAsync(query));

        Assert.Contains("Не удалось применить фильтр", menu.Markup);
        Assert.Same(grid, menu.FindComponent<ClayGrid<EquipmentType>>().Instance);
        Assert.Equal("initial", menu.Find("#type-equipment-models-heading").TextContent.Trim());
        query.SearchText = "changed afterwards";
        await menu.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить запрос")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.DoesNotContain("Не удалось применить фильтр", menu.Markup);
        Assert.Equal("%planned%", connection.ParameterLog[3]["search"]);
        Assert.Contains("ORDER BY MenuName DESC", connection.CommandLog[3]);
        Assert.Equal("recovered", menu.Find("#type-equipment-models-heading").TextContent.Trim());
    }

    /// <summary>Сбой первой загрузки не выглядит как пустой каталог, повтор может показать настоящий пустой результат.</summary>
    [Fact]
    public async Task InitialLoadFailureAndEmptyRetryAreDistinct()
    {
        using var connection = MenuConnection("en", Script.Error(new InvalidOperationException()),
            Script.Rows(Script.Row(("Id", 1), ("Language", "en"))), Script.Rows());
        await using var context = CreateMenuContext(connection);
        var menu = context.Render<TypeEquipmentMenu>();
        menu.WaitForAssertion(() => Assert.Contains("Не удалось загрузить типы оборудования", menu.Markup));
        Assert.DoesNotContain("Типы оборудования не найдены", menu.Markup);
        Assert.Empty(menu.FindComponents<ClayGrid<EquipmentType>>());

        await menu.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить загрузку")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        menu.WaitForAssertion(() => Assert.Contains("Типы оборудования не найдены", menu.Markup));
        Assert.DoesNotContain("Не удалось загрузить типы оборудования", menu.Markup);
    }

    [Theory]
    [InlineData("ru", "Computer", "Компьютер")]
    [InlineData("en", "Computer", "Computer")]
    [InlineData(null, "Computer", "Компьютер")]
    [InlineData("en", "", "Компьютер")]
    public void MenuUsesTheEmployeeLanguageAndRussianFallback(string? language, string english, string expected)
    {
        var type = new EquipmentType { Name = "Компьютер", NameEn = english };
        Assert.Equal(expected, type.GetMenuName(new Employee { Language = language }));
    }

    /// <summary>Устаревшие строки и ошибка не публикуются, пока следующий SQL-запрос ожидает.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupersededResponseDoesNotChangeTheMenuWhileLatestRequestWaits(bool fail)
    {
        var a = new ScriptEntry
        {
            Rows = MenuRows("A"),
            Exception = fail ? new InvalidOperationException("A failed") : null,
            Started = Signal(),
            Release = Signal(),
        };
        var b = new ScriptEntry { Rows = MenuRows("B"), Started = Signal(), Release = Signal() };
        using var connection = MenuConnection("en", new ScriptEntry { Rows = MenuRows("initial") }, a, b);
        await using var context = CreateMenuContext(connection);
        var menu = context.Render<TypeEquipmentMenu>();
        menu.WaitForAssertion(() => Assert.Contains("initial", menu.Markup));
        var grid = menu.FindComponent<ClayGrid<EquipmentType>>().Instance;
        var older = menu.InvokeAsync(() => grid.OnQueryChanged.InvokeAsync(new ClayDataQuery()));
        await a.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var requested = Signal();
        var latest = menu.InvokeAsync(() =>
        {
            var pending = grid.OnQueryChanged.InvokeAsync(new ClayDataQuery { SearchText = "B" });
            requested.SetResult();
            return pending;
        });
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(5));
        a.Release.SetResult();
        await older.WaitAsync(TimeSpan.FromSeconds(5));
        await b.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var interim = menu.Markup;
        b.Release.SetResult();
        await latest.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Contains("initial", interim);
        Assert.DoesNotContain("Не удалось применить", interim);
        Assert.Contains(">B<", menu.Markup);
    }

    /// <summary>Название строки, фильтр, поиск, сортировка и список значений читают общую SQL-проекцию.</summary>
    [Theory]
    [InlineData("en", "Computer", "Computer", false)]
    [InlineData("ru", "Computer", "Компьютер", true)]
    [InlineData(null, "Computer", "Компьютер", true)]
    [InlineData("en", "", "Компьютер", false)]
    [InlineData("en", "\t\u00A0", "Компьютер", false)]
    [InlineData("en", "A'%<b>", "A'%<b>", false)]
    public async Task FilterSortAndDistinctUseTheNameMaterializedByTheSameProjection(
        string? language, string english, string displayedName, bool prefersRussian)
    {
        const string name = "MenuName";
        var rows = new List<Dictionary<string, object?>>
        {
            Script.Row(("Id", 8), ("Name", "Другой тип"), ("NameEn", english), ("MenuName", displayedName)),
        };
        using var connection = MenuConnection(language,
            new ScriptEntry { Rows = rows }, new ScriptEntry { Rows = rows },
            Script.Rows(Script.Row(("MenuValue", null)), Script.Row(("MenuValue", displayedName))));
        await using var context = CreateMenuContext(connection);
        var menu = context.Render<TypeEquipmentMenu>();
        menu.WaitForAssertion(() => Assert.Equal(displayedName, menu.Find("tbody tr td:last-child").TextContent.Trim()));
        Assert.Empty(menu.FindAll("tbody button"));
        var grid = menu.FindComponent<ClayGrid<EquipmentType>>().Instance;
        var query = new ClayDataQuery
        {
            CompositeFilter = new ClayFilterGroupNode
            {
                Nodes =
                [
                    new ColumnFilter { Column = name, Operator = ColumnFilterOperator.Contains, Value = displayedName },
                    new ColumnFilter { Column = TypeColumn, Operator = ColumnFilterOperator.Equals, Value = 8 },
                ],
            },
            SortColumns = [new(name, true)],
            SearchText = displayedName,
        };

        await menu.InvokeAsync(() => grid.OnQueryChanged.InvokeAsync(query));
        var distinct = await menu.InvokeAsync(() => grid.DistinctValuesLoader!(name, query, 100));

        Assert.Equal(displayedName, menu.Find("tbody tr td:last-child").TextContent.Trim());
        Assert.Equal(displayedName, Assert.Single(distinct.Values));
        Assert.True(distinct.HasBlanks);
        Assert.False(distinct.Capped);
        Assert.Equal(1, distinct.TotalDistinct);
        Assert.All(connection.ParameterLog.Skip(1), parameters => Assert.Equal(prefersRussian, parameters["MenuPrefersRussian"]));
        var filteredSql = connection.CommandLog[2];
        var distinctSql = connection.CommandLog[3];
        Assert.False(grid.Options.ShowPagination);
        Assert.Contains("MenuName LIKE @p0", filteredSql);
        Assert.Contains("MenuName LIKE @search", filteredSql);
        Assert.Equal("%" + displayedName + "%", connection.ParameterLog[2]["search"]);
        Assert.Contains("ORDER BY MenuName DESC", filteredSql);
        Assert.Contains("CASE WHEN @MenuPrefersRussian = 0", filteredSql);
        Assert.Contains("ELSE ТипОборудования", filteredSql);
        var nonBlankPattern = Assert.IsType<string>(connection.ParameterLog[2]["MenuNonBlankPattern"]);
        Assert.Contains('\u00A0', nonBlankPattern);
        Assert.Contains('\t', nonBlankPattern);
        Assert.Equal("%" + displayedName.Replace("%", "\\%") + "%", connection.ParameterLog[2]["p0"]);
        Assert.DoesNotContain(displayedName, filteredSql);
        Assert.Contains("SELECT DISTINCT TOP (@MenuLimit) NULLIF(MenuName", distinctSql);
        Assert.DoesNotContain("MenuName LIKE @p0", distinctSql);
        Assert.Contains("MenuName LIKE @search", distinctSql);
        Assert.Equal(8, connection.ParameterLog[3]["p0"]);
        Assert.Equal(102, connection.ParameterLog[3]["MenuLimit"]);
        var source = filteredSql[filteredSql.IndexOf("FROM (", StringComparison.Ordinal)..filteredSql.IndexOf(") AS MenuTypes", StringComparison.Ordinal)];
        Assert.Contains(source, distinctSql);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static List<Dictionary<string, object?>> MenuRows(string name) =>
        [Script.Row(("Id", 1), ("Name", name), ("NameEn", name), ("MenuName", name))];

    private static ScriptedConnection MenuConnection(string? language, params ScriptEntry[] reads) =>
        new(new Queue<ScriptEntry>([Script.Rows(Script.Row(("Id", 1), ("Language", language))), .. reads]),
            emulateEquipmentIdentity: false);

    private static BunitContext CreateMenuContext(ScriptedConnection connection)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.ComponentFactories.AddStub<ClayInventoryMainMenu>();
        context.Services.AddMudServices();
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton<Clayzor.Lib.Web.Controls.ClayErrorService>();
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton<Clayzor.Lib.Web.Controls.Services.ClayFormWindowService>();
        context.Services.AddSingleton(new DbManager("Server=test", null, () => connection));
        context.Services.AddSingleton<AuthenticationStateProvider, MenuAuthentication>();
        return context;
    }

    private sealed class MenuAuthentication : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, @"TEST\menu")], "Negotiate"))));
    }

    [Fact]
    public async Task ReadReturnsTheCompleteCatalogAndPropagatesSqlFailure()
    {
        var rows = Enumerable.Range(1, 1001).Select(id => new Dictionary<string, object?> { ["Id"] = id }).ToArray();
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(rows), Script.Error(new InvalidOperationException("failed"))]));
        using var db = new DbManager("Server=test", null, () => connection);

        Assert.Equal(1001, (await EquipmentType.ReadMenuAsync(db)).Count());
        Assert.Contains("ORDER BY КодТипаОборудования", connection.CommandLog[0]);
        Assert.DoesNotContain("TOP", connection.CommandLog[0]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => EquipmentType.ReadMenuAsync(db));
    }

    /// <summary>Меню передаёт в SQL доверенные фильтр, параметры и порядок.</summary>
    [Fact]
    public async Task ReadMenuAppliesTrustedFilterAndOrder()
    {
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows([])]));
        using var db = new DbManager("Server=test", null, () => connection);
        var parameters = new DynamicParameters();
        parameters.Add("name", "%Компьютер%");

        await EquipmentType.ReadMenuAsync(db, default, "ТипОборудования LIKE @name", parameters, "ТипОборудования DESC");

        Assert.Contains("WHERE ТипОборудования LIKE @name", connection.CommandLog[0]);
        Assert.Contains("ORDER BY ТипОборудования DESC", connection.CommandLog[0]);
        Assert.Equal("%Компьютер%", connection.ParameterLog[0]["name"]);
    }

    [Fact]
    public void MandatoryTypeStaysAfterClearAndOverridesAStaleTypeInTheUserFilter()
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { TypeColumn, "PN", "CPU" };
        var userFilter = new ClayFilterGroupNode
        {
            Logic = LogicalOperator.Or,
            Nodes =
            [
                new ColumnFilter { Column = TypeColumn, Operator = ColumnFilterOperator.Equals, Value = 123 },
                new ColumnFilter { Column = "PN", Operator = ColumnFilterOperator.Equals, Value = "a" },
                new ColumnFilter { Column = "CPU", Operator = ColumnFilterOperator.Equals, Value = "b" },
            ],
        };
        var parameters = new DynamicParameters();
        var where = ClayGrid<object>.BuildDynamicFilter(userFilter, Context, parameters, known);

        Assert.NotNull(where);
        Assert.Contains("AND", where);
        Assert.Contains("OR", where);
        Assert.Single(where.Split(TypeColumn, StringSplitOptions.None).Skip(1));
        Assert.Contains(parameters.ParameterNames, key => Equals(parameters.Get<object?>(key), 27));
        Assert.DoesNotContain(parameters.ParameterNames, key => Equals(parameters.Get<object?>(key), 123));
        Assert.Equal(3, userFilter.Nodes.Count);

        var reset = new DynamicParameters();
        Assert.Contains(TypeColumn, ClayGrid<object>.BuildDynamicFilter(null, Context, reset, known));
        Assert.Equal(27, reset.Get<int>(Assert.Single(reset.ParameterNames)));
        Assert.Throws<InvalidOperationException>(() => ClayGrid<object>.BuildDynamicFilter(null, Context, new(), new HashSet<string>()));
    }

    [Fact]
    public void CreateUrlUsesSelectedTypeInsteadOfEitherConfiguredDefault()
    {
        var url = new Uri(ClayGrid<object>.BuildContextCreateUrl(
            new Uri("http://localhost/Equipment/ModelEquipmentForm?codetype=1&_codetype=2&keep=1#form"), Context));
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("27", query["codetype"].ToString());
        Assert.False(query.ContainsKey("_codetype"));
        Assert.Equal("1", query["keep"].ToString());
        Assert.Equal("#form", url.Fragment);
    }

    [Fact]
    public void UrlFilterResolvesTheMetadataAliasAndKeepsSavedDefaults()
    {
        var root = new ClayFilterGroupNode();
        var columns = new Dictionary<string, string> { ["model"] = "МодельОборудования", ["PN"] = "PN" };
        var saved = new Dictionary<string, string> { ["PN"] = "existing" };
        ClayGridUrlFilterParser.Apply(root,
            [new("model", ColumnFilterOperator.Contains, "test", false, true),
             new("PN", ColumnFilterOperator.Equals, "other", true, false)], saved, columns);

        var filter = Assert.IsType<ColumnFilter>(Assert.Single(root.Nodes));
        Assert.Equal("МодельОборудования", filter.Column);
        Assert.Equal("test", filter.Value);
    }

    [Fact]
    public async Task QuickSearchFiltersTheTypeCatalogAndColumnDragIsEnabled()
    {
        using var connection = MenuConnection("ru", Script.Rows(Script.Row(("Id", 1), ("MenuName", "Компьютер"))), Script.Rows());
        await using var context = CreateMenuContext(connection);
        var page = context.Render<TypeEquipmentMenu>();
        var grid = page.WaitForComponent<ClayGrid<EquipmentType>>().Instance;
        var options = grid.Options;

        Assert.True(options.AllowColumnReorder);
        Assert.Equal([EquipmentType.MenuNameColumnName], options.SearchColumns);
        var query = new ClayDataQuery { SearchText = "Компьютер" };
        await page.InvokeAsync(() => grid.OnQueryChanged.InvokeAsync(query));

        Assert.Contains("MenuName LIKE @search", connection.CommandLog[2]);
        Assert.Equal("%Компьютер%", connection.ParameterLog[2]["search"]);
    }
}
