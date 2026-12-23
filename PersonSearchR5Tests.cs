using System.Data.Common;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Xunit;
using PersonHome = Kesco.App.Web.Persons.Components.Pages.Home;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет согласованность размера ClayGrid и принятого состояния после отказов.</summary>
public sealed class PersonSearchR5Tests
{
    private const string RequestId = "0123456789abcdef0123456789abcdef";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>SQL-ошибка чтения 100 не оставляет грид в 100; повтор 30 открывает обе страницы и выбор.</summary>
    [Fact]
    public async Task FailedSizeChangeRestoresAcceptedGridForRetryAndNextPage()
    {
        var settings = new PersonPageSizeSettingsSource();
        var responses = new Queue<ScriptEntry>([
            Page(45, Enumerable.Range(1, 30)), Page(45, Enumerable.Range(1, 30)),
            Script.Error(SqlExceptionFactory.Create(207, "size read failed")),
            Page(45, Enumerable.Range(1, 30)), Page(45, Enumerable.Range(31, 15)), new ScriptEntry { Scalar = 1 }
        ]);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=А&execute=1&clid=20",
            out var page, out var persons, out _, 30, command => RespondSearch(command, responses), settings.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        await ToggleSort(page, "INN");
        await (await StartPageSize(page, 100)).WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.True(Session(page).Failed));
        Assert.Equal(30, Session(page).PageSize);
        Assert.Empty(settings.CompletedWrites);

        await page.InvokeAsync(() => page.Find("button[aria-label='поиск']").Click());
        page.WaitForAssertion(() => Assert.Equal(Enumerable.Range(1, 30), RowIds(page)));
        Assert.Equal(30, Session(page).PageSize);
        Assert.Equal(30, Numeric(page).Instance.Value);
        Assert.Equal(PersonSearchSortField.Inn, Session(page).SortField);
        AssertBounds(persons, 1, 30);
        var next = NextButton(page);
        Assert.False(next.Instance.Disabled);
        await next.InvokeAsync(() => next.Find("button").Click());
        page.WaitForAssertion(() => Assert.Equal(Enumerable.Range(31, 15), RowIds(page)));
        AssertBounds(persons, 31, 60);
        Assert.Contains("ORDER BY ИНН ASC, КодЛица ASC", persons.CommandLog[^1]);
        Assert.Equal(45, Session(page).TotalCount);
        Assert.Empty(settings.CompletedWrites);

