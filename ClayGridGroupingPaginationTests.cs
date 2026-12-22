using System.Data.Common;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.DynamicGrid;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Xunit.Abstractions;
using GridView = Clayzor.Lib.Web.Controls.Components.Grid.ClayGrid<Clayzor.Lib.Web.Controls.Components.Grid.IClayGridRow>;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет группировку от меню колонки до строк и границ запросов обеих страниц.</summary>
public sealed class ClayGridGroupingPaginationTests(ITestOutputHelper output)
{
    private const string Source = "SELECT TestTypeName, Id FROM Fixture";
    private const string Group = "TestTypeName";

    private static ClayGridOptions OptionsFor(bool dynamicMode) => new()
    {
        Dynamic = dynamicMode, Id = "group-pages", ShowPagination = true,
        ColumnMenuMode = ColumnMenuMode.Always, ShowAddButton = false,
        PageSize = 5, SelectSql = Source, DefaultOrder = "Id"
    };

    // Минимальная страница по образцу MedicalTests. Запросами и раскрытием управляет базовый класс.
    private sealed class StaticPage : ClayGridPageBase<MedicalTest>
    {
        private readonly ClayGridOptions _options = OptionsFor(false);
        internal ClayDataQuery Query => _query;

        /// <inheritdoc />
        protected override void OnInitialized() => _query.PageSize = _options.PageSize;

        /// <inheritdoc />
        protected override void BuildRenderTree(RenderTreeBuilder b)
        {
            b.OpenComponent<GridView>(0);
            b.AddAttribute(1, nameof(GridView.Options), _options);
            b.AddAttribute(2, nameof(GridView.DataLoader), this);
            b.AddAttribute(3, nameof(GridView.Items), _rows);
            b.AddAttribute(4, nameof(GridView.Loading), _loading);
            b.AddAttribute(5, nameof(GridView.TotalCount), _query.TotalCount);
            b.AddAttribute(6, nameof(GridView.PageNumber), _query.PageNumber);
            b.AddAttribute(7, nameof(GridView.OnGroupToggle), EventCallback.Factory.Create<GroupHeaderRow>(this, ToggleGroup));
            b.AddAttribute(8, nameof(GridView.ColumnDefs), (RenderFragment)(builder =>
            {
                Define(builder, 1, Group, "Тип");
                Define(builder, 2, "Id", "Код");
            }));
            b.AddAttribute(9, nameof(GridView.Columns), (RenderFragment)(builder =>
            {
                Column(builder, 1, item => item.TestTypeName);
                Column(builder, 2, item => item.Id.ToString());
            }));
            b.AddComponentReferenceCapture(10, value => Grid = (GridView)value);
            b.CloseComponent();
        }

        private static void Define(RenderTreeBuilder b, int id, string name, string title)
        {
            b.OpenComponent<ClayColumnDef>(0);
            b.AddAttribute(1, nameof(ClayColumnDef.ColumnId), id);
            b.AddAttribute(2, nameof(ClayColumnDef.SqlName), name);
            b.AddAttribute(3, nameof(ClayColumnDef.DisplayName), title);
            b.AddAttribute(4, nameof(ClayColumnDef.Groupable), true);
            b.CloseComponent();
        }

        private static void Column(RenderTreeBuilder b, int id, Func<MedicalTest, string?> text)
        {
            b.OpenComponent<ClayColumn<IClayGridRow>>(0);
            b.AddAttribute(1, nameof(ClayColumn<IClayGridRow>.ColumnId), id);
            b.AddAttribute(2, nameof(ClayColumn<IClayGridRow>.TextSelector),
                (Func<IClayGridRow,string?>)(row => row is DetailRow<MedicalTest> detail ? text(detail.Item) : ""));
            b.CloseComponent();
        }
    }

    private sealed class SourceData
    {
        private readonly ClayGridSchemaMap _schema = new();
        private readonly (string Key, int Id)[] _rows = Enumerable.Range(1, 7).Select(id => ("A", id)).ToArray();
        internal readonly List<(int Start, int End, string Key)> Details = [];
        internal readonly Dictionary<string, string> Saved = new();
        internal int Aggregates;
        internal bool ReadSettings;
        internal bool FlatPage;
        internal string? Pending;

        internal ScriptEntry Answer(DbCommand command)
        {
            // При перехваченной ошибке приложения незавершённая команда остаётся видна тесту.
            Assert.Null(Pending);
            Pending = command.CommandText;
            var result = Respond(command);
            Pending = null;
            return result;
        }

