using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using Xunit;
using PersonHome = Kesco.App.Web.Persons.Components.Pages.Home;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет полноту ID и независимый порядок страниц после разных видов отмены.</summary>
public sealed class PersonSearchR4OrderTests
{
    private const string InnAsc = "ИНН ASC, КодЛица ASC";
    private const string InnDescNicknameAsc = "ИНН DESC, Кличка ASC, КодЛица ASC";
    private const string NicknameAsc = "Кличка ASC, КодЛица ASC";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Проход 1–4 и назад сравнивает все 95 ID; после отмены порядок и фильтр сохраняются.</summary>
    [Fact]
    public async Task FullOrderedTraversalAndCanceledSearchKeepEveryIdExactlyOnce()
    {
        var source = new OrderedPersonSearchSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&PersonEmployee=1", out var page, out var persons, out _, 30,
            source.Respond);
        page.WaitForAssertion(() => Assert.Equal(source.Expected(NicknameAsc, 1, 30), RowIds(page)));
        await ToggleSort(page, "INN");
        var visited = new List<int>();
        for (var number = 1; number <= 4; number++)
        {
            var expected = source.Expected(InnAsc, number, 30);
            page.WaitForAssertion(() => Assert.Equal(expected, RowIds(page)));
            Assert.Equal(number, Session(page).PageNumber);
            Assert.Equal(95, Session(page).TotalCount);
            Assert.Equal((number - 1) * 30 + 1, persons.ParameterLog[^1]["__start"]);
            Assert.Equal(number * 30, persons.ParameterLog[^1]["__end"]);
            Assert.Equal(InnAsc, source.Orders[^1]);
            visited.AddRange(expected);
            if (number == 3) Assert.Equal("1↑", Assert.Single(page.FindAll(".chip-sort-badge")).TextContent.Trim());
            if (number < 4) await NextPage(page);
        }
        Assert.Equal(95, visited.Count);
        Assert.Equal(95, visited.Distinct().Count());
        Assert.Equal(source.OrderedIds(InnAsc), visited);
        await PreviousPage(page);
        Assert.Equal(source.Expected(InnAsc, 3, 30), RowIds(page));
        await PreviousPage(page);
        Assert.Equal(source.Expected(InnAsc, 2, 30), RowIds(page));
        await NextPage(page);
        var acceptedFilter = Session(page).SelectionQuery;
        var acceptedIds = RowIds(page);
        source.DelayNext(started, release);
        await EditText(page, "Новый");
        var searching = await StartSearch(page);
        await started.Task.WaitAsync(Wait);
        await EditText(page, "Отмена");
        release.TrySetResult();
        await searching.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.True(Session(page).Canceled));

        Assert.Equal(acceptedIds, RowIds(page));
        Assert.Equal(acceptedFilter, Session(page).SelectionQuery);
        Assert.Equal(30, Session(page).PageSize);
        Assert.Equal(InnAsc, source.Orders[^1]);
        Assert.Empty(page.FindAll(".chip-sort-badge"));
        await NextPage(page);
        Assert.Equal(source.Expected(InnAsc, 4, 30), RowIds(page));
        Assert.Equal(InnAsc, source.Orders[^1]);
        await PreviousPage(page);
        Assert.Equal(acceptedIds, RowIds(page));
        Assert.Equal(persons.ParameterLog[0]["Search"], persons.ParameterLog[^1]["Search"]);
        Assert.All(persons.ParameterLog, parameters => Assert.Equal(1, parameters["PersonEmployee"]));
    }

    /// <summary>Отмена поиска, сортировки, размера, страницы, фильтра и сброса сохраняет одно принятое состояние.</summary>
    [Theory]
    [InlineData("search")]
    [InlineData("sort")]
    [InlineData("size")]
    [InlineData("page")]
    [InlineData("filter")]
    [InlineData("reset")]
    public async Task CanceledOperationsKeepAcceptedFilterOrderAndIds(string operation)
    {
        var source = new OrderedPersonSearchSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&PersonEmployee=1", out var page, out var persons, out _, 30,
            source.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        await ToggleSort(page, "INN");
        await NextPage(page);
        await NextPage(page);
        var acceptedFilter = Session(page).SelectionQuery;
        var acceptedIds = source.Expected(InnAsc, 3, 30);
        Assert.Equal(acceptedIds, RowIds(page));
        source.DelayNext(started, release);
        Task pending;
        if (operation == "sort") pending = await StartToggleSort(page, "Nickname");
        else if (operation == "size") pending = await StartPageSize(page, 20);
        else if (operation == "page") pending = await StartNextPage(page);
        else
        {
            if (operation == "filter") await TogglePersonCheck(page);
            if (operation is "search" or "reset") await EditText(page, "Новый");
            pending = await StartSearch(page);
        }
        await started.Task.WaitAsync(Wait);
        if (operation == "filter") await TogglePersonCheck(page);
        else if (operation == "reset") await ResetFilters(page);
        else await EditText(page, "Отмена");
        release.TrySetResult();
        await pending.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.True(Session(page).Canceled));

        Assert.Equal(acceptedIds, RowIds(page));
        Assert.Equal(acceptedFilter, Session(page).SelectionQuery);
        Assert.Equal(30, Session(page).PageSize);
        Assert.Equal(3, Session(page).PageNumber);
        Assert.Equal(PersonSearchSortField.Inn, Session(page).SortField);
        Assert.False(Session(page).SortDescending);
        await NextPage(page);
        Assert.Equal(source.Expected(InnAsc, 4, 30), RowIds(page));
        Assert.Equal(91, persons.ParameterLog[^1]["__start"]);
        Assert.Equal(120, persons.ParameterLog[^1]["__end"]);
        Assert.Equal(InnAsc, source.Orders[^1]);
        await PreviousPage(page);
        Assert.Equal(acceptedIds, RowIds(page));
        Assert.Equal(acceptedFilter, Session(page).SelectionQuery);
    }

    /// <summary>Двойной порядок с повторяющимися ИНН и псевдонимами сохраняет второй ключ и ID.</summary>
    [Fact]
    public async Task TwoColumnOrderUsesNicknameAndIdTieBreakersAcrossPages()
    {
        var source = new OrderedPersonSearchSource();
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&Search=А", out var page, out var persons, out _, 30, source.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        await ToggleSort(page, "Nickname");
        await ToggleSort(page, "INN");
        await ToggleSort(page, "INN");
        var expectedOrder = source.OrderedIds(InnDescNicknameAsc);
        Assert.NotEqual(source.OrderedIds("ИНН DESC, КодЛица ASC"), expectedOrder);
        Assert.Equal(66, expectedOrder[29]);
        Assert.Equal(67, expectedOrder[30]);
        Assert.Equal(source.Row(67).Inn, source.Row(66).Inn);
        Assert.Equal(source.Row(67).Name, source.Row(66).Name);
        var all = new List<int>();
        for (var number = 1; number <= 4; number++)
        {
            var expected = source.Expected(InnDescNicknameAsc, number, 30);
            Assert.Equal(expected, RowIds(page));
            Assert.Equal(InnDescNicknameAsc, source.Orders[^1]);
            Assert.Equal((number - 1) * 30 + 1, persons.ParameterLog[^1]["__start"]);
            Assert.Equal(number * 30, persons.ParameterLog[^1]["__end"]);
            all.AddRange(expected);
            if (number < 4) await NextPage(page);
        }
        Assert.Equal(source.OrderedIds(InnDescNicknameAsc), all);
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    private static PersonSearchSession Session(IRenderedComponent<PersonHome> page) =>
        page.FindComponent<PersonSearchFilters>().Instance.Search;

    private static List<int> RowIds(IRenderedComponent<PersonHome> page) => page
        .FindAll("#persons-search-grid tbody tr a")
        .Select(item => int.Parse(Regex.Match(item.GetAttribute("href") ?? "", @"[?&]id=(\d+)").Groups[1].Value))
        .ToList();

    private static Task NextPage(IRenderedComponent<PersonHome> page) => PageButton(page, Icons.Material.Filled.NavigateNext);
    private static Task PreviousPage(IRenderedComponent<PersonHome> page) => PageButton(page, Icons.Material.Filled.NavigateBefore);

    private static async Task PageButton(IRenderedComponent<PersonHome> page, string icon)
    {
        var button = page.FindComponents<MudIconButton>().Single(item => item.Instance.Icon == icon);
        await button.InvokeAsync(() => button.Find("button").Click());
    }

    private static Task<Task> StartNextPage(IRenderedComponent<PersonHome> page) => StartPageButton(page, Icons.Material.Filled.NavigateNext);

    private static async Task<Task> StartPageButton(IRenderedComponent<PersonHome> page, string icon)
    {
        var button = page.FindComponents<MudIconButton>().Single(item => item.Instance.Icon == icon);
        Task? pending = null;
        await button.InvokeAsync(() => { pending = button.Find("button").ClickAsync(new MouseEventArgs()); });
        return pending!;
    }

    private static async Task ToggleSort(IRenderedComponent<PersonHome> page, string column) =>
        await (await StartToggleSort(page, column)).WaitAsync(Wait);

    private static async Task<Task> StartToggleSort(IRenderedComponent<PersonHome> page, string column)
    {
        var grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        Task? pending = null;
        await grid.InvokeAsync(() => { pending = grid.Instance.ToggleSort(column); });
        return pending!;
    }

    private static async Task<Task> StartPageSize(IRenderedComponent<PersonHome> page, int size)
    {
        var numeric = page.FindComponent<MudNumericField<int>>();
        Task? pending = null;
        await numeric.InvokeAsync(() => { pending = numeric.Instance.ValueChanged.InvokeAsync(size); });
        return pending!;
    }

    private static async Task<Task> StartSearch(IRenderedComponent<PersonHome> page)
    {
        Task? pending = null;
        await page.InvokeAsync(() => { pending = page.Find("button[aria-label='поиск']").ClickAsync(new MouseEventArgs()); });
        return pending!;
    }

    private static async Task EditText(IRenderedComponent<PersonHome> page, string value)
    {
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync(value));
    }

    private static async Task TogglePersonCheck(IRenderedComponent<PersonHome> page)
    {
        var filters = page.FindComponent<PersonSearchFilters>();
        var checkbox = filters.FindComponents<ClayCheckbox>().Single(item => item.Instance.Label == "Показывать только");
        await checkbox.InvokeAsync(() => checkbox.Find("div").Click());
    }

    private static async Task ResetFilters(IRenderedComponent<PersonHome> page)
    {
        var button = page.FindComponents<ClayToolbarButton>().Single(item => item.Instance.Options.Text == "Убрать ограничения на поиск");
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());
    }

    private sealed class ReleaseGuard(TaskCompletionSource release) : IDisposable
    {
        public void Dispose() => release.TrySetResult();
    }
}