        var select = page.FindComponents<ClayButton>().First(item => item.Instance.Text == "Выбрать");
        await select.InvokeAsync(() => select.Instance.OnClick.InvokeAsync());
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(RequestId, call.Arguments[0]);
        Assert.Equal(31, call.Arguments[1]);
        Assert.Equal(31, persons.ParameterLog[^1]["PersonId"]);
    }

    /// <summary>Enter во время чтения 100 не запускает второй поиск; принятые 100 показывают все 45 строк.</summary>
    [Fact]
    public async Task EnterDuringPendingSizeReadDoesNotStartSecondSearch()
    {
        var settings = new PersonPageSizeSettingsSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = Delayed(Page(45, Enumerable.Range(1, 45)), started, release);
        var responses = new Queue<ScriptEntry>([Page(45, Enumerable.Range(1, 30)), delayed, Page(45, Enumerable.Range(1, 45))]);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&clid=20&PersonType=1", out var page, out var persons, out _, 30,
            command => RespondSearch(command, responses), settings.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        var changing = await StartPageSize(page, 100);
        await started.Task.WaitAsync(Wait);
        var entering = page.Find(".clay-search-input").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = "Enter" });
        Assert.True(Session(page).Loading);
        release.TrySetResult();
        await changing.WaitAsync(Wait);
        await entering.WaitAsync(Wait);
        Assert.Equal(2, persons.CommandLog.Count);

        page.WaitForAssertion(() => Assert.Equal(45, RowIds(page).Count));
        Assert.Equal(Enumerable.Range(1, 45), RowIds(page));
        Assert.Equal(100, Session(page).PageSize);
        Assert.Equal(2, persons.CommandLog.Count);
        Assert.Equal([(20, 100)], settings.CompletedWrites);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Persons/Search?execute=1&clid=20&PersonType=2"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        page.WaitForAssertion(() => Assert.Equal(45, RowIds(page).Count));
        Assert.Equal(100, Session(page).PageSize);
        Assert.Equal(100, settings.Value(20));
    }

    /// <summary>Отклонённая во время выбора смена 100/10 не оставляет внутренний размер грида изменённым.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(10)]
    public async Task RejectedSizeChangeDuringSelectionRestoresAcceptedGrid(int rejectedSize)
    {
        var settings = new PersonPageSizeSettingsSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var check = new ScriptEntry { Scalar = 0, Started = started, Release = release, IgnoreCancellation = true };
        var responses = new Queue<ScriptEntry>([Page(45, Enumerable.Range(1, 30)), check, Page(45, Enumerable.Range(31, 15)), new ScriptEntry { Scalar = 1 }]);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=А&execute=1&clid=20",
            out var page, out var persons, out _, 30, command => RespondSearch(command, responses), settings.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowIds(page).Count));
        var select = page.FindComponents<ClayButton>().First(item => item.Instance.Text == "Выбрать");
        Task? returning = null;
        await select.InvokeAsync(() => { returning = select.Instance.OnClick.InvokeAsync(); });
        await started.Task.WaitAsync(Wait);
        await (await StartPageSize(page, rejectedSize)).WaitAsync(Wait);
        var observedSize = Numeric(page).Instance.Value;
        Assert.Equal(2, persons.CommandLog.Count);
        release.TrySetResult();
        await returning!.WaitAsync(Wait);
        Assert.Equal(30, observedSize);
        Assert.Equal(30, Session(page).PageSize);
        Assert.Empty(settings.CompletedWrites);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);

        var next = NextButton(page);
        Assert.False(next.Instance.Disabled);
        await next.InvokeAsync(() => next.Find("button").Click());
        page.WaitForAssertion(() => Assert.Equal(Enumerable.Range(31, 15), RowIds(page)));
        AssertBounds(persons, 31, 60);
        Assert.Equal(30, Numeric(page).Instance.Value);
        Assert.Empty(RowIds(page).Intersect(Enumerable.Range(1, 30)));
        select = page.FindComponents<ClayButton>().First(item => item.Instance.Text == "Выбрать");
        await select.InvokeAsync(() => select.Instance.OnClick.InvokeAsync());
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(RequestId, call.Arguments[0]);
        Assert.Equal(31, call.Arguments[1]);
    }

    private static PersonSearchSession Session(IRenderedComponent<PersonHome> page) =>
        page.FindComponent<PersonSearchFilters>().Instance.Search;

    private static IRenderedComponent<MudNumericField<int>> Numeric(IRenderedComponent<PersonHome> page) =>
        page.FindComponent<MudNumericField<int>>();

    private static IRenderedComponent<MudIconButton> NextButton(IRenderedComponent<PersonHome> page) =>
        page.FindComponents<MudIconButton>().Single(item => item.Instance.Icon == Icons.Material.Filled.NavigateNext);

    private static List<int> RowIds(IRenderedComponent<PersonHome> page) => page
        .FindAll("#persons-search-grid tbody tr a")
        .Select(item => int.Parse(item.TextContent.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1]))
        .ToList();

    private static ScriptEntry RespondSearch(DbCommand command, Queue<ScriptEntry> responses)
    {
        Assert.Contains("sp_Лица_Поиск", command.CommandText);
        Assert.NotEmpty(responses);
        return responses.Dequeue();
    }

    private static void AssertBounds(ScriptedConnection persons, int start, int end)
    {
        Assert.Equal(start, persons.ParameterLog[^1]["__start"]);
        Assert.Equal(end, persons.ParameterLog[^1]["__end"]);
    }

    private static async Task<Task> StartPageSize(IRenderedComponent<PersonHome> page, int size)
    {
        var numeric = Numeric(page);
        Task? pending = null;
        await numeric.InvokeAsync(() => { pending = numeric.Instance.ValueChanged.InvokeAsync(size); });
        return pending!;
    }

    private static async Task ToggleSort(IRenderedComponent<PersonHome> page, string column)
    {
        var grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort(column));
    }

    private static ScriptEntry Delayed(ScriptEntry response, TaskCompletionSource started, TaskCompletionSource release) => new()
    {
        ReaderFactory = response.ReaderFactory,
        Started = started,
        Release = release,
        IgnoreCancellation = true
    };

    private static ScriptEntry Page(int total, IEnumerable<int> ids) => PersonSearchR4PageSearch.Page(total,
        ids.Select(id => (id, $"Лицо {id:D3}")).ToArray());

    private sealed class ReleaseGuard(TaskCompletionSource release) : IDisposable
    {
        public void Dispose() => release.TrySetResult();
    }
}
