using System.Data;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Xunit;
using PersonHome = Kesco.App.Web.Persons.Components.Pages.Home;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет восстановление исчезнувшей страницы на настоящей форме Persons/Search.</summary>
public sealed class PersonSearchR4PageTests
{
    private const string RequestId = "0123456789abcdef0123456789abcdef";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Сокращение 8→5 восстанавливает первую страницу и выбор с прежним фильтром.</summary>
    [Fact]
    public async Task VanishedSecondPageRecoversFirstAndKeepsSelectionFilter()
    {
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=А&execute=1",
            out var page, out var persons, out _, 5, false, 1,
            SearchPage(8, 1, 2, 3, 4, 5), SearchPage(5), SearchPage(5, 101, 102, 103, 104, 105), new ScriptEntry { Scalar = 1 });
        page.WaitForAssertion(() => Assert.Equal([1, 2, 3, 4, 5], RowIds(page)));

        await NextPage(page);

        page.WaitForAssertion(() => Assert.Equal([101, 102, 103, 104, 105], RowIds(page)));
        AssertPage(page, 1, 5, 5);
        Assert.Equal(3, persons.CommandLog.Count);
        AssertBounds(persons, 1, 6, 10);
        AssertBounds(persons, 2, 1, 5);
        Assert.All(persons.ParameterLog.Take(3), parameters => Assert.Equal("А", parameters["Search"]));
        var button = page.FindComponents<ClayButton>().First(item => item.Instance.Text == "Выбрать");
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());
        var returnCall = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(RequestId, returnCall.Arguments[0]);
        Assert.Equal(101, returnCall.Arguments[1]);
        Assert.Equal(2, returnCall.Arguments.Count);
        Assert.Equal("А", persons.ParameterLog[^1]["Search"]);
        Assert.Equal(101, persons.ParameterLog[^1]["PersonId"]);
    }

    /// <summary>Сокращение 11→10/6 восстанавливает именно вторую страницу.</summary>
    [Theory]
    [InlineData(10, 5)]
    [InlineData(6, 1)]
    public async Task VanishedThirdPageRecoversSecond(int total, int rowCount)
    {
        var expected = total == 10 ? [106, 107, 108, 109, 110] : new[] { 106 };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(11, 1, 2, 3, 4, 5), SearchPage(11, 6, 7, 8, 9, 10), SearchPage(total), SearchPage(total, expected),
            SearchPage(total, 101, 102, 103, 104, 105));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        await NextPage(page);
        page.WaitForAssertion(() => Assert.Equal([6, 7, 8, 9, 10], RowIds(page)));

        await NextPage(page);

        page.WaitForAssertion(() => Assert.Equal(expected, RowIds(page)));
        Assert.Equal(rowCount, RowIds(page).Count);
        AssertPage(page, 2, total, 5);
        Assert.Equal(4, persons.CommandLog.Count);
        AssertBounds(persons, 2, 11, 15);
        AssertBounds(persons, 3, 6, 10);
        await PreviousPage(page);
        page.WaitForAssertion(() => Assert.Equal([101, 102, 103, 104, 105], RowIds(page)));
        AssertPage(page, 1, total, 5);
    }

    /// <summary>Нулевое количество принимает корректную пустую первую страницу без повторного чтения.</summary>
    [Fact]
    public async Task VanishedPageWithZeroTotalAcceptsEmptyFirstWithoutSecondRead()
    {
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search.aspx?return=1&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http%3A%2F%2Flocalhost&execute=1",
            out var page, out var persons, out _, 5, false, 1,
            SearchPage(11, 1, 2, 3, 4, 5), SearchPage(11, 6, 7, 8, 9, 10), SearchPage(0));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        await NextPage(page);
        await NextPage(page);

        page.WaitForAssertion(() => Assert.Empty(RowIds(page)));
        AssertPage(page, 1, 0, 5);
        Assert.Equal(3, persons.CommandLog.Count);
        Assert.Contains("лица не найдены", page.Markup);
        Assert.Empty(page.FindAll("#persons-search-grid button[aria-label='Выбрать']"));
    }

    /// <summary>Сокращение 8→6 оставляет допустимую вторую страницу без дополнительного чтения.</summary>
    [Fact]
    public async Task ValidShrunkenSecondPageDoesNotReadAgainAndNavigatesBack()
    {
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(8, 1, 2, 3, 4, 5), SearchPage(6, 6), SearchPage(6, 1, 2, 3, 4, 5));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        await NextPage(page);

        page.WaitForAssertion(() => Assert.Equal([6], RowIds(page)));
        AssertPage(page, 2, 6, 5);
        Assert.Equal(2, persons.CommandLog.Count);
        await PreviousPage(page);
        page.WaitForAssertion(() => Assert.Equal([1, 2, 3, 4, 5], RowIds(page)));
        AssertPage(page, 1, 6, 5);
    }

    /// <summary>Повторное сокращение до нуля завершает восстановление пустой первой страницей.</summary>
    [Fact]
    public async Task RecoveryReadWithZeroTotalAcceptsEmptyFirstWithoutThirdRead()
    {
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(11, 1, 2, 3, 4, 5), SearchPage(11, 6, 7, 8, 9, 10), SearchPage(10), SearchPage(0));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        await NextPage(page);
        await NextPage(page);

        page.WaitForAssertion(() => Assert.Empty(RowIds(page)));
        AssertPage(page, 1, 0, 5);
        Assert.Equal(4, persons.CommandLog.Count);
    }

    /// <summary>Повторное исчезновение при положительном количестве даёт отказ с явным успешным повтором.</summary>
    [Fact]
    public async Task RepeatedPositiveEmptyRecoveryFailsWithoutThirdReadAndCanRetry()
    {
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(11, 1, 2, 3, 4, 5), SearchPage(11, 6, 7, 8, 9, 10), SearchPage(10), SearchPage(5),
            SearchPage(5, 1, 2, 3, 4, 5));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        await NextPage(page);
        await NextPage(page);

        page.WaitForAssertion(() => Assert.True(Session(page).Failed));
        Assert.Empty(RowIds(page));
        Assert.Equal(4, persons.CommandLog.Count);
        Assert.Contains("Нажмите «поиск» для повтора", page.Markup);
        Assert.Equal(2, page.Markup.Split("Нажмите «поиск» для повтора").Length);
        Assert.DoesNotContain("Подробности ошибки приведены выше", page.Markup);
        Assert.Empty(page.FindAll("#persons-search-grid button[aria-label='Выбрать']"));
        await page.InvokeAsync(() => page.Find("button[aria-label='поиск']").Click());
        page.WaitForAssertion(() => Assert.Equal([1, 2, 3, 4, 5], RowIds(page)));
        AssertPage(page, 1, 5, 5);
        Assert.False(Session(page).Failed);
    }

    /// <summary>Актуальная ошибка восстановительного чтения сохраняет общий баннер и повтор.</summary>
    [Fact]
    public async Task RecoverySqlErrorKeepsErrorContractAndAllowsRetry()
    {
        var error = SqlExceptionFactory.Create(207, "recovery failed");
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(8, 1, 2, 3, 4, 5), SearchPage(5), Script.Error(error), SearchPage(5, 1, 2, 3, 4, 5));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        await NextPage(page);

        page.WaitForAssertion(() => Assert.True(Session(page).Failed));
        Assert.True(ctx.Services.GetRequiredService<ClayErrorService>().HasError);
        Assert.Empty(RowIds(page));
        await page.InvokeAsync(() => page.Find("button[aria-label='поиск']").Click());
        page.WaitForAssertion(() => Assert.Equal([1, 2, 3, 4, 5], RowIds(page)));
        AssertPage(page, 1, 5, 5);
        Assert.Equal(4, persons.CommandLog.Count);
    }

    /// <summary>Отмена первого ответа не запускает восстановительное чтение.</summary>
    [Fact]
    public async Task CanceledFirstShrunkenResponseDoesNotStartRecoveryRead()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(8, 1, 2, 3, 4, 5), Delayed(SearchPage(5), started, release));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        var navigating = await StartNextPage(page, started);
        await EditText(page, "Отмена");
        release.TrySetResult();
        await navigating.WaitAsync(Wait);

        page.WaitForAssertion(() => Assert.True(Session(page).Canceled));
        Assert.Equal(2, persons.CommandLog.Count);
        Assert.Equal([1, 2, 3, 4, 5], RowIds(page));
        AssertPage(page, 1, 8, 5);
    }

    /// <summary>Редактирование во время второго чтения отклоняет поздние строки.</summary>
    [Fact]
    public async Task EditDuringRecoveryReadRejectsLateRows()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(8, 1, 2, 3, 4, 5), SearchPage(5), Delayed(SearchPage(5, 101, 102, 103, 104, 105), started, release));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        var navigating = await StartNextPage(page, started);
        Assert.True(Session(page).Loading);
        var selectionButtons = page.FindComponents<ClayButton>().Where(item => item.Instance.Text == "Выбрать").ToArray();
        Assert.NotEmpty(selectionButtons);
        Assert.All(selectionButtons, button => Assert.True(button.Instance.Disabled));
        await EditText(page, "Отмена");
        release.TrySetResult();
        await navigating.WaitAsync(Wait);

        page.WaitForAssertion(() => Assert.True(Session(page).Canceled));
        Assert.False(Session(page).Loading);
        Assert.Equal([1, 2, 3, 4, 5], RowIds(page));
        AssertPage(page, 1, 8, 5);
        Assert.Equal(3, persons.CommandLog.Count);
    }

    /// <summary>Новый поиск вытесняет второе чтение и поздний ответ не снимает его состояние.</summary>
    [Fact]
    public async Task ReplacementSearchWinsOverLateRecoveryRead()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(8, 1, 2, 3, 4, 5), SearchPage(5), Delayed(SearchPage(5, 101, 102, 103, 104, 105), started, release),
            SearchPage(1, 201));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        var navigating = await StartNextPage(page, started);
        await EditText(page, "Новый");
        await page.InvokeAsync(() => page.Find("button[aria-label='поиск']").Click());
        release.TrySetResult();
        await navigating.WaitAsync(Wait);

        page.WaitForAssertion(() => Assert.Equal([201], RowIds(page)));
        AssertPage(page, 1, 1, 5);
        Assert.False(Session(page).Loading);
        Assert.Equal(4, persons.CommandLog.Count);
    }

    /// <summary>Смена входа во время второго чтения сохраняет новый CLID и выдачу.</summary>
    [Fact]
    public async Task ReplacementAddressWinsOverLateRecoveryRead()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1&clid=20", out var page, out var persons, out _, 5, false, 2,
            SearchPage(8, 1, 2, 3, 4, 5), SearchPage(5), Delayed(SearchPage(5, 101, 102, 103, 104, 105), started, release),
            SearchPage(1, 201));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        var navigating = await StartNextPage(page, started);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Persons/Search?execute=1&clid=21"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        release.TrySetResult();
        await navigating.WaitAsync(Wait);

        page.WaitForAssertion(() => Assert.Equal([201], RowIds(page)));
        AssertPage(page, 1, 1, 5);
        Assert.False(Session(page).Loading);
        Assert.DoesNotContain(101, RowIds(page));
    }

    /// <summary>Dispose во время второго чтения безопасно завершает поздний источник.</summary>
    [Fact]
    public async Task DisposeDuringRecoveryReadRejectsLateRows()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 5, false, 1,
            SearchPage(8, 1, 2, 3, 4, 5), SearchPage(5), Delayed(SearchPage(5, 101, 102, 103, 104, 105), started, release));
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        var navigating = await StartNextPage(page, started);
        await page.InvokeAsync(() => page.Instance.Dispose());
        release.TrySetResult();
        await navigating.WaitAsync(Wait);
        Assert.Equal(3, persons.CommandLog.Count);
    }

    /// <summary>Поздняя ошибка отменённого второго чтения не меняет форму и общий баннер.</summary>
    [Fact]
    public async Task CanceledRecoverySqlErrorDoesNotReplaceFormOrGlobalError()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = Delayed(SearchPage(5), started, release);
        var late = new ScriptEntry
        {
            ReaderFactory = delayed.ReaderFactory,
            Started = started,
            Release = release,
            IgnoreCancellation = true,
            Exception = SqlExceptionFactory.Create(207, "late recovery")
        };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out _, out _, 5, false, 1,
            SearchPage(8, 1, 2, 3, 4, 5), SearchPage(5), late);
        page.WaitForAssertion(() => Assert.Equal(5, RowIds(page).Count));
        var navigating = await StartNextPage(page, started);
        await EditText(page, "Отмена");
        release.TrySetResult();
        await navigating.WaitAsync(Wait);

        page.WaitForAssertion(() => Assert.True(Session(page).Canceled));
        Assert.False(Session(page).Failed);
        Assert.False(ctx.Services.GetRequiredService<ClayErrorService>().HasError);
        Assert.Equal([1, 2, 3, 4, 5], RowIds(page));
        AssertPage(page, 1, 8, 5);
    }

    private static PersonSearchSession Session(IRenderedComponent<PersonHome> page) =>
        page.FindComponent<PersonSearchFilters>().Instance.Search;

    private static List<int> RowIds(IRenderedComponent<PersonHome> page) => page
        .FindAll("#persons-search-grid tbody tr a")
        .Select(item => int.Parse(item.TextContent.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1]))
        .ToList();

    private static void AssertPage(IRenderedComponent<PersonHome> page, int number, int total, int size)
    {
        var session = Session(page);
        Assert.Equal(number, session.PageNumber);
        Assert.Equal(total, session.TotalCount);
        Assert.Equal(size, session.PageSize);
        var grid = page.FindComponent<ClayGrid<PersonSearchRow>>().Instance;
        Assert.Equal(number, grid.PageNumber);
        Assert.Equal(total, grid.TotalCount);
        var numeric = page.FindComponents<MudNumericField<int>>();
        if (numeric.Count > 0) Assert.Equal(size, numeric[0].Instance.Value);
    }

    private static void AssertBounds(ScriptedConnection persons, int command, int start, int end)
    {
        Assert.Equal(start, persons.ParameterLog[command]["__start"]);
        Assert.Equal(end, persons.ParameterLog[command]["__end"]);
    }

    private static Task NextPage(IRenderedComponent<PersonHome> page) => PageButton(page, Icons.Material.Filled.NavigateNext);
    private static Task PreviousPage(IRenderedComponent<PersonHome> page) => PageButton(page, Icons.Material.Filled.NavigateBefore);

    private static async Task PageButton(IRenderedComponent<PersonHome> page, string icon)
    {
        var button = page.FindComponents<MudIconButton>().Single(item => item.Instance.Icon == icon);
        await button.InvokeAsync(() => button.Find("button").Click());
    }

    private static async Task<Task> StartNextPage(IRenderedComponent<PersonHome> page, TaskCompletionSource started)
    {
        var button = page.FindComponents<MudIconButton>().Single(item => item.Instance.Icon == Icons.Material.Filled.NavigateNext);
        Task? pending = null;
        await button.InvokeAsync(() => { pending = button.Find("button").ClickAsync(new MouseEventArgs()); });
        await started.Task.WaitAsync(Wait);
        return pending!;
    }

    private static async Task EditText(IRenderedComponent<PersonHome> page, string value)
    {
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync(value));
    }

    private static ScriptEntry Delayed(ScriptEntry response, TaskCompletionSource started, TaskCompletionSource release) => new()
    {
        ReaderFactory = response.ReaderFactory,
        Started = started,
        Release = release,
        IgnoreCancellation = true
    };

    private static ScriptEntry SearchPage(int total, params int[] ids) => SearchPage(total, (IEnumerable<int>)ids);

    private static ScriptEntry SearchPage(int total, IEnumerable<int> ids) => new()
    {
        ReaderFactory = () =>
        {
            var count = new DataTable();
            count.Columns.Add("Total", typeof(int));
            count.Rows.Add(total);
            var rows = new DataTable();
            rows.Columns.Add("КодЛица", typeof(int));
            rows.Columns.Add("Кличка", typeof(string));
            rows.Columns.Add("ИНН", typeof(string));
            foreach (var id in ids) rows.Rows.Add(id, $"Лицо {id:D3}", (2000 - id).ToString());
            return new DataTableReader([count, rows]);
        }
    };

    private sealed class ReleaseGuard(TaskCompletionSource release) : IDisposable
    {
        public void Dispose() => release.TrySetResult();
    }
}
