using System.Data;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Xunit;
using PersonHome = Kesco.App.Web.Persons.Components.Pages.Home;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессии R3 для порядка, сохранения размера и адресата Persons/Search.</summary>
public sealed class PersonSearchR3Tests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>После отмены следующая страница сохраняет принятый порядок INN и все ID.</summary>
    [Fact]
    public async Task CanceledReadKeepsAcceptedInnOrderOnNextAndPreviousPage()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = Delayed(SearchPage(Rows(1, 30)), started, release);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 30, false, 1,
            SearchPage(Rows(1, 30)), SearchPage(Rows(1, 30)), SearchPage(Rows(31, 30)), SearchPage(Rows(61, 30)),
            delayed, SearchPage(Rows(91, 5)), SearchPage(Rows(61, 30)));
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        var grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        await NextPage(page);
        await NextPage(page);
        page.WaitForAssertion(() => Assert.Equal(Enumerable.Range(61, 30), RowIds(page)));
        Assert.Equal("1↑", Assert.Single(page.FindAll(".chip-sort-badge")).TextContent.Trim());
        Assert.Equal(3, page.FindComponent<ClayGrid<PersonSearchRow>>().Instance.PageNumber);
        Assert.Equal(95, page.FindComponent<ClayGrid<PersonSearchRow>>().Instance.TotalCount);
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY ИНН ASC, КодЛица ASC)", persons.CommandLog[3]);
        Assert.Equal(61, persons.ParameterLog[3]["__start"]);
        Assert.Equal(90, persons.ParameterLog[3]["__end"]);
        var acceptedFilter = page.FindComponent<PersonSearchFilters>().Instance.Search.SelectionQuery;

        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Новый поиск"));
        page.Find("button[aria-label='поиск']").Click();
        await started.Task.WaitAsync(Wait);
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Отменено"));
        release.TrySetResult();
        page.WaitForAssertion(() => Assert.Contains("Поиск отменён", page.Markup));

        await NextPage(page);
        page.WaitForAssertion(() => Assert.Equal(new[] { 91, 92, 93, 94, 95 }, RowIds(page)));
        Assert.Equal(91, persons.ParameterLog[^1]["__start"]);
        Assert.Equal(120, persons.ParameterLog[^1]["__end"]);
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY ИНН ASC, КодЛица ASC)", persons.CommandLog[^1]);
        Assert.Equal(acceptedFilter, page.FindComponent<PersonSearchFilters>().Instance.Search.SelectionQuery);
        await PreviousPage(page);
        page.WaitForAssertion(() => Assert.Equal(Enumerable.Range(61, 30), RowIds(page)));
        Assert.Equal(61, RowIds(page).First());
        Assert.Equal(90, RowIds(page).Last());
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY ИНН ASC, КодЛица ASC)", persons.CommandLog[^1]);
    }

    /// <summary>Двойная сортировка сохраняет приоритет и направления после отмены.</summary>
    [Fact]
    public async Task CanceledReadKeepsTwoAcceptedSortColumns()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = Delayed(SearchPage(Rows(1, 30)), started, release);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 30, false, 1,
            SearchPage(Rows(1, 30)), SearchPage(Rows(1, 30)), SearchPage(Rows(95, -30)), SearchPage(Rows(95, -30)),
            delayed, SearchPage(Rows(65, -30)), SearchPage(Rows(1, 30)), SearchPage(Rows(95, -30)),
            SearchPage(Rows(1, 30)), SearchPage(Rows(31, 30)));
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        var grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("Nickname"));
        grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Новый поиск"));
        page.Find("button[aria-label='поиск']").Click();
        await started.Task.WaitAsync(Wait);
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Отменено"));
        release.TrySetResult();
        page.WaitForAssertion(() => Assert.Contains("Поиск отменён", page.Markup));

        await NextPage(page);
        Assert.Equal(31, persons.ParameterLog[^1]["__start"]);
        Assert.Equal(60, persons.ParameterLog[^1]["__end"]);
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY ИНН DESC, Кличка ASC, КодЛица ASC)", persons.CommandLog[^1]);
        var session = page.FindComponent<PersonSearchFilters>().Instance.Search;
        Assert.Equal(PersonSearchSortField.Inn, session.SortField);
        Assert.True(session.SortDescending);
        Assert.Equal(PersonSearchSortField.Nickname, session.SecondarySortField);
        Assert.False(session.SecondarySortDescending);

        grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY ИНН ASC, КодЛица ASC)", persons.CommandLog[^1]);
        grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY ИНН DESC, КодЛица ASC)", persons.CommandLog[^1]);
        grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY Кличка ASC, КодЛица ASC)", persons.CommandLog[^1]);
        await NextPage(page);
        Assert.Equal(Enumerable.Range(31, 30), RowIds(page));
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY Кличка ASC, КодЛица ASC)", persons.CommandLog[^1]);
    }

    /// <summary>Намеренное снятие сортировки сохраняет стандартный порядок.</summary>
    [Fact]
    public async Task IntentionalSortClearUsesDefaultNicknameOrder()
    {
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 30, false, 1,
            SearchPage(Rows(1, 30)), SearchPage(Rows(1, 30)), SearchPage(Rows(95, -30)), SearchPage(Rows(1, 30)),
            SearchPage(Rows(31, 30)));
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        var grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        await NextPage(page);
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY Кличка ASC, КодЛица ASC)", persons.CommandLog[^1]);
        Assert.Equal(Enumerable.Range(31, 30), RowIds(page));
    }

    /// <summary>Возврат к 30 во время записи 20 даёт компенсирующую запись и устойчивое 30.</summary>
    [Fact]
    public async Task ReturningToSavedSizeDuringPendingWriteCompensatesStore()
    {
        var store = new PersonPageSizeFixtureStore(30);
        var saveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(saveRelease);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSizeStore(
            "http://localhost/Persons/Search?execute=1&clid=20", out var page, out _, out var users, 30, 2,
            store, saveStarted, saveRelease,
            SearchPage(Rows(1, 30)), SearchPage(Rows(1, 20)), SearchPage(Rows(1, 30)), SearchPage(Rows(1, 30)));
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        var numeric = page.FindComponent<MudNumericField<int>>();
        Task? first = null;
        await numeric.InvokeAsync(() => { first = numeric.Instance.ValueChanged.InvokeAsync(20); });
        try
        {
            await saveStarted.Task.WaitAsync(Wait);
        }
        catch (TimeoutException error)
        {
            throw new TimeoutException($"Маршруты фикстуры: {string.Join(", ", users.ExecutionLog)}", error);
        }
        numeric = page.FindComponent<MudNumericField<int>>();
        Task? second = null;
        await numeric.InvokeAsync(() => { second = numeric.Instance.ValueChanged.InvokeAsync(30); });
        saveRelease.TrySetResult();
        await first!.WaitAsync(Wait);
        await second!.WaitAsync(Wait);

        Assert.Equal(30, store.Value);
        Assert.Equal([(20, 20), (20, 30)], store.Writes);
        Assert.Equal(30, page.FindComponent<MudNumericField<int>>().Instance.Value);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Persons/Search?execute=1&clid=20&PersonType=2"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        page.WaitForAssertion(() => Assert.Equal(30, page.FindComponent<MudNumericField<int>>().Instance.Value));
        Assert.Equal(30, store.Value);
    }

    /// <summary>Промежуточное 10 вытесняется, а возврат к сохранённому 30 выполняет компенсирующую запись.</summary>
    [Fact]
    public async Task PendingWritesCoalesceIntermediateSizeBeforeCompensatingSavedSize()
    {
        var store = new PersonPageSizeFixtureStore(30);
        var saveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(saveRelease);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSizeStore(
            "http://localhost/Persons/Search?execute=1&clid=20", out var page, out _, out _, 30, 1,
            store, saveStarted, saveRelease,
            SearchPage(Rows(1, 30)), SearchPage(Rows(1, 20)), SearchPage(Rows(1, 10)), SearchPage(Rows(1, 30)));
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        var numeric = page.FindComponent<MudNumericField<int>>();
        Task? first = null;
        await numeric.InvokeAsync(() => { first = numeric.Instance.ValueChanged.InvokeAsync(20); });
        await saveStarted.Task.WaitAsync(Wait);
        numeric = page.FindComponent<MudNumericField<int>>();
        Task? second = null;
        await numeric.InvokeAsync(() => { second = numeric.Instance.ValueChanged.InvokeAsync(10); });
        numeric = page.FindComponent<MudNumericField<int>>();
        Task? third = null;
        await numeric.InvokeAsync(() => { third = numeric.Instance.ValueChanged.InvokeAsync(30); });
        saveRelease.TrySetResult();
        await first!.WaitAsync(Wait);
        await second!.WaitAsync(Wait);
        await third!.WaitAsync(Wait);

        Assert.Equal(30, store.Value);
        Assert.Equal([(20, 20), (20, 30)], store.Writes);
        Assert.Equal(30, page.FindComponent<MudNumericField<int>>().Instance.Value);
    }

    /// <summary>После замены входа старый выбор молчит, а новый Б возвращается один раз с полными аргументами.</summary>
    [Theory]
    [InlineData("mvc", "mvc", "DialogResult.ashx")]
    [InlineData("mvc", "legacy", "/DialogResult.ashx")]
    [InlineData("legacy", "mvc", "/Persons/DialogResult.ashx")]
    [InlineData("legacy", "legacy", "DialogResult.ashx")]
    public async Task ReplacementMvcLegacyEntrySuppressesOldAndReturnsNewChoice(string oldMode, string newMode, string callback)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var check = new ScriptEntry { Scalar = 1, Started = started, Release = release, IgnoreCancellation = true };
        var oldQuery = oldMode == "mvc"
            ? "mvc=1&control=oldControl&callbackKey=oldKey&callbackUrl=DialogResult.ashx"
            : "callbackKey=oldKey&callbackUrl=DialogResult.ashx%3Fcontrol%3DoldControl";
        var newId = oldMode == "mvc" && newMode == "mvc" ? 7 : 8;
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&{oldQuery}&Search=А&clid=20",
            out var page, out _, out _, 30, false, 2,
            SearchPage(1, (7, "Строка А", null)), check, SearchPage(1, (newId, "Строка Б", null)), new ScriptEntry { Scalar = 1 });
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(true);
        page.WaitForAssertion(() => Assert.Contains("Строка А", page.Markup));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        Task? oldReturn = null;
        await button.InvokeAsync(() => { oldReturn = button.Instance.OnClick.InvokeAsync(); });
        await started.Task.WaitAsync(Wait);
        var newQuery = newMode == "mvc"
            ? $"mvc=1&control=newControl&callbackKey=newKey&callbackUrl={callback}"
            : $"callbackKey=newKey&callbackUrl={callback}%3Fcontrol%3DnewControl";
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo(
            $"http://localhost/Persons/Search.aspx?return=1&{newQuery}&Search=Б&clid=21"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        release.TrySetResult();
        await oldReturn!.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Contains("Строка Б", page.Markup));
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);

        button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());
        var call = Assert.Single(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        var expectedCallback = newMode == "legacy" ? $"{callback}?control=newControl" : callback;
        Assert.Equal(new Uri(new Uri("http://localhost/"), expectedCallback).AbsoluteUri, call.Arguments[0]);
        Assert.Equal("newControl", call.Arguments[1]);
        Assert.Equal("newKey", call.Arguments[2]);
        Assert.Equal(false, call.Arguments[3]);
        var json = JsonSerializer.Serialize(call.Arguments[4]);
        if (newMode == "mvc")
        {
            using var value = JsonDocument.Parse(json);
            Assert.Equal(newId.ToString(), value.RootElement[0].GetProperty("value").GetString());
            Assert.Equal("Строка Б", value.RootElement[0].GetProperty("label").GetString());
        }
        else Assert.Equal($"{newId}\u001fСтрока Б", JsonSerializer.Deserialize<string>(json));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    private static ScriptEntry Delayed(ScriptEntry page, TaskCompletionSource started, TaskCompletionSource release) => new()
    {
        ReaderFactory = page.ReaderFactory,
        Started = started,
        Release = release,
        IgnoreCancellation = true
    };

    private static (int Id, string Name, string? Inn)[] Rows(int from, int count) =>
        (count >= 0 ? Enumerable.Range(from, count) : Enumerable.Range(from + count + 1, -count).Reverse())
        .Select(id => (id, $"Лицо {id:D3}", id.ToString("D3"))).ToArray();

    private static List<int> RowIds(IRenderedComponent<PersonHome> page) => page
        .FindAll("#persons-search-grid tbody tr a")
        .Select(item => int.Parse(item.TextContent.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1]))
        .ToList();

    private static async Task NextPage(IRenderedComponent<PersonHome> page) => await PageButton(page, Icons.Material.Filled.NavigateNext);
    private static async Task PreviousPage(IRenderedComponent<PersonHome> page) => await PageButton(page, Icons.Material.Filled.NavigateBefore);

    private static async Task PageButton(IRenderedComponent<PersonHome> page, string icon)
    {
        var button = page.FindComponents<MudIconButton>().Single(item => item.Instance.Icon == icon);
        await button.InvokeAsync(() => button.Find("button").Click());
    }

    private static ScriptEntry SearchPage(params (int Id, string Name, string? Inn)[] items) => SearchPage(95, items);

    private static ScriptEntry SearchPage(int count, params (int Id, string Name, string? Inn)[] items) => new()
    {
        ReaderFactory = () =>
        {
            var total = new DataTable();
            total.Columns.Add("Total", typeof(int));
            total.Rows.Add(count);
            var rows = new DataTable();
            rows.Columns.Add("КодЛица", typeof(int));
            rows.Columns.Add("Кличка", typeof(string));
            rows.Columns.Add("ИНН", typeof(string));
            foreach (var item in items) rows.Rows.Add(item.Id, item.Name, item.Inn);
            return new DataTableReader([total, rows]);
        }
    };

    private sealed class ReleaseGuard(TaskCompletionSource release) : IDisposable
    {
        public void Dispose() => release.TrySetResult();
    }
}