        private ScriptEntry Respond(DbCommand command)
        {
            var sql = command.CommandText;
            var args = command.Parameters.Cast<DbParameter>().ToDictionary(p => p.ParameterName, p => p.Value);
            if (sql.Contains(Source))
            {
                var rows = _rows;
                if (sql.Contains("GROUP BY"))
                {
                    Assert.Contains("TestTypeName AS K0, COUNT(*) AS Cnt", sql);
                    Assert.Contains("GROUP BY TestTypeName ORDER BY TestTypeName", sql);
                    Aggregates++;
                    return Script.Rows(Script.Row(("K0", "A"), ("Cnt", rows.Length)));
                }
                if (sql.StartsWith("SELECT COUNT(*)", StringComparison.Ordinal)) return Script.Scalar(rows.Length);
                var start = Assert.IsType<int>(args["__start"]);
                var end = Assert.IsType<int>(args["__end"]);
                if (sql.Contains("_drn BETWEEN @__start AND @__end"))
                {
                    Assert.Contains("ORDER BY Id", sql);
                    Assert.Contains("TestTypeName = @dk0", sql);
                    var key = Assert.IsType<string>(args["dk0"]);
                    Details.Add((start, end, key));
                    rows = rows.Where(row => row.Key == key).ToArray();
                }
                else
                {
                    Assert.Contains("_rn BETWEEN @__start AND @__end", sql);
                    Assert.Equal((1, 5), (start, end));
                    Assert.Equal(0, Aggregates);
                    FlatPage = true;
                }
                return Script.Rows(rows.Where(row => row.Id >= start && row.Id <= end)
                    .Select(row => Script.Row((Group, row.Key), ("Id", row.Id))).ToArray());
            }

            var s = _schema.Settings;
            var c = _schema.Columns;
            if (sql.Contains("FROM [ClayGridSettings]"))
            {
                Assert.Equal(101, args["gridId"]);
                return Script.Rows(Script.Row((s.GridId, 101), (s.Title,"Анализы"), (s.Sql, Source), (s.Id,"Id")));
            }
            if (sql.Contains("COL_LENGTH(")) return Script.Rows(Script.Row(("Column1", 0)));
            if (sql.Contains("FROM [ClayGridColumns]"))
            {
                Assert.Equal(101, args["gridId"]);
                return Script.Rows(Script.Row((c.ColumnId, 1), (c.GridId, 101), (c.Column, Group), (c.Header,"Тип"), (c.Order, 1), (c.Type, 2)),
                    Script.Row((c.ColumnId, 2), (c.GridId, 101), (c.Column,"Id"), (c.Header,"Код"), (c.Order, 2), (c.Type, 2)));
            }
            if (sql.StartsWith("SELECT TOP 1 1", StringComparison.Ordinal) && sql.Contains("[ClayGridUserParams]"))
                return Script.Rows();
            if (sql.Contains("FROM [ClayGridUserParams]"))
            {
                Assert.Equal(1, args["clid"]);
                Assert.Contains("grp101", args.Values);
                ReadSettings = true;
                return Script.Rows();
            }
            if (sql.StartsWith("INSERT INTO [ClayGridUserParams]", StringComparison.Ordinal))
            {
                Assert.Equal(1, args["clid"]);
                Assert.Equal(0, args["shid"]);
                Saved[Assert.IsType<string>(args["name"])] = Assert.IsType<string>(args["value"]);
                return Script.NonQuery();
            }
            throw new InvalidOperationException($"Неожиданная команда: {sql}");
        }
    }

