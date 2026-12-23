using System.Data.Common;
using System.Text.RegularExpressions;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Controls.Themes;
using Clayzor.Lib.Web.DBSelect.Locations;
using Clayzor.Lib.Web.Settings;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Xunit.Abstractions;
using Search = Kesco.App.Web.Locations.Components.Pages.Locations.Search;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки реальной правой панели Locations и запросов её пяти секций.</summary>
public sealed partial class LocationSearchPaginationTests(ITestOutputHelper output)
{
    private static readonly string[] Names = ["sockets", "network", "employees", "equipment", "persons"];
    private static readonly int[] Sizes = [100, 60, 100, 50, 100];
    private static readonly string[] Sources = [SQLQueries.SELECT_LocationSockets, SQLQueries.SELECT_LocationNetwork,
        SQLQueries.SELECT_LocationEmployees, SQLQueries.SELECT_LocationEquipment, SQLQueries.SELECT_LocationPersons];
    private static readonly string[] Columns = ["SocketName", "Stack", "Employee", "Equipment", "Company"];
    private static string Key(int node, int row) => $"N{node}-{row:D4}!";
    private sealed record Read(int Section, int Node, long Start, long End, string Order, string Filter, int Total, bool Ordered = false);

    private sealed partial class Screen : BunitContext
    {
        internal readonly List<Read> Reads = [];
        internal readonly List<string> Unknown = [];
        internal readonly List<(int Node, string Name)> Inserts = [];
        internal readonly List<int> Deletes = [];
        internal readonly List<int> Links = [];
        internal readonly List<int> Locations = [];
        internal readonly ClayErrorService Errors = new();
        internal readonly IRenderedComponent<Search> Page;
        internal readonly IRenderedComponent<MudDialogProvider> Dialog;
        internal readonly int[] Counts;
        internal readonly bool Write;
        internal bool Fail;
        internal int? FailSection;
        internal bool DuplicatedSocket;
        internal bool LateLinkIds;
        internal bool NoPersonAccess;
        internal Func<int, ScriptEntry, ScriptEntry>? DelayPrinter;
        internal Func<int, ScriptEntry, ScriptEntry>? DelayLinks;
        internal readonly List<Read> CountsRead = [];
        internal readonly List<string> Distinct = [];
        internal Func<Read, ScriptEntry, ScriptEntry>? Intercept;


        internal Screen(bool write, params int[] counts) : this(write, counts, false) { }