/// <summary>Независимо сортирует стабильный набор и отвечает по фактическому ORDER BY и диапазону.</summary>
internal sealed class OrderedPersonSearchSource
{
    private readonly IReadOnlyList<PersonSearchRow> _rows;
    private readonly Dictionary<string, IReadOnlyList<PersonSearchRow>> _orders;
    private TaskCompletionSource? _started;
    private TaskCompletionSource? _release;
    private bool _delayNext;

    internal OrderedPersonSearchSource()
    {
        _rows = Enumerable.Range(1, 95).Select(id => new PersonSearchRow
        {
            Id = id,
            Inn = ((id - 1) / 4).ToString("D3"),
            Name = $"Псевдоним {4 - (id - 1) % 4:D1}"
        }).ToArray();
        _rows[65].Name = "Псевдоним 2";
        _rows[63].Inn = "023";
        _orders = new()
        {
            ["ИНН ASC, КодЛица ASC"] = _rows.OrderBy(row => row.Inn, StringComparer.Ordinal).ThenBy(row => row.Id).ToArray(),
            ["ИНН ASC, Кличка ASC, КодЛица ASC"] = _rows.OrderBy(row => row.Inn, StringComparer.Ordinal)
                .ThenBy(row => row.Name, StringComparer.Ordinal).ThenBy(row => row.Id).ToArray(),
            ["ИНН DESC, Кличка ASC, КодЛица ASC"] = _rows.OrderByDescending(row => row.Inn, StringComparer.Ordinal)
                .ThenBy(row => row.Name, StringComparer.Ordinal).ThenBy(row => row.Id).ToArray(),
            ["ИНН DESC, КодЛица ASC"] = _rows.OrderByDescending(row => row.Inn, StringComparer.Ordinal).ThenBy(row => row.Id).ToArray(),
            ["Кличка ASC, КодЛица ASC"] = _rows.OrderBy(row => row.Name, StringComparer.Ordinal).ThenBy(row => row.Id).ToArray(),
            ["Кличка ASC, ИНН ASC, КодЛица ASC"] = _rows.OrderBy(row => row.Name, StringComparer.Ordinal)
                .ThenBy(row => row.Inn, StringComparer.Ordinal).ThenBy(row => row.Id).ToArray()
        };
    }