    /// <summary>Оба загрузчика сохраняют диапазоны и возвращают свёрнутую группу с последней страницы.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToggleAndNavigate(bool dynamicMode)
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.Setup<double>("clayGridScroll.capture", "group-pages").SetResult(42);
        ctx.JSInterop.SetupVoid("clayGridScroll.restore", "group-pages", 42d).SetVoidResult();
        var data = new SourceData();
        var connection = new ScriptedConnection(new(), false) { Respond = data.Answer };
        var errors = new ClayErrorService();
        var nav = new FakeNavigationManager();
        nav.NavigateTo("http://localhost/?id=101&CLID=1");
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton<NavigationManager>(nav);
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton(Options.Create(new ClayGridDynamicSettings()));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => connection));
        var popup = ctx.Render<MudPopoverProvider>();
        var page = dynamicMode ? null : ctx.Render<StaticPage>();
        var cut = page == null ? ctx.Render<GridView>(p => p.Add(c => c.Options, OptionsFor(true))) : page.FindComponent<GridView>();
        var instance = cut.Instance;
        cut.WaitForAssertion(() =>
        {
            Assert.Null(data.Pending);
            Assert.True(data.FlatPage);
            Assert.Equal(5, cut.FindAll("tbody tr").Count);
        });
        cut.Find(".clay-column-menu button").Click();
        popup.WaitForAssertion(() => Assert.Contains("Группировать", popup.Markup));
        await popup.FindAll(".mud-menu-item").Single(item => item.TextContent.Trim() == "Группировать")
            .ClickAsync(new MouseEventArgs());

        int aggregates = 0, requests = 0;
        int[] Check(int number, params int[] expected)
        {
            var expanded = expected.Length > 0;
            var total = expanded ? 8 : 1;
            var pager = dynamicMode || expanded;
            int[] ids = [];
            cut.WaitForAssertion(() =>
            {
                Assert.Same(instance, page?.FindComponent<GridView>().Instance ?? cut.Instance);
                Assert.Null(data.Pending);
                Assert.False(errors.HasError);
                Assert.Empty(cut.FindAll(".clay-grid-error"));
                Assert.True(data.Aggregates > aggregates);
                Assert.Equal(dynamicMode, data.ReadSettings);
                Assert.Equal([Group], instance.GroupColumns);
                Assert.Equal(total, instance.TotalCount);
                if (page != null)
                {
                    Assert.Equal(5, page.Instance.Query.PageSize);
                    Assert.Equal(number, page.Instance.Query.PageNumber);
                    Assert.Equal([Group], page.Instance.Query.GroupColumns);
                }
                var header = Assert.Single(cut.FindComponents<ClayGroupHeader>());
                Assert.Equal("A", header.Instance.Header.FullKey);
                Assert.Equal("A (7 шт.)", header.Find(".clay-group-header-text").TextContent.Trim());
                Assert.Equal(expanded, header.Instance.Header.IsExpanded);
                Assert.Equal(expanded ? Icons.Material.Filled.ExpandMore : Icons.Material.Filled.ChevronRight,
                    header.FindComponent<MudIconButton>().Instance.Icon);
                var rows = cut.FindAll("tbody tr");
                Assert.Equal(expected.Length + 1, rows.Count);
                Assert.Single(cut.FindAll("tbody .clay-group-header-text"));
                Assert.Single(rows[0].QuerySelectorAll(".clay-group-header-text"));
                ids = rows.Skip(1).Select(row => int.Parse(row.TextContent.Trim())).ToArray();
                Assert.Equal(expected, ids);
                Assert.Equal(requests + (expanded ? 1 : 0), data.Details.Count);
                if (expanded) Assert.Equal((expected.First(), expected.Last(), "A"), data.Details.Last());
                var text = cut.Find("#group-pages").TextContent;
                Assert.Equal(pager ? 1 : 0, text.Split("Всего:").Length - 1);
                var panels = cut.FindAll(".clay-grid-paginator");
                if (!pager) Assert.Empty(panels);
                else
                {
                    var panel = Assert.Single(panels);
                    Assert.Contains($"Всего: {total} записей", panel.TextContent);
                    Assert.Contains($"Стр. {number} из {(expanded ? 2 : 1)}", panel.TextContent);
                    Assert.Equal("5", panel.QuerySelector("input")!.GetAttribute("value"));
                    Assert.Equal([number == 1, number == 1, !expanded || number == 2, !expanded || number == 2],
                        panel.QuerySelectorAll("button").TakeLast(4).Select(b => b.HasAttribute("disabled")));
                }
            });
            var state = cut.FindComponent<ClayGroupHeader>().Instance.Header;
            var detail = expanded ? data.Details.Last().ToString() : "-";
            output.WriteLine($"dynamic={dynamicMode} page={number} {state.FullKey}({state.ItemCount}) expanded={state.IsExpanded} " +
                $"IDs=[{string.Join(",", ids)}] total={instance.TotalCount} pager={cut.FindAll(".clay-grid-paginator").Count} " +
                $"aggregates={data.Aggregates - aggregates} (__start,__end,dk0)={detail}");
            aggregates = data.Aggregates;
            requests = data.Details.Count;
            return ids;
        }

        Task Toggle() => cut.FindComponent<ClayGroupHeader>().Find("button").ClickAsync(new MouseEventArgs());
        Task Navigate(Index index) => cut.FindAll(".clay-grid-paginator button")[index].ClickAsync(new MouseEventArgs());

        Check(1);
        await Toggle();
        var first = Check(1, 1, 2, 3, 4);
        await Navigate(^2);
        Assert.Equal(Enumerable.Range(1, 7), first.Concat(Check(2, 5, 6, 7)));
        await Toggle();
        Check(1);
        await Toggle();
        first = Check(1, 1, 2, 3, 4);
        await Navigate(^2);
        Assert.Equal(Enumerable.Range(1, 7), first.Concat(Check(2, 5, 6, 7)));
        await Navigate(^3);
        Check(1, 1, 2, 3, 4);
        if (dynamicMode)
        {
            Assert.Equal(Group, data.Saved["grp101"]);
            Assert.Equal("5", data.Saved["pgs101"]);
            Assert.Equal(3, ctx.JSInterop.Invocations["clayGridScroll.capture"].Count);
            Assert.Equal(2, ctx.JSInterop.Invocations["clayGridScroll.restore"].Count);
        }
    }
}
