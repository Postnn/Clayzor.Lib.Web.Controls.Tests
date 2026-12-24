using System.Data;
using System.Text.RegularExpressions;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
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
using MudBlazor.Services;
using Xunit;
using PersonHome = Kesco.App.Web.Persons.Components.Pages.Home;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессии повторного ревью Persons/Search R2.</summary>
public sealed class PersonSearchR2Tests
{
    private const string RequestId = "0123456789abcdef0123456789abcdef";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Во время чтения Б выбор строки А закрыт в DOM и в обработчике.</summary>
    [Fact]
    public async Task SelectionIsBlockedWhileReplacementReadIsPending()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var replacement = SearchPage(1, (8, "Новая строка", null));
        var delayed = new ScriptEntry
        {
            ReaderFactory = replacement.ReaderFactory,
            Started = started,
            Release = release,
            IgnoreCancellation = true
        };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&execute=1",
            out var page, out var persons, out _, 30, false, 1,
            SearchPage(1, (7, "Прежняя строка", null)), delayed, new ScriptEntry { Scalar = 1 });
        page.WaitForAssertion(() => Assert.Contains("Прежняя строка", page.Markup));
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Б"));
        page.Find("button[aria-label='поиск']").Click();
        await started.Task.WaitAsync(Wait);
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        var disabled = button.Instance.Disabled;
        Task? returning = null;
        await button.InvokeAsync(() => { returning = button.Instance.OnClick.InvokeAsync(); });
        release.SetResult();
        await returning!.WaitAsync(Wait);

        Assert.True(disabled);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(2, persons.CommandLog.Count);
    }

    /// <summary>После отмены Б новый явный выбор А проверяется по фильтру А.</summary>
    [Fact]
    public async Task CanceledReplacementAllowsNewExplicitSelectionWithAcceptedFilter()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = new ScriptEntry
        {
            ReaderFactory = SearchPage(1, (8, "Новая строка", null)).ReaderFactory,
            Started = started,
            Release = release,
            IgnoreCancellation = true
        };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=А&execute=1",
            out var page, out var persons, out _, 30, false, 1,
            SearchPage(1, (7, "Прежняя строка", null)), delayed, new ScriptEntry { Scalar = 1 });
        page.WaitForAssertion(() => Assert.Contains("Прежняя строка", page.Markup));
        var filters = page.FindComponent<PersonSearchFilters>();
        var checkbox = filters.FindComponents<ClayCheckbox>().Single(item => item.Instance.Label == "Показывать только");
        await checkbox.InvokeAsync(() => checkbox.Find("div").Click());
        page.Find("button[aria-label='поиск']").Click();
        await started.Task.WaitAsync(Wait);
        await checkbox.InvokeAsync(() => checkbox.Find("div").Click());
        release.SetResult();
        page.WaitForAssertion(() => Assert.Contains("Поиск отменён", page.Markup));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());

        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(7, persons.ParameterLog[^1]["PersonType"]);
        Assert.Equal("А", persons.ParameterLog[^1]["Search"]);
    }

    /// <summary>Отменённая смена размера не записывает значение в новый CLID.</summary>
    [Fact]
    public async Task PageSizeChangeCannotWriteToReplacementClid()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = new ScriptEntry
        {
            ReaderFactory = SearchPage(45, Rows(1, 10)).ReaderFactory,
            Started = started,
            Release = release,
            IgnoreCancellation = true
        };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSizes(
            "http://localhost/Persons/Search?execute=1&clid=20", out var page, out _, out var users,
            [30, 15], false, SearchPage(45, Rows(1, 30)), delayed);
        page.WaitForAssertion(() => Assert.Equal(30, page.FindAll("#persons-search-grid tbody tr").Count));
        var numeric = page.FindComponent<MudNumericField<int>>();
        Task? changing = null;
        await numeric.InvokeAsync(() => { changing = numeric.Instance.ValueChanged.InvokeAsync(10); });
        await started.Task.WaitAsync(Wait);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Persons/Search?clid=21"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        page.WaitForAssertion(() => Assert.False((bool)typeof(PersonHome).GetField("_initialLoading",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!));
        release.SetResult();
        await changing!.WaitAsync(Wait);

        Assert.DoesNotContain(users.ParameterLog, parameters => parameters.ContainsKey("Name") &&
            Equals(parameters["Name"], "PersonPageSize"));
        Assert.Equal(15, page.FindComponent<PersonSearchFilters>().Instance.Search.PageSize);
    }

    /// <summary>Отмена нового поиска восстанавливает страницу 3 и следующий SQL-диапазон.</summary>
    [Fact]
    public async Task CanceledSearchRestoresAcceptedPageOnRenderedGrid()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = new ScriptEntry
        {
            ReaderFactory = SearchPage(95, Rows(1, 30)).ReaderFactory,
            Started = started,
            Release = release,
            IgnoreCancellation = true
        };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out var persons, out _, 30, false, 1,
            SearchPage(95, Rows(1, 30)), SearchPage(95, Rows(31, 30)), SearchPage(95, Rows(61, 30)), delayed,
            SearchPage(95, Rows(91, 5)));
        page.WaitForAssertion(() => Assert.Equal(30, page.FindAll("#persons-search-grid tbody tr").Count));
        await NextPage(page);
        await NextPage(page);
        page.WaitForAssertion(() => Assert.Equal(61, FirstRowId(page)));
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Б"));
        page.Find("button[aria-label='поиск']").Click();
        await started.Task.WaitAsync(Wait);
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("В"));
        release.SetResult();
        page.WaitForAssertion(() => Assert.Contains("Поиск отменён", page.Markup));

        Assert.Equal(3, page.FindComponent<ClayGrid<PersonSearchRow>>().Instance.PageNumber);
        Assert.Equal(30, page.FindComponent<MudNumericField<int>>().Instance.Value);
        Assert.Equal(61, FirstRowId(page));
        await NextPage(page);
        Assert.Equal(91, FirstRowId(page));
        Assert.Equal(91, persons.ParameterLog[^1]["__start"]);
        Assert.Equal(120, persons.ParameterLog[^1]["__end"]);
    }

    /// <summary>Отмена смены размера восстанавливает принятый размер без ежерезультатного пересоздания грида.</summary>
    [Fact]
    public async Task CanceledPageSizeRestoresAcceptedNumericValue()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = new ScriptEntry
        {
            ReaderFactory = SearchPage(45, Rows(1, 20)).ReaderFactory,
            Started = started,
            Release = release,
            IgnoreCancellation = true
        };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out _, out _, 30, false, 1,
            SearchPage(45, Rows(1, 30)), delayed);
        page.WaitForAssertion(() => Assert.Equal(30, page.FindAll("#persons-search-grid tbody tr").Count));
        var numeric = page.FindComponent<MudNumericField<int>>();
        Task? changing = null;
        await numeric.InvokeAsync(() => { changing = numeric.Instance.ValueChanged.InvokeAsync(20); });
        await started.Task.WaitAsync(Wait);
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Отмена"));
        release.SetResult();
        await changing!.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Contains("Поиск отменён", page.Markup));

        Assert.Equal(30, page.FindComponent<MudNumericField<int>>().Instance.Value);
        Assert.Equal(30, page.FindComponent<PersonSearchFilters>().Instance.Search.PageSize);
    }

    /// <summary>Ошибка 207 поиска регистрируется один раз с фактическим SQL и параметрами.</summary>
    [Fact]
    public async Task SearchSqlErrorReachesRenderedErrorBarWithContext()
    {
        var error = SqlExceptionFactory.Create(207, "invalid column");
        var connection = new ScriptedConnection(new([Script.Error(error)]), false);
        var errors = new ClayErrorService();
        using var db = new DbManager("Server=fixture", errors, () => connection);
        await using var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(errors);
        var bar = ctx.Render<ClayErrorBar>();
        var changed = 0;
        errors.OnChanged += () => changed++;
        await Assert.ThrowsAsync<SqlException>(() => PersonSearchData.SearchAsync(db,
            new PersonSearchQuery { Search = "А" }, new PersonSearchPageRequest(2, 30, PersonSearchSortField.Nickname, false)));

        bar.WaitForAssertion(() => Assert.True(errors.HasError));
        Assert.Equal(1, changed);
        Assert.Contains("EXEC_PersonSearchPage", typeof(SQLQueries).GetField("EXEC_PersonSearchPage")!.Name);
        Assert.Contains("КодЛица", Assert.Single(errors.CommandTexts));
        Assert.Contains(errors.Parameters, parameter => parameter.Name == "__start" && Equals(parameter.Value, 31));
        errors.ShowDebug = true;
        bar.Render();
        Assert.Contains("dbo.sp_Лица_Поиск", bar.Markup);
        Assert.Contains("__start", bar.Markup);
    }

    /// <summary>Ошибка 547 сохранения размера получает SQL и параметры без второй регистрации.</summary>
    [Fact]
    public async Task PageSizeSqlErrorReachesRenderedErrorBarWithContext()
    {
        var error = SqlExceptionFactory.Create(547, "preference rejected");
        var connection = new ScriptedConnection(new([Script.Error(error)]), false);
        var errors = new ClayErrorService();
        using var db = new DbManager("Server=fixture", errors, () => connection);
        await using var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(errors);
        var bar = ctx.Render<ClayErrorBar>();
        var changed = 0;
        errors.OnChanged += () => changed++;
        var original = PersonEditorPreferences.Default;
        var result = await PersonSettingsData.SaveAsync(db, 20, original, original with { PageSize = 10 });

        Assert.False(result.Success);
        bar.WaitForAssertion(() => Assert.True(errors.HasError));
        Assert.Equal(1, changed);
        Assert.Contains("Настройки", Assert.Single(errors.CommandTexts));
        Assert.Contains(errors.Parameters, parameter => parameter.Name == "Clid" && Equals(parameter.Value, 20));
        Assert.Contains(errors.Parameters, parameter => parameter.Name == "Value" && Equals(parameter.Value, "10"));
        errors.ShowDebug = true;
        bar.Render();
        Assert.Contains("PersonPageSize", bar.Markup);
    }

    /// <summary>Focusin на вложенной ссылке запускает загрузку без наведения и прямого вызова LoadAsync.</summary>
    [Fact]
    public async Task EmployeeHintFocusOnNestedLinkLoadsWithoutHover()
    {
        var users = new ScriptedConnection(new([
            Script.Rows(Script.Row(("Id", 4), ("Name", "Сотрудник 4")))]), false);
        using var usersDb = new DbManager("Server=users", null, () => users);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        var hint = ctx.Render<EmployeeInfoHint>(builder =>
        {
            builder.Add(x => x.EmployeeId, 4);
            builder.Add(x => x.ChildContent, (RenderFragment)(child => child.AddMarkupContent(0,
                "<a href='/employee/4'>Сотрудник 4</a>")));
        });
        await hint.Find("a").TriggerEventAsync("onfocusin", new FocusEventArgs());

        hint.WaitForAssertion(() => Assert.Equal(4, CurrentEmployee(hint)?.Id));
        Assert.Equal("Сотрудник 4", CurrentEmployee(hint)?.Name);
        Assert.Single(users.CommandLog);
    }

    /// <summary>Оба SQL-пакета используют независимый перечень 23 аргументов и одну процедуру.</summary>
    [Fact]
    public void SearchSqlBatchesMatchIndependent23ParameterContract()
    {
        var expected = new[]
        {
            "Search", "PersonWhereSearch", "PersonHowSearch", "PersonType", "PersonBProject", "PersonSubBProject",
            "PersonAllBProject", "PersonCheck", "PersonOPForma", "PersonThemes", "PersonUsers", "PersonSubThemes",
            "PersonArea", "PersonTUnion", "PersonLink", "PersonLinkType", "PersonLinkValidAt", "PersonSignType",
            "PersonValidAt", "PersonForSend", "PersonAdvSearch", "PersonSelectTop", "PersonEmployee"
        };
        foreach (var sql in new[] { SQLQueries.EXEC_PersonSearchPage, SQLQueries.EXEC_PersonSearchCanSelect })
        {
            Assert.Equal(1, Regex.Matches(sql, @"\bEXEC\s+dbo\.sp_Лица_Поиск\b", RegexOptions.IgnoreCase).Count);
            foreach (var name in expected)
                Assert.Equal(1, Regex.Matches(sql, $@"@{name}\s*=\s*@{name}(?!\w)").Count);
            Assert.Equal(23, Regex.Matches(sql, @"@(\w+)\s*=\s*@\1").Count);
            Assert.Contains("КодЛица int NOT NULL", sql);
            Assert.Contains("Кличка nvarchar(1000) NULL", sql);
            Assert.Contains("ИНН nvarchar(50) NULL", sql);
        }
        var parameters = new PersonSearchQuery
        {
            Search = "А", WhereSearch = 7, HowSearch = 2, PersonType = 7, PersonCheck = 3,
            BusinessProject = 20, SubBusinessProject = true, AllBusinessProject = 0, LegalForm = 0,
            Themes = [], ResponsibleEmployees = [], Area = 0, CustomsUnion = 0, Link = 7, LinkType = 21,
            ValidAt = new DateTime(2026, 1, 15), ForSend = 0, AdvancedSearch = 1, Employee = -2
        }.ToParameters();
        Assert.Equal(23, parameters.ParameterNames.Count());
        Assert.All(expected, name => Assert.Contains(name, parameters.ParameterNames));
        Assert.Equal(" ", parameters.Get<string>("PersonThemes"));
        Assert.Equal(" ", parameters.Get<string>("PersonUsers"));
        Assert.Null(parameters.Get<object>("PersonLinkValidAt"));
        Assert.Null(parameters.Get<object>("PersonSignType"));
        Assert.Null(parameters.Get<object>("PersonSelectTop"));
        Assert.Contains("EXISTS", SQLQueries.EXEC_PersonSearchCanSelect);
        Assert.DoesNotContain("__start", SQLQueries.EXEC_PersonSearchCanSelect);
        Assert.DoesNotContain("PersonId", SQLQueries.EXEC_PersonSearchPage);
    }

    /// <summary>Задержанный MVC/Legacy выбор не использует новый callback после смены адреса.</summary>
    [Theory]
    [InlineData("mvc=1&control=old&callbackKey=oldKey&callbackUrl=DialogResult.ashx")]
    [InlineData("callbackKey=oldKey&callbackUrl=DialogResult.ashx%3Fcontrol%3Dold")]
    public async Task DelayedMvcOrLegacySelectionCannotUseReplacementCallback(string mode)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var check = new ScriptEntry { Scalar = 1, Started = started, Release = release, IgnoreCancellation = true };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&{mode}&Search=А&clid=20",
            out var page, out _, out _, 30, false, 2, SearchPage(1, (7, "Старая строка", null)), check);
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(true);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        Task? returning = null;
        await button.InvokeAsync(() => { returning = button.Instance.OnClick.InvokeAsync(); });
        await started.Task.WaitAsync(Wait);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo(
            "http://localhost/Persons/Search.aspx?return=1&mvc=1&control=new&callbackKey=newKey&callbackUrl=DialogResult.ashx&clid=21"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        release.SetResult();
        await returning!.WaitAsync(Wait);

        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>R2.1: присутствующий пустой callbackKey в callbackUrl запрещает возврат из Search.</summary>
    [Fact]
    public async Task R21EmptyCallbackKeyStopsSearchSelection()
    {
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search.aspx?return=1&control=p&callbackUrl=DialogResult.ashx%3FcallbackKey%3D&Search=А",
            out var page, out _, out _, 30, false, 1, SearchPage(1, (7, "Строка", null)));
        page.WaitForAssertion(() => Assert.Contains("Строка", page.Markup));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Начатый возврат А отклоняется сразу при запуске чтения Б.</summary>
    [Fact]
    public async Task StartedSelectionCannotDeliverAfterReplacementStarts()
    {
        var checkStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(releaseCheck);
        var check = new ScriptEntry { Scalar = 1, Started = checkStarted, Release = releaseCheck, IgnoreCancellation = true };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&execute=1",
            out var page, out _, out _, 30, false, 1,
            SearchPage(1, (7, "Строка А", null)), check, SearchPage(1, (8, "Строка Б", null)));
        page.WaitForAssertion(() => Assert.Contains("Строка А", page.Markup));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        Task? returning = null;
        await button.InvokeAsync(() => { returning = button.Instance.OnClick.InvokeAsync(); });
        await checkStarted.Task.WaitAsync(Wait);
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Б"));
        var session = page.FindComponent<PersonSearchFilters>().Instance.Search;
        var db = ctx.Services.GetRequiredService<DbManager>();
        var replacement = session.EnterAsync((query, request, token) => PersonSearchData.SearchAsync(db, query, request, token), 30);
        releaseCheck.SetResult();
        await returning!.WaitAsync(Wait);
        await replacement.WaitAsync(Wait);
        page.Render();
        page.WaitForAssertion(() => Assert.Contains("Строка Б", page.Markup));

        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.False((bool)typeof(PersonHome).GetField("_returning",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!);
    }

    /// <summary>Быстрые изменения 30→20→10 сохраняют только принятое значение 10.</summary>
    [Fact]
    public async Task QuickPageSizeChangesSaveOnlyLatestAcceptedValue()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = new ScriptEntry
        {
            ReaderFactory = SearchPage(45, Rows(1, 20)).ReaderFactory,
            Started = started,
            Release = release,
            IgnoreCancellation = true
        };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1&clid=20", out var page, out _, out var users,
            30, false, 1, SearchPage(45, Rows(1, 30)), delayed, SearchPage(45, Rows(1, 10)));
        page.WaitForAssertion(() => Assert.Equal(30, page.FindAll("#persons-search-grid tbody tr").Count));
        var numeric = page.FindComponent<MudNumericField<int>>();
        Task? first = null;
        await numeric.InvokeAsync(() => { first = numeric.Instance.ValueChanged.InvokeAsync(20); });
        await started.Task.WaitAsync(Wait);
        Task? second = null;
        await numeric.InvokeAsync(() => { second = numeric.Instance.ValueChanged.InvokeAsync(10); });
        release.SetResult();
        await first!.WaitAsync(Wait);
        await second!.WaitAsync(Wait);

        var saved = Assert.Single(users.ParameterLog.Where(parameters => parameters.ContainsKey("Name")));
        Assert.Equal(20, saved["Clid"]);
        Assert.Equal("PersonPageSize", saved["Name"]);
        Assert.Equal("10", saved["Value"]);
    }

    /// <summary>Отмена сортировки восстанавливает принятое состояние; видимый _sortState остаётся границей общего API.</summary>
    [Fact]
    public async Task CanceledSortRestoresAcceptedSessionAndLeavesGridApiBoundary()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var delayed = new ScriptEntry
        {
            ReaderFactory = SearchPage(45, Rows(1, 30)).ReaderFactory,
            Started = started,
            Release = release,
            IgnoreCancellation = true
        };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1", out var page, out _, out _, 30, false, 1,
            SearchPage(45, Rows(1, 30)), SearchPage(45, Rows(1, 30)), delayed);
        page.WaitForAssertion(() => Assert.Equal(30, page.FindAll("#persons-search-grid tbody tr").Count));
        var grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        await grid.InvokeAsync(() => grid.Instance.ToggleSort("INN"));
        grid = page.FindComponent<ClayGrid<PersonSearchRow>>();
        Task? sorting = null;
        await grid.InvokeAsync(() => { sorting = grid.Instance.ToggleSort("Nickname"); });
        await started.Task.WaitAsync(Wait);
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Отмена"));
        release.SetResult();
        await sorting!.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Contains("Поиск отменён", page.Markup));

        Assert.Equal(PersonSearchSortField.Inn, page.FindComponent<PersonSearchFilters>().Instance.Search.SortField);
        Assert.Equal(30, page.FindComponent<MudNumericField<int>>().Instance.Value);
    }

    /// <summary>Ошибка проверки ID получает контекст, запрещает доставку и допускает повтор.</summary>
    [Fact]
    public async Task SelectionSqlErrorHasContextAndAllowsRetry()
    {
        var error = SqlExceptionFactory.Create(207, "selection rejected");
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={RequestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=А",
            out var page, out _, out _, 30, false, 1,
            SearchPage(1, (7, "Тест", null)), Script.Error(error), new ScriptEntry { Scalar = 1 });
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        var errors = ctx.Services.GetRequiredService<ClayErrorService>();
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.True(errors.HasError);
        Assert.Contains("dbo.sp_Лица_Поиск", Assert.Single(errors.CommandTexts));
        Assert.Contains(errors.Parameters, parameter => parameter.Name == "PersonId" && Equals(parameter.Value, 7));
        Assert.False((bool)typeof(PersonHome).GetField("_returning",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!);

        button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());
        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Focus после ошибки повторяет чтение, а hover после успеха не дублирует его.</summary>
    [Fact]
    public async Task EmployeeHintFocusRetriesWithoutDuplicateRead()
    {
        var users = new ScriptedConnection(new([
            Script.Error(SqlExceptionFactory.Create(207, "temporary")),
            Script.Rows(Script.Row(("Id", 4), ("Name", "Сотрудник 4")))]), false);
        using var usersDb = new DbManager("Server=users", null, () => users);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        var hint = ctx.Render<EmployeeInfoHint>(builder =>
        {
            builder.Add(x => x.EmployeeId, 4);
            builder.Add(x => x.ChildContent, (RenderFragment)(child => child.AddMarkupContent(0,
                "<a href='/employee/4'>Сотрудник 4</a>")));
        });
        await hint.Find("a").TriggerEventAsync("onfocusin", new FocusEventArgs());
        await hint.Find("a").TriggerEventAsync("onfocusin", new FocusEventArgs());
        hint.WaitForAssertion(() => Assert.Equal(4, CurrentEmployee(hint)?.Id));
        await hint.Find("span").MouseEnterAsync();
        Assert.Equal(2, users.CommandLog.Count);
    }

    /// <summary>Поздняя SQL-ошибка отменённого чтения не перезаписывает глобальный баннер.</summary>
    [Fact]
    public async Task CanceledLateSearchSqlErrorDoesNotReplaceGlobalError()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var error = SqlExceptionFactory.Create(207, "late error");
        var connection = new ScriptedConnection(new([new ScriptEntry
        {
            Exception = error,
            Started = started,
            Release = release,
            IgnoreCancellation = true
        }]), false);
        var errors = new ClayErrorService();
        using var db = new DbManager("Server=fixture", errors, () => connection);
        using var cancellation = new CancellationTokenSource();
        var reading = PersonSearchData.SearchAsync(db, new PersonSearchQuery(),
            new PersonSearchPageRequest(1, 30, PersonSearchSortField.Nickname, false), cancellation.Token);
        await started.Task.WaitAsync(Wait);
        cancellation.Cancel();
        release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading).WaitAsync(Wait);
        Assert.False(errors.HasError);
        Assert.Empty(errors.CommandTexts);
    }

    private static async Task NextPage(IRenderedComponent<PersonHome> page)
    {
        var next = page.FindComponents<MudIconButton>().Single(button => button.Instance.Icon == Icons.Material.Filled.NavigateNext);
        await next.InvokeAsync(() => next.Find("button").Click());
    }

    private static int FirstRowId(IRenderedComponent<PersonHome> page)
    {
        var name = page.Find("#persons-search-grid tbody tr a").TextContent.Trim();
        return int.Parse(name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1]);
    }

    private static (int Id, string Name, string? Inn)[] Rows(int from, int count) =>
        Enumerable.Range(from, count).Select(id => (id, $"Лицо {id}", (string?)null)).ToArray();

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

    private static EmployeeSearchName? CurrentEmployee(IRenderedComponent<EmployeeInfoHint> hint) =>
        typeof(EmployeeInfoHint).GetField("_employee", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(hint.Instance) as EmployeeSearchName;

    private sealed class ReleaseGuard(TaskCompletionSource release) : IDisposable
    {
        public void Dispose() => release.TrySetResult();
    }
}