    internal List<string> Orders { get; } = [];

    internal void DelayNext(TaskCompletionSource started, TaskCompletionSource release)
    {
        Assert.False(_delayNext);
        _delayNext = true;
        _started = started;
        _release = release;
    }

    internal IReadOnlyList<int> OrderedIds(string order) => _orders[order].Select(row => row.Id).ToArray();

    internal PersonSearchRow Row(int id) => _rows[id - 1];

    internal IReadOnlyList<int> Expected(string order, int page, int size) => _orders[order]
        .Skip((page - 1) * size).Take(size).Select(row => row.Id).ToArray();

    internal ScriptEntry Respond(DbCommand command)
    {
        const string marker = "ROW_NUMBER() OVER (ORDER BY ";
        Assert.Contains("EXEC dbo.sp_Лица_Поиск", command.CommandText);
        var begin = command.CommandText.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(begin >= 0, command.CommandText);
        begin += marker.Length;
        var end = command.CommandText.IndexOf(") AS __row", begin, StringComparison.Ordinal);
        Assert.True(end > begin, command.CommandText);
        var order = command.CommandText[begin..end];
        var parameters = command.Parameters.Cast<DbParameter>().ToDictionary(item => item.ParameterName, item => item.Value);
        var start = Assert.IsType<int>(parameters["__start"]);
        var finish = Assert.IsType<int>(parameters["__end"]);
        Assert.True(finish >= start);
        Assert.InRange(finish - start + 1, 1, 30);
        Orders.Add(order);
        var response = Create(_orders[order], start, finish);
        if (!_delayNext) return response;
        _delayNext = false;
        var delayed = new ScriptEntry
        {
            ReaderFactory = response.ReaderFactory,
            Started = _started,
            Release = _release,
            IgnoreCancellation = true
        };
        _started = null;
        _release = null;
        return delayed;
    }

    private static ScriptEntry Create(IReadOnlyList<PersonSearchRow> ordered, int start, int finish) => new()
    {
        ReaderFactory = () =>
        {
            var total = new DataTable();
            total.Columns.Add("Total", typeof(int));
            total.Rows.Add(ordered.Count);
            var rows = new DataTable();
            rows.Columns.Add("КодЛица", typeof(int));
            rows.Columns.Add("Кличка", typeof(string));
            rows.Columns.Add("ИНН", typeof(string));
            foreach (var row in ordered.Skip(start - 1).Take(finish - start + 1))
                rows.Rows.Add(row.Id, row.Name, row.Inn);
            return new DataTableReader([total, rows]);
        }
    };
}