        internal Screen(bool write, int[] counts, bool picker, bool locationPicker = false)
        {
            Write = write;
            Counts = counts;
            DapperColumnMapper.Initialize();
            JSInterop.Mode = JSRuntimeMode.Loose;
            Services.AddMudServices();
            Services.AddMudExtensions();
            Services.AddHttpContextAccessor();
            Services.AddSingleton(new ClayAppSettings());
            Services.AddScoped<ClayThemeState>();
            Services.AddScoped<ClayDensityState>();
            Services.AddSingleton(Errors);
            Services.AddSingleton<ISqlErrorHandler>(Errors);
            Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
            Services.AddSingleton(new DbManager("Server=fixture", Errors, () =>
                new ScriptedConnection(new(), false) { Respond = Respond, AllowTransactions = true }));
            Services.AddSingleton(new ClayFormWindowService(JSInterop.JSRuntime));
            Services.AddScoped<ClaySelectAdvancedSearchService>();
            Services.AddScoped<LocationTerritorySelectDataSource>();
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["URI_equipment_form"] = "http://localhost/Equipment/EquipmentForm",
                ["URI_user_form"] = "http://localhost/Employee",
                ["URI_area_search_tree"] = "http://localhost/Territories/Search",
                ["URI_person_form"] = "http://localhost/Person"
            }).Build();
            Services.AddSingleton<IConfiguration>(config);
            Services.AddClayTree(config);
            var nav = new FakeNavigationManager();
            nav.NavigateTo(locationPicker
                ? "http://localhost/Search?id=1&return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost"
                : picker
                ? "http://localhost/Search?idloc=1&socket=1&return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost"
                : "http://localhost/Search?id=1");
            Services.AddSingleton<NavigationManager>(nav);
            Renderer.SetRendererInfo(new RendererInfo("Server", true));
            Popovers = Render<MudPopoverProvider>();
            Dialog = Render<MudDialogProvider>();
            Page = Render<Search>();
            Page.WaitForAssertion(() =>
            {
                Assert.Empty(Unknown);
                Assert.NotEmpty(Page.FindAll("#location-sockets"));
                Assert.NotEmpty(Page.FindAll("[data-clay-tree-node='2']"));
            }, TimeSpan.FromSeconds(5));
        }

        private ScriptEntry Respond(DbCommand command)
        {
            var sql = command.CommandText;
            var args = command.Parameters.Cast<DbParameter>().ToDictionary(p => p.ParameterName, p => p.Value);
            int Arg(string key) => Convert.ToInt32(args[key]);
            if (LocationCommand(sql, args) is { } response) return response;
            if (sql == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
                return Script.Rows(Script.Row(("КодСотрудника", 7), ("Сотрудник", "Тест")));
            if (sql == SQLQueries.SELECT_ТекущиеРолиДляСотрудника || sql == SQLQueries.SELECT_LocationViewState ||
                sql == SQLQueries.SELECT_ЗапросыДляМенюИнвентаризации || sql == SQLQueries.SELECT_ЗапросДляМенюИнвентаризации) return Script.Rows();
            if (sql == SQLQueries.SELECT_LocationNearestPrinter)
                return DelayPrinter?.Invoke(Arg("L") / 2, Script.Rows(Script.Row(("NetworkName", "Printer" + Arg("L"))))) ?? Script.Rows();
            if (sql == SQLQueries.SELECT_LocationWriteAccess) return Script.Rows(Script.Row(("CanUpdate", Write)));
            if (sql == SQLQueries.INSERT_LocationViewState) return Script.NonQuery();
            if (sql == SQLQueries.SELECT_LocationsTreeLevel)
                return Script.Rows(Enumerable.Range(1, 3).Select(i => Script.Row(("Id", i), ("Text", $"Узел {i}"),
                    ("Left", i * 2), ("Right", i * 2 + 1), ("Office", i == 2 ? 0 : 1))).ToArray());
            if (sql == SQLQueries.SELECT_LocationsTreePath) return Script.Rows(Script.Row(("Id", Arg("Id"))));
            if (sql == SQLQueries.SELECT_LocationDetails)
            {
                int id = Arg("Id");
                Locations.Add(id);
                var answer = Script.Rows(Script.Row(("Id", id), ("LocationPath", $"Узел {id}"), ("Name", $"Узел {id}"),
                    ("Left", id * 2), ("Right", id * 2 + 1), ("Office", id == 2 ? 0 : 1)));
                return Card?.Invoke(id, answer) ?? answer;
            }
            if (sql == SQLQueries.SELECT_LocationConnectedEquipment)
            {
                var node = Arg("LocationId");
                Links.Add(node);
                var links = Script.Rows(Enumerable.Range(1, Math.Max(1, Counts[1]))
                    .Select(i => Script.Row(("NetworkId", i), ("EquipmentId", LateLinkIds ? 999 : 700 + node), ("NetworkName", "host"))).ToArray());
                return DelayLinks?.Invoke(node, links) ?? links;
            }
            if (sql == SQLQueries.SELECT_LocationSocketCanChoose)
            {
                Choices.Add(Arg("Id"));
                var answer = Script.Rows(Script.Row(("Allowed", Choose ? 1 : 0)));
                return ChoiceGate?.Hold(answer) ?? answer;
            }
            if (sql == SQLQueries.SELECT_LocationParentExists) return WriteStep("parent", 1);
            if (sql == SQLQueries.INSERT_LocationSocket)
            {
                Inserts.Add((Arg("LocationId"), (string)args["Name"]!));
                SocketWrites.Add((Arg("LocationId"), (string)args["Name"]!, (string)args["Notes"]!, (bool)args["IsActive"]!));
                return WriteStep("insert", 500);
            }
            if (sql == SQLQueries.DELETE_LocationSocket)
            {
                Deletes.Add(Arg("Id"));
                Counts[0]--;
                return Script.NonQuery();
            }
            int section = Array.FindIndex(Sources, source => sql.Contains(source.Trim().TrimEnd(';')));
            if (section < 0)
            {
                Unknown.Add(sql[..Math.Min(sql.Length, 100)]);
                throw new InvalidOperationException(Unknown.Last());
            }
            var location = Arg("LocationId");
            var count = location == 3 ? 8 : location == 2 && section == 1 ? 0 : Counts[section];
            if (section == 4 && NoPersonAccess) count = 0;
            var filter = sql.Split(") _src").Last().Split(") _p")[0].Trim().TrimEnd(';');
            if (sql.Contains("SELECT DISTINCT TOP"))
            {
                Distinct.Add(sql);
                if (DistinctGate != null) return DistinctGate.Hold(Script.Rows(Script.Row(("Value", "OnlyA"))));
                return sql.Contains("_src.[IsIt]")
                    ? Script.Rows(Script.Row(("Value", true)), Script.Row(("Value", false)))
                    : Script.Rows(Script.Row(("Value", "нет")), Script.Row(("Value", "X")));
            }
            if (filter.Contains("нет") || args.Values.Contains("нет")) count = 0;
            if (section == 3 && count > 0)
            {
                if (!filter.Contains("IsIt")) count++;
                else if (!args.Values.Contains(true)) count = 1;
            }
            var isCount = sql.StartsWith("SELECT COUNT(*)");
            var signature = string.Join(";", args.Where(x => !x.Key.StartsWith("__")).OrderBy(x => x.Key)
                .Select(x => $"{x.Key}={x.Value}"));
            if (isCount)
            {
                CountSignatures[section] = signature;
                if (section == Changing && Changes.Count > 0) count = Changes.Peek().Count;
                CountsRead.Add(new Read(section, location, 0, 0, "", filter, count));
                var total = Script.Rows(Script.Row(("Total", count)));
                return OnCount?.Invoke(section, total) ?? total;
            }
            var tally = CountsRead.Last(c => c.Section == section);
            if (section == Changing && Changes.Count > 0) count = Changes.Dequeue().Rows;
            if (tally.Filter != filter || (section != Changing && tally.Total != count) || tally.Node != location ||
                CountSignatures[section] != signature)
                Unknown.Add("Условия количества и страницы различаются");
            var order = Regex.Match(sql, @"ROW_NUMBER\(\) OVER \(ORDER BY ([^)]+)\)").Groups[1].Value;
            var read = new Read(section, location, Convert.ToInt64(args["__start"]), Convert.ToInt64(args["__end"]), order, filter, count, Regex.IsMatch(sql, @"ORDER BY _rn;?\s*$"));
            Reads.Add(read);
            if (Fail || FailSection == section)
            {
                Fail = false;
                FailSection = null;
                return Script.Error(SqlExceptionFactory.Create(547, "test read"));
            }
            var ids = Enumerable.Range(1 + (SeparateKeys && section == 3 && !filter.Contains("IsIt") ? 1000 : 0), count);
            if (order.StartsWith(Columns[section] + " DESC")) ids = ids.Reverse();
            var data = ids.Skip((int)read.Start - 1).Take((int)(read.End - read.Start + 1)).Select(i =>
                Script.Row(("Id", i), (Columns[section], Key(location, i)), ("IsIt", true), ("Port", "X"), ("State", "X"),
                    ("Notes", "X"), ("Connected", "host"), ("EquipmentId", i), ("NetworkName", "X"))).ToArray();
            if (DuplicatedSocket && section == 0)
                data = ids.Skip((int)read.Start - 1).Take((int)(read.End - read.Start + 1)).Select(i =>
                    Script.Row(("Id", 1), ("SocketName", "Общая"), ("PhoneId", (i - 1) / 2 + 1), ("PhoneNumber", $"P{(i - 1) / 2 + 1}"),
                        ("NetworkId", (i - 1) % 2 + 1), ("NetworkNamePort", $"L{(i - 1) % 2 + 1}"))).ToArray();
            if (SourceRows != null && section == CustomSection)
                data = OrderedRows(read);
            if (Related && section == 1)
                foreach (var row in data) row["EquipmentId"] = 9000 + (int)row["Id"]!;
            var rows = Script.Rows(data);
            return Intercept?.Invoke(read, rows) ?? rows;
        }

        internal string Selector(int section) => "#location-" + Names[section];
        internal Read Last(int section) => Reads.Last(r => r.Section == section);
        internal Task Size(int section, int value)
        {
            return Page.Find(Selector(section) + " .clay-grid-paginator input")
                .ChangeAsync(new ChangeEventArgs { Value = value.ToString() });
        }
        internal Task Select(int node) => Page.InvokeAsync(() => Page.Find($"[data-clay-tree-node='{node}'] [data-clay-tree-caption]").ParentElement!.ClickAsync(new MouseEventArgs()));
        internal async Task Filter(int section, string column, string value)
        {
            var head = Page.Find(Selector(section) + $" [data-col-sql='{column}']");
            var open = head.ParentElement!.QuerySelector(".clay-vf-icon")!.ClickAsync(new MouseEventArgs());
            Dialog.WaitForElement(".value-filter-values-scroll .clay-checkbox");
            var toggle = Dialog.FindAll(".value-filter-values-scroll .clay-checkbox")
                .Single(c => c.TextContent.Trim() == value);
            await toggle.ClickAsync(new MouseEventArgs());
            await Dialog.FindAll("button").Single(b => b.TextContent.Trim() == "Применить").ClickAsync(new MouseEventArgs());
            await open.WaitAsync(TimeSpan.FromSeconds(5));
        }
        internal Task Go(int section, Index index)
        {
            var buttons = Page.FindAll(Selector(section) + " .clay-grid-paginator button");
            Assert.True(buttons.Count >= 4, "Панель не даёт перейти на доступную страницу");
            return buttons[index].ClickAsync(new MouseEventArgs());
        }
    }

    private void Check(Screen screen, int section, int node, int number, int size, int total, bool descending = false, int offset = 0)
    {
        var grid = screen.Page.Find(screen.Selector(section));
        var read = screen.Last(section);
        var first = (number - 1) * size + 1;
        Assert.Equal(node, read.Node);
        Assert.Equal((long)first, read.Start);
        Assert.Equal((long)number * size, read.End);
        Assert.Equal(total, read.Total);
        Assert.Equal(read.Filter, screen.CountsRead.Last(r => r.Section == section).Filter);
        var keys = grid.QuerySelectorAll("tbody tr").Select(r => Regex.Match(r.TextContent, @"N\d+-\d+!").Value)
            .Where(s => s != "").ToArray();
        var expected = Enumerable.Range(first, Math.Clamp(total - first + 1, 0, size))
            .Select(i => Key(node, offset + (descending ? total + 1 - i : i)));
        Assert.Equal(expected, keys);
        var actual = section switch
        {
            0 => screen.Page.FindComponent<ClayGrid<LocationSocketRow>>().Instance.TotalCount,
            1 => screen.Page.FindComponent<ClayGrid<LocationNetworkRow>>().Instance.TotalCount,
            2 => screen.Page.FindComponent<ClayGrid<LocationEmployeeRow>>().Instance.TotalCount,
            3 => screen.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.TotalCount,
            _ => screen.Page.FindComponent<ClayGrid<LocationPersonRow>>().Instance.TotalCount
        };
        Assert.Equal(total, actual);
        var pages = Math.Max(1, (total + size - 1) / size);
        var panels = grid.QuerySelectorAll(".clay-grid-paginator");
        output.WriteLine($"{Names[section]} node={node} page={number}/{pages} size={size} total={total} SQL={read.Start}..{read.End} order={read.Order} filter={read.Filter} DOM={keys.Length} {keys.FirstOrDefault()}..{keys.LastOrDefault()} panels={panels.Length}");
        Assert.Equal(panels.Length, grid.TextContent.Split("Всего:").Length - 1);
        if (pages > 1 || panels.Length > 0)
        {
            var panel = Assert.Single(panels);
            Assert.Contains($"Стр. {number} из {pages}", panel.TextContent);
            Assert.Contains($"Всего: {total} записей", panel.TextContent);
            Assert.Equal(size.ToString(), panel.QuerySelector("input")!.GetAttribute("value"));
            Assert.Equal([number == 1, number == 1, number == pages, number == pages],
                panel.QuerySelectorAll("button").TakeLast(4).Select(b => b.HasAttribute("disabled")));
        }
        Assert.Empty(screen.Unknown);
    }

    /// <summary>Все строки доступны в обоих направлениях и через крайние кнопки.</summary>
    [Theory]
    [InlineData(0, 205)]
    [InlineData(1, 121)]
    [InlineData(2, 101)]
    [InlineData(3, 101)]
    [InlineData(4, 201)]
    public async Task ReachAll(int section, int total)
    {
        int[] counts = [0, 0, 0, 0, 0];
        counts[section] = total;
        await using var view = new Screen(false, counts);
        int size = Sizes[section], last = (total + size - 1) / size;
        Check(view, section, 1, 1, size, total);
        for (int i = 2; i <= last; i++)
        {
            await view.Go(section, ^2);
            Check(view, section, 1, i, size, total);
        }
        for (int i = last - 1; i >= 1; i--)
        {
            await view.Go(section, ^3);
            Check(view, section, 1, i, size, total);
        }
        await view.Go(section, ^1);
        Check(view, section, 1, last, size, total);
        await view.Go(section, ^4);
        Check(view, section, 1, 1, size, total);
    }

    /// <summary>Переход за старый предел в каждой секции, независимость остальных таблиц.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task LargeSize(int section)
    {
        int[] counts = [11, 11, 11, 11, 11];
        counts[section] = 250;
        await using var view = new Screen(false, counts);
        var before = view.Reads.Count;
        await view.Size(section, 150);
        Check(view, section, 1, 1, 150, 250);
        await view.Go(section, ^2);
        Check(view, section, 1, 2, 150, 250);
        Assert.All(view.Reads.Skip(before), r => Assert.Equal(section, r.Section));
        for (int i = 0; i < 5; i++) if (i != section) Check(view, i, 1, 1, Sizes[i], 11);
        view.Counts[section] = 101;
        await view.Size(section, 999);
        Check(view, section, 1, 1, 999, 101);
    }

    /// <summary>Проверяет восстановление размера при исчезновении условной таблицы.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Recreated(int section)
    {
        await using var view = new Screen(false, 0, 20, 0, 0, 110);
        await view.Size(section, 5);
        await view.Go(section, ^2);
        await view.Select(2);
        Assert.Empty(view.Page.FindAll(view.Selector(section)));
        await view.Select(3);
        Check(view, section, 3, 1, 5, 8);
        await view.Go(section, ^2);
        Check(view, section, 3, 2, 5, 8);
        await view.Go(section, ^3);
        Check(view, section, 3, 1, 5, 8);
    }

    /// <summary>Первое чтение учитывает ИТ, снятие и восстановление проходят через диалог.</summary>
    [Fact]
    public async Task EquipmentFilter()
    {
        await using var view = new Screen(false, 0, 0, 0, 12, 0);
        Assert.Contains("IsIt", view.Reads.First(r => r.Section == 3).Filter);
        await view.Filter(3, "IsIt", "не ИТ");
        Check(view, 3, 1, 1, 50, 13);
        await view.Select(2);
        Check(view, 3, 2, 1, 50, 13);
        await view.Filter(3, "IsIt", "не ИТ");
        Check(view, 3, 2, 1, 50, 12);
        Assert.Equal(2, view.Distinct.Count);
        Assert.All(view.Distinct, sql => Assert.Contains("TOP (103)", sql));
    }

    /// <summary>При пустой выдаче остаётся доступен сброс фильтра по значениям.</summary>
    [Theory]
    [InlineData(1, "Port")]
    [InlineData(2, "State")]
    [InlineData(3, "NetworkName")]
    public async Task EmptyFilter(int section, string column)
    {
        await using var view = new Screen(false, 0, 11, 11, 11, 0);
        await view.Filter(section, column, "X");
        Check(view, section, 1, 1, Sizes[section], 0);
        await view.Filter(section, column, "X");
        Check(view, section, 1, 1, Sizes[section], 11);
        Assert.Equal(2, view.Distinct.Count);
    }

    /// <summary>Уменьшение выдачи при переходе на последнюю страницу.</summary>
    [Theory]
    [InlineData(11, 5, 10, 2)]
    [InlineData(101, 100, 100, 1)]
    [InlineData(11, 5, 0, 1)]
    public async Task Shrink(int initial, int size, int remaining, int page)
    {
        await using var view = new Screen(false, 0, 0, 0, initial, 0);
        await view.Size(3, size);
        var before = view.Reads.Count;
        view.Counts[3] = remaining;
        await view.Go(3, ^1);
        Assert.InRange(view.Reads.Count - before, 1, 2);
        Assert.All(view.Reads.Skip(before), read =>
        {
            Assert.Equal(1, read.Node);
            Assert.Contains("IsIt", read.Filter);
        });
        Assert.Equal(page, view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.PageNumber);
        if (remaining > 0) Check(view, 3, 1, page, size, remaining);
        else Assert.Contains("нет оборудования", view.Page.Find("#location-equipment").TextContent);
    }

    /// <summary>Сортировка сохраняется при переходах и смене узла.</summary>
    [Fact]
    public async Task SortAndNode()
    {
        await using var view = new Screen(false, 0, 12, 0, 0, 0);
        await view.Size(1, 5);
        async Task Sort(string name)
        {
            var before = view.Reads.Count;
            await view.Page.Find($"#location-network [data-col-sql='{name}']").ClickAsync(new MouseEventArgs());
            view.Page.WaitForAssertion(() => Assert.True(view.Reads.Count > before));
        }
        await Sort("Port");
        await Sort("Stack");
        await Sort("Stack");
        Assert.StartsWith("Stack DESC, Port ASC", view.Last(1).Order);
        await view.Go(1, ^2);
        Check(view, 1, 1, 2, 5, 12, true);
        await view.Select(3);
        Check(view, 1, 3, 1, 5, 8, true);
        Assert.StartsWith("Stack DESC, Port ASC", view.Last(1).Order);
        await Sort("Stack");
        await Sort("Port");
        Assert.StartsWith("Port DESC", view.Last(1).Order);
        await Sort("Port");
        Assert.StartsWith("Stack, Port, Id", view.Last(1).Order);
    }

    /// <summary>Строка добавления не отнимает место у сохранённых записей и не меняет счётчик.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(101)]
    public async Task SocketDraft(int count)
    {
        await using var view = new Screen(true, count, 0, 0, 0, 0);
        const string input = "#inline-socket-name input";
        await view.Page.Find("#location-sockets .clay-grid-service-add").ClickAsync(new MouseEventArgs());
        view.Page.WaitForElement("#inline-socket-name input");
        view.Page.Find(input).Input("DRAFT");
        Check(view, 0, 1, 1, 100, count);
        if (count > 100)
        {
            await view.Go(0, ^2);
            Check(view, 0, 1, 2, 100, count);
            Assert.Equal("DRAFT", view.Page.Find(input).GetAttribute("value"));
            await view.Size(0, 5);
            Check(view, 0, 1, 1, 5, count);
            Assert.Single(view.Page.FindAll(input));
            Assert.Equal("DRAFT", view.Page.Find(input).GetAttribute("value"));
            Assert.Empty(view.Page.FindAll("#location-sockets .clay-grid-service-add"));
        }
        view.Page.Find(".locations-search-sockets").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.NotEmpty(view.JSInterop.Invocations["clayGridInline.focusNext"]);
        view.Page.Find(".locations-search-sockets").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(view.Page.FindAll(input));
        Assert.Empty(view.Inserts);
    }

    /// <summary>Решение о несохранённой розетке относится к прежнему узлу.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DraftDecision(int button)
    {
        await using var view = new Screen(true, 1, 0, 0, 0, 0);
        await view.Page.Find("#location-sockets .clay-grid-service-add").ClickAsync(new MouseEventArgs());
        view.Page.WaitForElement("#inline-socket-name input");
        view.Page.Find("#inline-socket-name input").Input("DRAFT");
        var change = view.Select(2);
        view.Dialog.WaitForElement(".clay-editor-cancel-dialog");
        var choices = view.Dialog.FindAll(".clay-editor-cancel-dialog button");
        Assert.Equal(3, choices.Count);
        await choices[button].ClickAsync(new MouseEventArgs());
        await change.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(button == 1 ? "#2 " : "#1 ", view.Page.Find(".locations-search-heading").TextContent);
        if (button == 1) Assert.Empty(view.Page.FindAll("#inline-socket-name"));
        else Assert.Equal(button == 0 ? "DRAFT" : "", view.Page.Find("#inline-socket-name input").GetAttribute("value") ?? "");
        if (button == 2) Assert.Equal((1, "DRAFT"), Assert.Single(view.Inserts));
        else Assert.Empty(view.Inserts);
        Assert.Empty(view.Unknown);
    }

    /// <summary>Любой допустимый размер даёт точные границы SQL, включая значения больше 100.</summary>
    [Theory]
    [InlineData(1, 99)]
    [InlineData(100, 999)]
    public async Task EntireRange(int from, int through)
    {
        var conn = new ScriptedConnection(new(), false)
        {
            Respond = command =>
            command.CommandText.StartsWith("SELECT COUNT(*)") ? Script.Rows(Script.Row(("Total", 3000))) :
                Script.Rows(Enumerable.Range(Convert.ToInt32(command.Parameters["__start"].Value),
                    Convert.ToInt32(command.Parameters["__end"].Value) - Convert.ToInt32(command.Parameters["__start"].Value) + 1)
                    .Select(id => Script.Row(("Id", id))).ToArray())
        };
        using var source = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => conn);
        for (int size = from; size <= through; size++)
        {
            var result = await LocationSearchData.ReadSocketsAsync(source, 1, "Id", 2, size, default);
            Assert.Equal(size, result.Rows.Count);
            Assert.Equal(size + 1, Convert.ToInt64(conn.ParameterLog.Last()["__start"]));
            Assert.Equal(2L * size, Convert.ToInt64(conn.ParameterLog.Last()["__end"]));
        }
    }

    /// <summary>Защита границ при ошибочном вводе и больших номерах.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, -5)]
    [InlineData(1, 1000)]
    [InlineData(int.MaxValue, 999)]
    public async Task InvalidBounds(int number, int size)
    {
        var conn = new ScriptedConnection(new(), false)
        {
            Respond = command =>
            command.CommandText.StartsWith("SELECT COUNT(*)") ? Script.Rows(Script.Row(("Total", 1))) :
                Convert.ToInt64(command.Parameters["__start"].Value) == 1 ? Script.Rows(Script.Row(("Id", 1))) : Script.Rows()
        };
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => conn);
        await LocationSearchData.ReadSocketsAsync(db, 1, "Id", number, size, default);
        var width = Math.Clamp(size, 1, 999);
        // Первая выборка должна сохранить запрошенные границы даже при последующей коррекции страницы.
        Assert.Equal((long)(Math.Max(1, number) - 1) * width + 1, Convert.ToInt64(conn.ParameterLog[1]["__start"]));
        Assert.Equal((long)Math.Max(1, number) * width, Convert.ToInt64(conn.ParameterLog[1]["__end"]));
    }

    /// <summary>Границы выдачи относительно размера N проверяются через поле пагинатора сети.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(50)]
    [InlineData(60)]
    [InlineData(99)]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(150)]
    [InlineData(999)]
    public async Task Boundaries(int size)
    {
        await using var view = new Screen(false, 0, 61, 0, 0, 0);
        foreach (var total in new[] { size + 1, size, size - 1, 0 })
        {
            view.Counts[1] = total;
            if (total == size + 1) await view.Size(1, size);
            else await view.Page.Find(".clay-search-toolbar button[aria-label='Обновить дерево']").ClickAsync(new MouseEventArgs());
            if (total == 0)
            {
                Assert.Equal(0, view.Last(1).Total);
                Assert.Empty(view.Page.FindAll("#location-network"));
                break;
            }
            Check(view, 1, 1, 1, size, total);
            if (total > size)
            {
                await view.Go(1, ^2);
                Check(view, 1, 1, 2, size, total);
                await view.Go(1, ^3);
            }
        }
    }

    /// <summary>Равные значения и повторные связи розеток не теряются при переходе.</summary>
    [Fact]
    public async Task SocketJoins()
    {
        await using var view = new Screen(false, 102, 0, 0, 0, 0);
        view.DuplicatedSocket = true;
        await view.Size(0, 5);
        var ids = new List<string>();
        for (int page = 1; page <= 2; page++)
        {
            var read = view.Last(0);
            Assert.Contains("Id, PhoneId, NetworkId", read.Order);
            Assert.True(read.Ordered);
            ids.AddRange(view.Page.FindAll("#location-sockets tbody tr").Select(r =>
                string.Join("/", r.QuerySelectorAll(".locations-search-connections a").Select(a => a.TextContent.Trim()))));
            if (page == 1) await view.Go(0, ^2);
        }
        Assert.Equal(new[] { "P1/L1", "P1/L2", "P2/L1", "P2/L2", "P3/L1", "P3/L2", "P4/L1", "P4/L2", "P5/L1", "P5/L2" }, ids);
    }

    /// <summary>Для одинаковых значений пользовательского ключа порядок определяется идентификатором.</summary>
    [Theory]
    [InlineData(0, "Notes")]
    [InlineData(1, "Port")]
    [InlineData(2, "State")]
    [InlineData(3, "NetworkName")]
    [InlineData(4, "Company")]
    public async Task Ordered(int section, string column)
    {
        await using var view = new Screen(false, 11, 11, 11, 11, 11);
        foreach (var direction in new[] { "ASC", "DESC" })
        {
            var before = view.Reads.Count;
            await view.Page.Find(view.Selector(section) + $" [data-col-sql='{column}']").ClickAsync(new MouseEventArgs());
            view.Page.WaitForAssertion(() => Assert.True(view.Reads.Count > before));
            var read = view.Last(section);
            Assert.StartsWith($"{column} {direction}, Id", read.Order);
            Assert.True(read.Ordered);
            if (section == 1)
            {
                await view.Size(1, 5);
                Check(view, 1, 1, 1, 5, 11);
                await view.Go(1, ^2);
                Check(view, 1, 1, 2, 5, 11);
                Assert.StartsWith($"Port {direction}, Id", view.Last(1).Order);
            }
        }
    }

    /// <summary>Ошибка не разрывает форму, доступно повторное чтение с теми же условиями.</summary>
    [Fact]
    public async Task Retry()
    {
        await using var view = new Screen(false, 0, 0, 0, 12, 0);
        await view.Size(3, 5);
        view.Fail = true;
        await view.Go(3, ^2);
        Assert.True(view.Errors.HasError);
        await view.Page.Find("#location-equipment button[title='Обновить']").ClickAsync(new MouseEventArgs());
        Check(view, 3, 1, 1, 5, 12);
        Assert.Contains("IsIt", view.Last(3).Filter);
    }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private sealed class Gate(bool ignore, bool error = false)
    {
        private readonly bool Ignore = ignore, Error = error;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Delivered;

        internal ScriptEntry Hold(ScriptEntry entry) => new() { ReaderFactory = () => new Reader(this, entry) };

        private sealed class Reader(Gate gate, ScriptEntry entry) : ScriptedDataReader(entry.Rows!)
        {
            /// <inheritdoc />
            public override async Task<bool> ReadAsync(CancellationToken token)
            {
                using var reg = token.Register(() => gate.Cancelled.TrySetResult());
                gate.Started.TrySetResult();
                try { await gate.Released.Task.WaitAsync(Timeout, gate.Ignore ? CancellationToken.None : token); }
                finally { if (token.IsCancellationRequested) gate.Cancelled.TrySetResult(); }
                if (gate.Error) throw SqlExceptionFactory.Create(547, "late test");
                if (!Read()) return false;
                gate.Delivered++;
                return true;
            }

            /// <inheritdoc />
            public override Task<bool> NextResultAsync(CancellationToken token) => Task.FromResult(false);
        }
    }

    /// <summary>Размер 50 → 20 → 10. Пока второе чтение не завершилось, первая операция не публикует свои данные.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task LatestSize(bool ignore, bool error)
    {
        await using var view = new Screen(false, 0, 0, 0, 51, 0);
        var old = new Gate(ignore, error);
        var current = new Gate(true);
        view.Intercept = (r, entry) => r.End == 20 ? old.Hold(entry) : current.Hold(entry);
        var first = view.Size(3, 20);
        Task second = Task.CompletedTask;
        try
        {
            await old.Started.Task.WaitAsync(Timeout);
            second = view.Size(3, 10);
            view.Page.WaitForAssertion(() => Assert.Equal("10", view.Page.Find("#location-equipment .clay-grid-paginator input").GetAttribute("value")));
            // При принятой отмене семафор может освободиться до ручного сигнала.
            if (current.Started.Task.IsCompleted)
                Assert.True(!ignore && old.Cancelled.Task.IsCompleted);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
            old.Released.TrySetResult();
            await first.WaitAsync(Timeout);
            await current.Started.Task.WaitAsync(Timeout);
            var grid = view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance;
            Assert.Equal(50, grid.Items.Count());
            Assert.True(grid.Loading);
            Assert.Equal(51, grid.TotalCount);
            Assert.True(old.Cancelled.Task.IsCompleted);
            Assert.Equal(ignore && !error ? 20 : 0, old.Delivered);
            Assert.Equal(error, view.Errors.HasError);
        }
        finally
        {
            old.Released.TrySetResult();
            current.Released.TrySetResult();
            await Task.WhenAll(first, second).WaitAsync(Timeout);
        }
        view.Intercept = null;
        Check(view, 3, 1, 1, 10, 51);
        Assert.False(view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.Loading);
        await view.Go(3, ^2);
        Check(view, 3, 1, 2, 10, 51);
    }

    /// <summary>Запоздалый принтер узла B не запускает секции, принадлежащие другому поколению.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task LatestNode(int target, bool fail)
    {
        await using var view = new Screen(false, 1, 10, 1, 1, 1);
        var gate = new Gate(true, fail);
        view.DelayPrinter = (node, result) => node == 2 ? gate.Hold(result) : result;
        var before = view.Reads.Count;
        var first = view.Select(2);
        Task second = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            second = view.Select(target);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            gate.Released.TrySetResult();
            await Task.WhenAll(first, second).WaitAsync(Timeout);
        }
        Assert.Equal(new[] { 1, 2, target }, view.Locations);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, view.Reads.Skip(before).Select(r => r.Section));
        Assert.All(view.Reads.Skip(before), r => Assert.Equal(target, r.Node));
        Assert.Contains($"#{target} ", view.Page.Find(".locations-search-heading").TextContent);
        Assert.Contains((700 + target).ToString(), view.Page.Find("#location-network a[title='Перейти к оборудованию']").GetAttribute("href"));
    }

    /// <summary>При смене страницы во время запроса ссылок ожидается только результат последней команды.</summary>
    [Fact]
    public async Task LateLinks()
    {
        await using var view = new Screen(false, 0, 20, 0, 0, 0);
        await view.Size(1, 5);
        var gate = new Gate(true);
        view.LateLinkIds = true;
        view.DelayLinks = (_, entry) => gate.Hold(entry);
        var next = view.Go(1, ^2);
        Task last = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            view.DelayLinks = null;
            view.LateLinkIds = false;
            last = view.Go(1, ^1);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            gate.Released.TrySetResult();
            await Task.WhenAll(next, last).WaitAsync(Timeout);
        }
        Check(view, 1, 1, 4, 5, 20);
        Assert.Contains("701", view.Page.Find("#location-network a[title='Перейти к оборудованию']").GetAttribute("href"));
        Assert.True(gate.Cancelled.Task.IsCompleted);
        Assert.Equal(20, gate.Delivered);
    }

    /// <summary>Доступ на чтение не разрешает добавление и изменение розеток на второй странице.</summary>
    [Fact]
    public async Task ReadOnlyActions()
    {
        await using var view = new Screen(false, 101, 0, 0, 0, 0);
        await view.Go(0, ^2);
        Check(view, 0, 1, 2, 100, 101);
        Assert.Empty(view.Page.FindAll("#location-sockets button[aria-label='Изменить'], #location-sockets button[aria-label='Удалить'], #location-sockets .clay-grid-service-add"));
        Assert.Empty(view.Inserts);
        Assert.Empty(view.Deletes);
    }

    /// <summary>Удаление последней строки и отмена пустого черновика не создают новую запись.</summary>
    [Fact]
    public async Task DeleteLast()
    {
        await using var view = new Screen(true, 101, 0, 0, 0, 0);
        await view.Go(0, ^2);
        Assert.NotNull(view.Page.Find("#location-sockets [data-socket-edit='101']"));
        var deletion = view.Page.Find("#location-sockets button[aria-label='Удалить']").ClickAsync(new MouseEventArgs());
        view.Dialog.WaitForElement(".clay-confirm-message");
        await view.Dialog.FindAll("button").Single(b => b.TextContent.Trim() == "Удалить").ClickAsync(new MouseEventArgs());
        await deletion.WaitAsync(Timeout);
        Assert.Equal(101, Assert.Single(view.Deletes));
        Check(view, 0, 1, 1, 100, 100);
        await view.Page.Find("#location-sockets .clay-grid-service-add").ClickAsync(new MouseEventArgs());
        view.Page.WaitForElement("#inline-socket-name input");
        await view.Select(2);
        Assert.Empty(view.Page.FindAll("#inline-socket-name"));
        Assert.Empty(view.Inserts);
    }

    /// <summary>Малые страницы G1 остаются достижимыми даже при числе записей меньше десяти.</summary>
    [Theory]
    [InlineData(8, 5)]
    [InlineData(9, 1)]
    public async Task Small(int total, int size)
    {
        await using var view = new Screen(false, 0, 61, 0, 0, 0);
        view.Counts[1] = total;
        await view.Size(1, size);
        Check(view, 1, 1, 1, size, total);
        await view.Go(1, ^1);
        Check(view, 1, 1, (total + size - 1) / size, size, total);
        await view.Go(1, ^4);
        Check(view, 1, 1, 1, size, total);
    }

    /// <summary>Компактные одностраничные таблицы и возврат к исходному размеру.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Compact(int section)
    {
        int[] counts = [0, 0, 0, 0, 0];
        counts[section] = 100;
        await using var view = new Screen(false, counts);
        Check(view, section, 1, 1, 100, 100);
        Assert.Empty(view.Page.FindAll(view.Selector(section) + " .clay-grid-paginator"));
        view.Counts[section] = 101;
        await view.Page.Find(".clay-search-toolbar button[aria-label='Обновить дерево']").ClickAsync(new MouseEventArgs());
        await view.Size(section, 150);
        Check(view, section, 1, 1, 150, 101);
        await view.Size(section, 100);
        Check(view, section, 1, 1, 100, 101);
    }

    /// <summary>Смена узла сохраняет действующий фильтр и размер, номер страницы сбрасывается.</summary>
    [Fact]
    public async Task FilteredNode()
    {
        await using var view = new Screen(false, 0, 20, 0, 0, 0);
        await view.Size(1, 5);
        await view.Filter(1, "Port", "нет");
        await view.Go(1, ^2);
        Assert.Contains("Port", view.Last(1).Filter);
        await view.Select(3);
        Check(view, 1, 3, 1, 5, 8);
        Assert.Contains("Port", view.Last(1).Filter);
        Assert.NotEmpty(view.Page.FindAll("#location-network .clay-vf-icon--active"));
        await view.Go(1, ^2);
        Check(view, 1, 3, 2, 5, 8);
        Assert.Contains("Port", view.Last(1).Filter);
    }

    /// <summary>Скрытая и заново созданная сеть не должна показывать данные без соответствующей метки сортировки.</summary>
    [Fact]
    public async Task RecreatedOrder()
    {
        await using var view = new Screen(false, 0, 20, 0, 0, 0);
        const string sort = "#location-network [data-col-sql='Stack']";
        await view.Page.Find(sort).ClickAsync(new MouseEventArgs());
        await view.Page.Find(sort).ClickAsync(new MouseEventArgs());
        view.Page.WaitForAssertion(() => Assert.Contains("1↓", view.Page.Find(sort).TextContent));
        await view.Select(2);
        Assert.Empty(view.Page.FindAll("#location-network"));
        await view.Select(3);
        Assert.DoesNotContain("1↓", view.Page.Find(sort).TextContent);
        Assert.Equal("Stack, Port, Id", view.Last(1).Order);
        Check(view, 1, 3, 1, 60, 8);
    }

    /// <summary>Ошибка новой секции не оставляет ссылок и строк предыдущего расположения.</summary>
    [Fact]
    public async Task NodeFailure()
    {
        await using var view = new Screen(false, 2, 11, 2, 2, 2);
        view.FailSection = 1;
        await view.Select(3);
        Assert.True(view.Errors.HasError);
        Assert.DoesNotContain("N1-", view.Page.Find(".locations-search-details-content").TextContent);
        Assert.Empty(view.Page.FindAll("#location-network a[title='Перейти к оборудованию']"));
        await view.Page.Find(".clay-search-toolbar button[aria-label='Обновить дерево']").ClickAsync(new MouseEventArgs());
        Check(view, 1, 3, 1, 60, 8);
    }

    /// <summary>Ссылки из второй страницы открывают карточки соответствующих записей.</summary>
    [Fact]
    public async Task SecondPageLinks()
    {
        await using var view = new Screen(false, 0, 61, 101, 51, 101);
        foreach (var section in new[] { 1, 2, 3, 4 })
        {
            await view.Go(section, ^2);
            var row = view.Page.Find(view.Selector(section) + " tbody tr");
            var first = Sizes[section] + 1;
            var link = row.QuerySelectorAll("a").Single(a => a.TextContent.Trim() == Key(1, first));
            Assert.Contains(first.ToString(), link.GetAttribute("href"));
        }
        view.NoPersonAccess = true;
        await view.Select(3);
        Assert.Empty(view.Page.FindAll("#location-persons"));
        Assert.Equal(0, view.Last(4).Total);
    }

    /// <summary>Устаревший ответ таблицы не запускает дальнейшие чтения при смене узла.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateTable(bool fail)
    {
        await using var view = new Screen(false, 1, 11, 2, 5, 0);
        var gate = new Gate(true, fail);
        view.Intercept = (r, entry) => r.Section == 0 && r.Node == 2 ? gate.Hold(entry) : entry;
        var first = view.Select(2);
        Task second = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            second = view.Select(3);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            gate.Released.TrySetResult();
            await Task.WhenAll(first, second).WaitAsync(Timeout);
        }
        Assert.Equal(new[] { 0 }, view.Reads.Where(r => r.Node == 2).Select(r => r.Section));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, view.Reads.Where(r => r.Node == 3).Select(r => r.Section));
        for (int i = 0; i < 5; i++) Check(view, i, 3, 1, Sizes[i], 8);
        Assert.Equal(fail, view.Errors.HasError);
    }

    /// <summary>Поле размера ограничивает введённое значение диапазоном самого ClayGrid.</summary>
    [Theory]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(1000, 999)]
    public async Task InputLimits(int input, int actual)
    {
        await using var view = new Screen(false, 0, 61, 0, 0, 0);
        await view.Size(1, input);
        Check(view, 1, 1, 1, actual, 61);
    }

    /// <summary>После успешной записи на текущем узле остаётся ровно одна пустая строка.</summary>
    [Fact]
    public async Task SaveAndContinue()
    {
        await using var view = new Screen(true, 0, 0, 0, 0, 0);
        await view.Page.Find("#location-sockets .clay-grid-service-add").ClickAsync(new MouseEventArgs());
        view.Page.WaitForElement("#inline-socket-name input");
        view.Page.Find("#inline-socket-name input").Input("NEW-1");
        await view.Page.Find("#location-sockets button[aria-label='Сохранить']").ClickAsync(new MouseEventArgs());
        Assert.Equal((1, "NEW-1"), Assert.Single(view.Inserts));
        Assert.Equal("", Assert.Single(view.Page.FindAll("#inline-socket-name input")).GetAttribute("value") ?? "");
        Assert.Empty(view.Deletes);
        Assert.Empty(view.Unknown);
    }

    /// <summary>При ошибке применения фильтра на второй странице убираются строки прежнего запроса.</summary>
    [Fact]
    public async Task FailedFilter()
    {
        await using var view = new Screen(false, 0, 0, 0, 12, 0);
        await view.Size(3, 5);
        await view.Go(3, ^2);
        Check(view, 3, 1, 2, 5, 12);
        view.FailSection = 3;
        await view.Filter(3, "IsIt", "не ИТ");
        Assert.True(view.Errors.HasError);
        Assert.DoesNotContain("N1-", view.Page.Find("#location-equipment").TextContent);
        await view.Page.Find(".clay-search-toolbar button[aria-label='Обновить дерево']").ClickAsync(new MouseEventArgs());
        Check(view, 3, 1, 1, 5, 13);
    }
}
