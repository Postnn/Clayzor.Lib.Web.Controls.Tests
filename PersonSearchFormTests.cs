using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Employees;
using Clayzor.Lib.Web.DBSelect.Persons;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using System.Text.Json;
using System.Data.Common;
using PersonHome = Kesco.App.Web.Persons.Components.Pages.Home;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет форму поиска, поколения запросов и фактические параметры процедуры.</summary>
public class PersonSearchFormTests
{
    private static PersonSearchDataResult Result(params int[] ids) => new(
        ids.Select(id => new PersonSearchRow { Id = id, Name = $"Лицо {id}", Inn = id.ToString() }).ToArray(), ids.Length);

    /// <summary>Первый вход не читает каталог, а execute и текст запускают одно чтение.</summary>
    [Fact]
    public async Task InitialReadRequiresExecuteOrText()
    {
        using var session = new PersonSearchSession();
        var calls = 0;
        Task<PersonSearchDataResult> Read(PersonSearchQuery query, PersonSearchPageRequest request, CancellationToken token)
        {
            calls++;
            return Task.FromResult(Result());
        }
        await session.InitializeAsync(Read, 30, false);
        Assert.Equal(0, calls);
        Assert.False(session.HasQuery);

        session.EditSearch("А");
        await session.InitializeAsync(Read, 30, false);
        Assert.Equal(1, calls);

        using var explicitSearch = new PersonSearchSession();
        await explicitSearch.InitializeAsync(Read, 30, true);
        Assert.Equal(2, calls);
        Assert.True(explicitSearch.HasQuery);
    }

    /// <summary>Поздний ответ А не заменяет Б, а Enter выполняет ровно одну команду.</summary>
    [Fact]
    public async Task LatestGenerationWinsAndEnterIsSingleCommand()
    {
        using var session = new PersonSearchSession();
        var first = new TaskCompletionSource<PersonSearchDataResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        Task<PersonSearchDataResult> Read(PersonSearchQuery query, PersonSearchPageRequest request, CancellationToken token)
        {
            calls++;
            return query.Search == "А" ? first.Task : Task.FromResult(Result(2));
        }
        session.EditSearch("А");
        var pending = session.EnterAsync(Read, 30);
        session.EditSearch("Б");
        await session.EnterAsync(Read, 30);
        first.SetResult(Result(1));
        await pending;

        Assert.Equal(2, calls);
        Assert.Equal(2, Assert.Single(session.Rows).Id);
        Assert.False(session.Loading);

        await session.EnterAsync(Read, 30);
        Assert.Equal(3, calls);
    }

    /// <summary>ClayGrid передаёт номер страницы, размер и направление сортировки в следующее чтение.</summary>
    [Fact]
    public async Task GridQueryChangesPageAndSort()
    {
        using var session = new PersonSearchSession();
        session.EditSearch("А");
        await session.EnterAsync((_, _, _) => Task.FromResult(Result(1, 2)), 40);
        PersonSearchPageRequest? captured = null;
        await session.ChangePageAsync((_, request, _) =>
        {
            captured = request;
            return Task.FromResult(Result(3, 4) with { TotalCount = 60 });
        }, new ClayDataQuery
        {
            PageNumber = 3, PageSize = 20,
            SortColumns = [new SortColumn("INN", false), new SortColumn("Nickname, ID", false)]
        });

        Assert.Equal(new PersonSearchPageRequest(3, 20, PersonSearchSortField.Inn, false,
            PersonSearchSortField.Nickname, false), captured);
        Assert.Equal(3, session.PageNumber);
        Assert.Equal(20, session.PageSize);
        Assert.Equal([3, 4], session.Rows.Select(row => row.Id));

        await session.ChangePageAsync((_, request, _) =>
        {
            captured = request;
            return Task.FromResult(Result(2, 1));
        }, new ClayDataQuery { PageNumber = 1, PageSize = 20, SortColumns = [new SortColumn("Nickname, ID", true)] });
        Assert.Equal(new PersonSearchPageRequest(1, 20, PersonSearchSortField.Nickname, true), captured);
        Assert.Null(session.SecondarySortField);
        Assert.Equal([2, 1], session.Rows.Select(row => row.Id));
    }

    /// <summary>Повтор неизменного текста при потере фокуса не отменяет выполняющийся поиск.</summary>
    [Fact]
    public async Task UnchangedBlurTextDoesNotCancelPendingSearch()
    {
        using var session = new PersonSearchSession();
        var pendingResult = new TaskCompletionSource<PersonSearchDataResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        session.EditSearch("А");
        var pending = session.EnterAsync((_, _, _) =>
        {
            calls++;
            return pendingResult.Task;
        }, 30);
        session.EditSearch("А");
        pendingResult.SetResult(Result(7));
        await pending;

        Assert.Equal(1, calls);
        Assert.Equal(7, Assert.Single(session.Rows).Id);
        Assert.False(session.Failed);
    }

    /// <summary>Поздняя SQL-ошибка А после успешного Б или Dispose не выходит из старой задачи и не меняет Б.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaleSqlFailureDoesNotEscapeAfterNewResultOrDispose(bool dispose)
    {
        using var session = new PersonSearchSession();
        var first = new TaskCompletionSource<PersonSearchDataResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<PersonSearchDataResult> Read(PersonSearchQuery query, PersonSearchPageRequest request, CancellationToken token) =>
            query.Search == "А" ? first.Task : Task.FromResult(Result(2));
        session.EditSearch("А");
        var pending = session.EnterAsync(Read, 30);
        session.EditSearch("Б");
        await session.EnterAsync(Read, 30);
        if (dispose) session.Dispose();
        first.SetException(SqlExceptionFactory.Create(207, "stale"));
        await pending;

        Assert.Equal(2, Assert.Single(session.Rows).Id);
        Assert.False(session.Failed);
        Assert.False(session.Loading);
    }

    /// <summary>SQL-отказ не подменяется нулём строк, а следующий пустой результат является нормальным.</summary>
    [Fact]
    public async Task SqlFailureAndEmptyResultAreDistinct()
    {
        using var session = new PersonSearchSession();
        var error = SqlExceptionFactory.Create(207, "search rejected");
        await session.SearchAsync((_, _, _) => throw error, 30);
        Assert.True(session.HasQuery);
        Assert.True(session.Failed);
        Assert.False(session.Loading);
        Assert.Empty(session.Rows);
        session.ResetEditable();
        Assert.True(session.Failed);

        await session.SearchAsync((_, _, _) => Task.FromResult(Result()), 30);
        Assert.False(session.Failed);
        Assert.Empty(session.Rows);
    }

    /// <summary>Сброс сохраняет выдачу и навязанные ограничения, очищая редактируемые значения.</summary>
    [Fact]
    public async Task ResetPreservesRowsAndForcedConstraints()
    {
        using var session = new PersonSearchSession();
        session.Initialize(new PersonSearchQuery
        {
            Search = "А", WhereSearch = 4, WhereSearchLocked = true, HowSearch = 2,
            BusinessProject = 20, ProjectLocked = true, PersonType = 7, PersonCheck = 3
        });
        await session.SearchAsync((_, _, _) => Task.FromResult(Result(7)), 30);
        session.ResetEditable();

        Assert.Equal(7, Assert.Single(session.Rows).Id);
        Assert.Equal(4, session.Query.WhereSearch);
        Assert.Equal(20, session.Query.BusinessProject);
        Assert.Equal(1, session.Query.HowSearch);
        Assert.Null(session.Query.Search);
        Assert.Null(session.Query.PersonType);
        Assert.Null(session.Query.PersonCheck);
    }

    /// <summary>URL восстанавливает маски, списки, дату и признак execute, сброс не отменяет блокировки.</summary>
    [Fact]
    public void RequestRoundTripPreservesExternalRestrictions()
    {
        var request = PersonSearchRequest.Parse(new Uri(
            "http://localhost/Persons/Search.aspx?execute=1&Search=%D0%90&PersonWhereSearch=4&PersonHowSearch=2" +
            "&PersonBProject=20&PersonAllBProject=0&PersonThemes=%20&PersonUsers=4%2C8&PersonValidAt=15.01.2026"));
        Assert.True(request.Execute);
        Assert.Equal(4, request.Query.WhereSearch);
        Assert.True(request.Query.WhereSearchLocked);
        Assert.True(request.Query.ProjectLocked);
        Assert.Equal(0, request.Query.AllBusinessProject);
        Assert.Empty(request.Query.Themes!);
        Assert.Equal([4, 8], request.Query.ResponsibleEmployees);
        Assert.Equal(new DateTime(2026, 1, 15), request.Query.ValidAt);
        var parameters = request.Query.ToParameters(31);
        Assert.Equal(" ", parameters.Get<string>("PersonThemes"));
        Assert.Equal("4,8", parameters.Get<string>("PersonUsers"));
        Assert.Equal(31, parameters.Get<int>("PersonSelectTop"));

        var withDefaults = request.WithDefaults(new PersonSearchQuery
        {
            PersonType = 2, PersonCheck = 1, Area = 12, BusinessProject = 30, ResponsibleEmployees = [9]
        });
        Assert.Equal(2, withDefaults.Query.PersonType);
        Assert.Equal(1, withDefaults.Query.PersonCheck);
        Assert.Equal(12, withDefaults.Query.Area);
        Assert.Equal(20, withDefaults.Query.BusinessProject);
        Assert.Equal([4, 8], withDefaults.Query.ResponsibleEmployees);

        var reset = request.Query.ResetEditable();
        Assert.Equal(4, reset.WhereSearch);
        Assert.Equal(20, reset.BusinessProject);
        Assert.Equal(0, reset.AllBusinessProject);
        Assert.Equal("А", reset.Search);
    }

    /// <summary>Процедура снимает ограничение, возвращает общий счётчик и страницу с устойчивой сортировкой.</summary>
    [Fact]
    public async Task DataUsesSqlPaginationAndStableSecondaryKey()
    {
        DapperColumnMapper.Initialize();
        var connection = new ScriptedConnection(new([
            SearchPage(3, (3, "Один", null), (7, "Один", "7"))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var result = await PersonSearchData.SearchAsync(db, new PersonSearchQuery { Search = "Один" },
            new PersonSearchPageRequest(1, 2, PersonSearchSortField.Nickname, false));

        Assert.Equal([3, 7], result.Rows.Select(row => row.Id));
        Assert.Null(result.Rows[0].Inn);
        Assert.Equal(3, result.TotalCount);
        Assert.Single(connection.CommandLog);
        Assert.Contains("dbo.sp_Лица_Поиск", connection.CommandLog[0]);
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY Кличка ASC, КодЛица ASC)", connection.CommandLog[0]);
        Assert.Equal(1, connection.ParameterLog[0]["__start"]);
        Assert.Equal(2, connection.ParameterLog[0]["__end"]);
        Assert.Same(DBNull.Value, connection.ParameterLog[0]["PersonSelectTop"]);
        Assert.Equal("Один", connection.ParameterLog[0]["Search"]);
    }

    /// <summary>ИНН 1↑ и псевдоним 2↑ дают порядок 2,1 на второй странице без дублирования ID.</summary>
    [Fact]
    public async Task DataUsesBothVisibleSortKeysAndPageBounds()
    {
        DapperColumnMapper.Initialize();
        var connection = new ScriptedConnection(new([
            SearchPage(2, (2, "А", "1"), (1, "Я", "1"))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var result = await PersonSearchData.SearchAsync(db, new PersonSearchQuery(),
            new PersonSearchPageRequest(2, 2, PersonSearchSortField.Inn, false, PersonSearchSortField.Nickname, false));

        Assert.Equal([2, 1], result.Rows.Select(row => row.Id));
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY ИНН ASC, Кличка ASC, КодЛица ASC)", connection.CommandLog[0]);
        Assert.Equal(3, connection.ParameterLog[0]["__start"]);
        Assert.Equal(4, connection.ParameterLog[0]["__end"]);
        Assert.Equal(1, connection.CommandLog[0].Split("КодЛица ASC").Length - 1);
    }

    /// <summary>Проверка выбора выполняет процедуру один раз с тем же фильтром и явным ID.</summary>
    [Fact]
    public async Task SelectionCheckUsesFilterAndOneMaterializedSearch()
    {
        DapperColumnMapper.Initialize();
        var rows = Enumerable.Range(1, 250).Select(id => (id, $"Лицо {id}", (string?)null)).ToArray();
        var first = SearchPage(250, rows.Take(100).ToArray());
        var connection = new ScriptedConnection(new([
            new ScriptEntry { ReaderFactory = first.ReaderFactory, Scalar = 1 },
            SearchPage(250, rows.Skip(100).Take(100).ToArray()),
            SearchPage(250, rows.Skip(200).ToArray())]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var query = new PersonSearchQuery { PersonType = 2 };
        Assert.True(await PersonSearchData.CanSelectAsync(db, query, 250));
        Assert.Single(connection.CommandLog);
        Assert.Contains("dbo.sp_Лица_Поиск", connection.CommandLog[0]);
        Assert.Contains("КодЛица = @PersonId", connection.CommandLog[0]);
        Assert.Equal(2, connection.ParameterLog[0]["PersonType"]);
        Assert.Equal(250, connection.ParameterLog[0]["PersonId"]);
    }

    /// <summary>Отсутствующий, недоступный или отфильтрованный ID отклоняется одной командой.</summary>
    [Fact]
    public async Task SelectionCheckRejectsMissingOrRestrictedIdWithOneCommand()
    {
        DapperColumnMapper.Initialize();
        var empty = SearchPage(0);
        var connection = new ScriptedConnection(new([
            new ScriptEntry { ReaderFactory = empty.ReaderFactory, Scalar = 0 }]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var query = new PersonSearchQuery { PersonType = 2, ResponsibleEmployees = [4] };
        Assert.False(await PersonSearchData.CanSelectAsync(db, query, 8));
        Assert.Single(connection.CommandLog);
        Assert.Equal(2, connection.ParameterLog[0]["PersonType"]);
        Assert.Equal("4", connection.ParameterLog[0]["PersonUsers"]);
        Assert.Equal(8, connection.ParameterLog[0]["PersonId"]);
        Assert.False(await PersonSearchData.CanSelectAsync(db, query, 0));
        Assert.Single(connection.CommandLog);
    }

    /// <summary>Обязательное чтение пробрасывает SQL-ошибку в ClayErrorService.</summary>
    [Fact]
    public async Task DataDoesNotTurnSqlFailureIntoEmptyPage()
    {
        var expected = SqlExceptionFactory.Create(207, "fixture search failure");
        var connection = new ScriptedConnection(new([Script.Error(expected)]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var actual = await Assert.ThrowsAsync<SqlException>(() =>
            PersonSearchData.SearchAsync(db, new PersonSearchQuery { Search = "А" },
                new PersonSearchPageRequest(1, 30, PersonSearchSortField.Nickname, false)));
        Assert.Same(expected, actual);
    }

    /// <summary>Обычная ссылка открывает верное досье и не завершает выбор.</summary>
    [Fact]
    public async Task BrowseOpensDossierWithoutReturningSelection()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?Search=Тест&clid=20", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        page.Find("#persons-search-grid tbody a").Click();

        var call = Assert.Single(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.Equal("http://localhost/Dossier.aspx?id=7&clid=20", call.Arguments[0]);
        Assert.Equal("persons-dossier-7", call.Arguments[1]);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.DoesNotContain("Выбрать", page.Markup);
    }

    /// <summary>Команда возврата передаёт только явно выбранный ID и не открывает досье.</summary>
    [Fact]
    public async Task PickerReturnsExplicitRowWithoutOpeningDossier()
    {
        const string requestId = "0123456789abcdef0123456789abcdef";
        await using var ctx = RenderPage(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=Тест",
            out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        page.Find("#persons-search-grid button[aria-label='Выбрать']").Click();

        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(requestId, call.Arguments[0]);
        Assert.Equal(7, call.Arguments[1]);
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
    }

    /// <summary>items возвращает один объект с числовым value и подписью после свежей проверки исходного фильтра.</summary>
    [Fact]
    public async Task PickerItemsReturnsSingleObjectAfterFreshFilterCheck()
    {
        const string requestId = "0123456789abcdef0123456789abcdef";
        await using var ctx = RenderPage(
            $"http://localhost/Persons/Search.aspx?return=1&returnFormat=items&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=Тест&PersonType=2",
            out var page, out var persons);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        page.Find("#persons-search-grid button[aria-label='Выбрать']").Click();

        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        var json = JsonSerializer.Serialize(call.Arguments[1]);
        using var returned = JsonDocument.Parse(json);
        Assert.Equal(7, returned.RootElement[0].GetProperty("value").GetInt32());
        Assert.Equal("Тест & Ко", returned.RootElement[0].GetProperty("label").GetString());
        Assert.Equal(requestId, call.Arguments[0]);
        Assert.Equal(2, persons.ParameterLog[^1]["PersonType"]);
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
    }

    /// <summary>ID, отсутствующий при свежем чтении фильтра, не отправляется и не открывает досье.</summary>
    [Fact]
    public async Task StalePickerIdIsRejectedWithoutDelivery()
    {
        const string requestId = "0123456789abcdef0123456789abcdef";
        await using var ctx = RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=Тест",
            out var page, out _, out _, 30, false, navigations: 1,
            SearchPage(1, (7, "Прежняя строка", null)), new ScriptEntry
            {
                ReaderFactory = SearchPage(1).ReaderFactory,
                Scalar = 0
            });
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        page.Find("#persons-search-grid button[aria-label='Выбрать']").Click();
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.False((bool)typeof(PersonHome).GetField("_returning",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!);
    }

    /// <summary>Старый вызов без канала показывает причину и не имитирует доставку закрытием.</summary>
    [Fact]
    public async Task LegacyWithoutDeliveryChannelDisablesSelection()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search.aspx?return=1&Search=Тест", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        Assert.True(page.Find("#persons-search-grid button[aria-label='Выбрать']").HasAttribute("disabled"));
        Assert.Contains("не задан канал передачи результата", page.Markup);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
    }

    /// <summary>Дополнительные переключатели формируют маски и списки, сброс очищает их.</summary>
    [Fact]
    public async Task AdditionalFiltersBuildLegacyParameters()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?Search=Тест", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        var filters = page.FindComponent<PersonSearchFilters>();
        foreach (var label in new[] { "Показывать только", "Достоверность лица", "Страна регистрации",
                     "Организационно-правовая форма", "Ответственные сотрудники", "Типы лиц" })
            Assert.Contains(label, filters.Markup);

        filters.FindAll("button").Single(button => button.TextContent.Trim() == "Убрать ограничения на поиск").Click();
        void Toggle(string label) => page.FindComponents<ClayCheckbox>().Single(item => item.Instance.Label == label)
            .Find("div").Click();
        Toggle("Показывать только");
        Toggle("Достоверность лица");
        Toggle("Страна регистрации");
        Toggle("Организационно-правовая форма");
        Toggle("Ответственные сотрудники");
        Toggle("Типы лиц");
        Toggle("организации");

        var query = filters.Instance.Search.Query;
        Assert.Equal(6, query.PersonType);
        Assert.Equal(3, query.PersonCheck);
        Assert.Equal(0, query.Area);
        Assert.Equal(0, query.LegalForm);
        Assert.Empty(query.ResponsibleEmployees!);
        Assert.Empty(query.Themes!);
        var parameters = query.ToParameters();
        Assert.Equal(6, parameters.Get<int>("PersonType"));
        Assert.Equal(3, parameters.Get<int>("PersonCheck"));
        Assert.Equal(" ", parameters.Get<string>("PersonUsers"));
        Assert.Equal(" ", parameters.Get<string>("PersonThemes"));

        filters.Instance.Search.ResetEditable();
        Assert.Null(filters.Instance.Search.Query.PersonType);
        Assert.Null(filters.Instance.Search.Query.PersonCheck);
        Assert.Null(filters.Instance.Search.Query.Area);
        Assert.Null(filters.Instance.Search.Query.LegalForm);
        Assert.Null(filters.Instance.Search.Query.ResponsibleEmployees);
        Assert.Null(filters.Instance.Search.Query.Themes);
        Assert.Single(filters.Instance.Search.Rows);
    }

    /// <summary>Справочники фильтров используют параметризованные запросы и сохраняют вид ОПФ.</summary>
    [Fact]
    public async Task FilterSourcesReadBoundedSetsAndIncorporationKinds()
    {
        static (ScriptedConnection Connection, DbManager Db) Database(params Dictionary<string, object?>[] rows)
        {
            var connection = new ScriptedConnection(new([Script.Rows(rows)]), false);
            return (connection, new DbManager("Server=fixture", null, () => connection));
        }
        var (projectConnection, projectDb) = Database(Script.Row(("Id", 20), ("Name", "Проект")));
        using (projectDb)
        {
            var source = new PersonFilterLookupDataSource(projectDb, PersonFilterLookupKind.BusinessProject);
            var result = await source.SearchAsync(new ClaySelectSearchRequest { SearchText = "Про", Limit = 9 });
            Assert.Equal(20, Assert.Single(result.Items).Id);
            Assert.Equal("Про", projectConnection.ParameterLog[0]["Search"]);
            Assert.Equal(10, projectConnection.ParameterLog[0]["LimitPlusOne"]);
            Assert.Contains("vwБизнесПроекты", projectConnection.CommandLog[0]);
        }
        var (countryConnection, countryDb) = Database(Script.Row(("Id", 2), ("Name", "Страна")));
        using (countryDb)
        {
            var source = new PersonFilterLookupDataSource(countryDb, PersonFilterLookupKind.Country);
            Assert.Equal(2, Assert.Single((await source.SearchAsync(new ClaySelectSearchRequest { Limit = 9 })).Items).Id);
            Assert.Contains("КодТТерритории = 2", countryConnection.CommandLog[0]);
        }
        var (themeConnection, themeDb) = Database(Script.Row(("Id", 7), ("Name", "Тема")));
        using (themeDb)
        {
            var source = new PersonFilterLookupDataSource(themeDb, PersonFilterLookupKind.Theme);
            Assert.Equal(7, Assert.Single(await source.GetByIdsAsync([7])).Id);
            Assert.Equal("7", themeConnection.ParameterLog[0]["Ids"]);
        }
        var (formsConnection, formsDb) = Database(
            Script.Row(("Id", 1), ("Name", "ООО"), ("PersonKind", 1)),
            Script.Row(("Id", 2), ("Name", "ИП"), ("PersonKind", 2)));
        using (formsDb)
        {
            var source = new PersonFilterLookupDataSource(formsDb, PersonFilterLookupKind.IncorporationForm);
            var forms = (await source.GetAllAsync()).ToArray();
            Assert.Equal([1, 2], forms.Select(item => item.PersonKind));
            Assert.Contains("ОргПравФормы", formsConnection.CommandLog[0]);
        }
    }

    /// <summary>Пустой массив осознанно очищает Users/Themes; отмена и неверный/дублированный ответ сохраняют прежние ID.</summary>
    [Fact]
    public async Task ExternalSelectionsDistinguishEmptyCancelAndInvalidResults()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?Search=Тест", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        var filters = page.FindComponent<PersonSearchFilters>();
        filters.Instance.Search.UpdateQuery(query => query with { ResponsibleEmployees = [4], Themes = [7] });

        Assert.Equal(ClaySelectReturnDecision.Accepted, await ApplyFilter(filters, "ApplyEmployeesAsync", "[]"));
        Assert.Equal(ClaySelectReturnDecision.Accepted, await ApplyFilter(filters, "ApplyThemesAsync", "[]"));
        Assert.Empty(filters.Instance.Search.Query.ResponsibleEmployees!);
        Assert.Empty(filters.Instance.Search.Query.Themes!);

        await ApplyFilter(filters, "ApplyEmployeesAsync", "[{\"value\":4,\"label\":\"Сотрудник 4\"},{\"value\":8,\"label\":\"Сотрудник 8\"}]");
        await ApplyFilter(filters, "ApplyThemesAsync", "[{\"value\":7,\"label\":\"Тема 7\"},{\"value\":9,\"label\":\"Тема 9\"}]");
        Assert.Equal([4, 8], filters.Instance.Search.Query.ResponsibleEmployees);
        Assert.Equal([7, 9], filters.Instance.Search.Query.Themes);
        filters.Render();
        Assert.Contains("Сотрудник 8", filters.Markup);
        Assert.Contains("Тема 9", filters.Markup);

        Assert.Equal(ClaySelectReturnDecision.Rejected, await ApplyFilter(filters, "ApplyEmployeesAsync", "{}"));
        Assert.Equal(ClaySelectReturnDecision.Rejected, await ApplyFilter(filters, "ApplyThemesAsync",
            "[{\"value\":7},{\"value\":7}]"));
        Assert.Equal([4, 8], filters.Instance.Search.Query.ResponsibleEmployees);
        Assert.Equal([7, 9], filters.Instance.Search.Query.Themes);

        filters.Instance.Search.UpdateQuery(query => query with
        {
            LockedFilters = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PersonUsers" }
        });
        Assert.Equal(ClaySelectReturnDecision.Stale, await ApplyFilter(filters, "ApplyEmployeesAsync",
            "[{\"value\":9,\"label\":\"Поздний ответ\"}]"));
        Assert.Equal([4, 8], filters.Instance.Search.Query.ResponsibleEmployees);
    }

    /// <summary>Ответ окна А после отключения и повторного включения фильтра не затирает состояние нового окна.</summary>
    [Fact]
    public async Task ExternalSelectionFromPreviousFilterGenerationIsStale()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?Search=Тест", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        var filters = page.FindComponent<PersonSearchFilters>();
        filters.Instance.Search.UpdateQuery(query => query with { ResponsibleEmployees = [4], Themes = [7] });
        filters.Render();
        var employeesVersion = FilterVersion(filters, "_employeesVersion");
        var themesVersion = FilterVersion(filters, "_themesVersion");
        filters.Instance.Search.UpdateQuery(query => query with { ResponsibleEmployees = null, Themes = null });
        filters.Render();
        filters.Instance.Search.UpdateQuery(query => query with { ResponsibleEmployees = [], Themes = [] });
        filters.Render();

        Assert.Equal(ClaySelectReturnDecision.Stale, await ApplyFilter(filters, "ApplyEmployeesAsync",
            "[{\"value\":8,\"label\":\"Старый сотрудник\"}]", employeesVersion));
        Assert.Equal(ClaySelectReturnDecision.Stale, await ApplyFilter(filters, "ApplyThemesAsync",
            "[{\"value\":9,\"label\":\"Старая тема\"}]", themesVersion));
        Assert.Empty(filters.Instance.Search.Query.ResponsibleEmployees!);
        Assert.Empty(filters.Instance.Search.Query.Themes!);
    }

    private static async Task<ClaySelectReturnDecision> ApplyFilter(IRenderedComponent<PersonSearchFilters> filters,
        string name, string json, long? version = null)
    {
        var method = filters.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var currentVersion = FilterVersion(filters, name == "ApplyEmployeesAsync" ? "_employeesVersion" : "_themesVersion");
        return await filters.InvokeAsync(async () => await (Task<ClaySelectReturnDecision>)method.Invoke(filters.Instance,
            [JsonDocument.Parse(json).RootElement.Clone(), CancellationToken.None, version ?? currentVersion])!);
    }

    private static long FilterVersion(IRenderedComponent<PersonSearchFilters> filters, string name) =>
        (long)filters.Instance.GetType().GetField(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(filters.Instance)!;

    /// <summary>Непустые внешние ограничения отключены в UI и не меняются через обработчики.</summary>
    [Fact]
    public async Task ExternalFiltersAreDisabledInUI()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?execute=1&PersonType=2&PersonCheck=1&PersonHowSearch=2&Search=A&PersonBProject=20", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        var filters = page.FindComponent<PersonSearchFilters>();
        foreach (var label in new[] { "Показывать только", "организации", "физические лица", "банки", "Достоверность лица",
                     "проверенные", "не проверенные", "Бизнес-проект", "работающие по любому бизнес-проекту", "включая подпроекты" })
            Assert.True(filters.FindComponents<ClayCheckbox>().Single(item => item.Instance.Label == label).Instance.Disabled, label);
        Assert.True(page.FindComponent<ClayText>().Instance.Options.Disabled);
        Assert.True(page.FindComponent<ClayRadioGroup<int>>().Instance.Options.Disabled);
    }

    /// <summary>Стартовые _-значения применяются при включении фильтра и не становятся блокировкой.</summary>
    [Fact]
    public async Task UnderscoreInitialValueAppliesWhenUserEnablesFilter()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?execute=1&_PersonType=2", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        var filters = page.FindComponent<PersonSearchFilters>();
        var checkbox = filters.FindComponents<ClayCheckbox>().Single(item => item.Instance.Label == "Показывать только");
        Assert.False(checkbox.Instance.Disabled);
        await checkbox.InvokeAsync(() => checkbox.Instance.StateChanged.InvokeAsync(true));
        Assert.Equal(2, filters.Instance.Search.Query.PersonType);
        Assert.False(filters.Instance.Search.Query.IsLocked("PersonType"));
    }

    /// <summary>Смена URL в том же Home заменяет ограничения и идентификатор возврата.</summary>
    [Fact]
    public async Task HomeNavigationReplacesRestrictionsAndRequestId()
    {
        const string requestId = "0123456789abcdef0123456789abcdef";
        await using var ctx = RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1&PersonType=2&PersonArea=188", out var page, out var persons, out _,
            30, false, 2, SearchPage(1, (2, "Прежнее", null)), SearchPage(1, (1, "Новое", null)));
        page.WaitForAssertion(() => Assert.Contains("Прежнее", page.Markup));
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo(
            $"http://localhost/Persons/Search?execute=1&PersonType=1&return=1&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        var locationField = typeof(NavigationManager).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SingleOrDefault(field => field.Name.Contains("locationChanged", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(locationField);
        var subscriptions = locationField!.GetValue(navigation) as Delegate;
        Assert.NotNull(subscriptions);
        Assert.Equal(navigation.Uri, typeof(PersonHome).GetField("_loadedAddress",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance));
        var currentFilters = page.FindComponent<PersonSearchFilters>().Instance.Search.Query;
        Assert.Null(currentFilters.ResponsibleEmployees);
        Assert.Null(currentFilters.Themes);
        page.WaitForAssertion(() => Assert.Contains("Новое", page.Markup));
        Assert.Equal(1, page.FindComponent<PersonSearchFilters>().Instance.Search.Query.PersonType);
        Assert.Null(page.FindComponent<PersonSearchFilters>().Instance.Search.Query.Area);
        Assert.Equal(requestId, typeof(PersonHome).GetField("_requestId",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance));
        Assert.Equal(2, persons.CommandLog.Count);
    }

    /// <summary>Home и ClayGrid используют один размер для начальной выдачи, страниц, смены размера и Enter.</summary>
    [Fact]
    public async Task HomeUsesConsistentPageSizeAndSavesOnlyIt()
    {
        static (int Id, string Name, string? Inn)[] Rows(int from, int count) =>
            Enumerable.Range(from, count).Select(id => (id, $"Лицо {id}", (string?)null)).ToArray();
        await using var ctx = RenderPageWithPageSize("http://localhost/Persons/Search?execute=1", out var page,
            out var persons, out var users, 30, false, navigations: 1,
            SearchPage(45, Rows(1, 30)), SearchPage(45, Rows(31, 15)),
            SearchPage(45, Rows(1, 20)), SearchPage(45, Rows(1, 20)));
        page.WaitForAssertion(() => Assert.Equal(30, page.FindAll("#persons-search-grid tbody tr").Count));
        Assert.Equal(1, persons.ParameterLog[0]["__start"]);
        Assert.Equal(30, persons.ParameterLog[0]["__end"]);

        var next = page.FindComponents<MudIconButton>().Single(button => button.Instance.Icon == Icons.Material.Filled.NavigateNext);
        await next.InvokeAsync(() => next.Find("button").Click());
        page.WaitForAssertion(() => Assert.Equal(15, page.FindAll("#persons-search-grid tbody tr").Count));
        Assert.Equal(31, persons.ParameterLog[1]["__start"]);
        Assert.Equal(60, persons.ParameterLog[1]["__end"]);

        var numeric = page.FindComponent<MudNumericField<int>>();
        await numeric.InvokeAsync(() => numeric.Instance.ValueChanged.InvokeAsync(20));
        page.WaitForAssertion(() => Assert.Equal(20, page.FindAll("#persons-search-grid tbody tr").Count));
        Assert.Equal(1, persons.ParameterLog[2]["__start"]);
        Assert.Equal(20, persons.ParameterLog[2]["__end"]);
        var saved = Assert.Single(users.ParameterLog.Where(parameters => parameters.ContainsKey("Name")));
        Assert.Equal("PersonPageSize", saved["Name"]);
        Assert.Equal("20", saved["Value"]);

        await page.InvokeAsync(() => page.Find("button[aria-label='поиск']").Click());
        page.WaitForAssertion(() => Assert.Equal(20, page.FindAll("#persons-search-grid tbody tr").Count));
        Assert.Equal(1, persons.ParameterLog[3]["__start"]);
        Assert.Equal(20, persons.ParameterLog[3]["__end"]);
        Assert.Equal(4, users.CommandLog.Count);
    }

    /// <summary>Ошибка сохранения размера не отменяет поиск и оставляет новый размер действующим.</summary>
    [Fact]
    public async Task PageSizeSaveFailureDoesNotBlockSearch()
    {
        static (int Id, string Name, string? Inn)[] Rows(int from, int count) =>
            Enumerable.Range(from, count).Select(id => (id, $"Лицо {id}", (string?)null)).ToArray();
        await using var ctx = RenderPageWithPageSize("http://localhost/Persons/Search?execute=1", out var page,
            out var persons, out var users, 30, true, navigations: 1, SearchPage(45, Rows(1, 30)), SearchPage(45, Rows(1, 20)));
        page.WaitForAssertion(() => Assert.Equal(30, page.FindAll("#persons-search-grid tbody tr").Count));
        var numeric = page.FindComponent<MudNumericField<int>>();
        await numeric.InvokeAsync(() => numeric.Instance.ValueChanged.InvokeAsync(20));
        page.WaitForAssertion(() => Assert.Equal(20, page.FindAll("#persons-search-grid tbody tr").Count));
        Assert.Equal(20, persons.ParameterLog[1]["__end"]);
        Assert.Equal(2, persons.CommandLog.Count);
        Assert.Equal(4, users.CommandLog.Count);
    }

    /// <summary>Полные наборы не пропускают и не повторяют ID; 1198 строк дают 40 страниц.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(31)]
    [InlineData(45)]
    [InlineData(120)]
    [InlineData(1198)]
    public async Task AllPagesReturnEveryIdExactlyOnce(int total)
    {
        using var session = new PersonSearchSession();
        Task<PersonSearchDataResult> Read(PersonSearchQuery query, PersonSearchPageRequest request, CancellationToken token)
        {
            var start = (request.PageNumber - 1) * request.PageSize + 1;
            var count = Math.Max(0, Math.Min(request.PageSize, total - start + 1));
            return Task.FromResult(new PersonSearchDataResult(count == 0 ? [] :
                Enumerable.Range(start, count).Select(id => new PersonSearchRow { Id = id, Name = "Один" }).ToArray(), total));
        }
        session.EditSearch("А");
        await session.EnterAsync(Read, 30);
        var ids = session.Rows.Select(row => row.Id).ToList();
        var pages = (int)Math.Ceiling(total / 30d);
        while (session.PageNumber < pages)
        {
            await session.ChangePageAsync(Read, new ClayDataQuery { PageNumber = session.PageNumber + 1, PageSize = 30 });
            ids.AddRange(session.Rows.Select(row => row.Id));
        }
        Assert.Equal(Enumerable.Range(1, total), ids);
        Assert.Equal(Math.Max(1, pages), session.PageNumber);
        if (total == 1198) Assert.Equal(28, session.Rows.Count);
    }

    /// <summary>После редактирования условий страница продолжает последний выполненный набор.</summary>
    [Fact]
    public async Task PagingUsesLastExecutedQueryAfterFilterEdit()
    {
        using var session = new PersonSearchSession();
        session.EditSearch("А");
        await session.EnterAsync((_, _, _) => Task.FromResult(Result(1, 2)), 30);
        session.UpdateQuery(query => query with { Search = "Б" });
        string? actual = null;
        await session.ChangePageAsync((query, request, _) =>
        {
            actual = query.Search;
            return Task.FromResult(Result(3) with { TotalCount = 31 });
        }, new ClayDataQuery { PageNumber = 2, PageSize = 30 });
        Assert.Equal("А", actual);
        Assert.Equal(2, session.PageNumber);
    }

    /// <summary>Все значения PersonEmployee и PersonTUnion получают исходные русские подписи.</summary>
    [Theory]
    [InlineData(-2, "лица, не являющиеся сотрудниками, имеющими учетную запись", 0, "Лица, не зарегистрированные в странах участниках таможенного союза")]
    [InlineData(-1, "лица, не являющиеся сотрудниками", 1, "Лица, зарегистрированные в странах участниках таможенного союза")]
    [InlineData(1, "лица, которые являются сотрудниками", 0, "Лица, не зарегистрированные в странах участниках таможенного союза")]
    [InlineData(2, "лица, которые являются сотрудниками, имеющими учетную запись", 1, "Лица, зарегистрированные в странах участниках таможенного союза")]
    public async Task ExternalEmployeeAndUnionRestrictionsUseLegacyLabels(int employee, string employeeLabel,
        int union, string unionLabel)
    {
        await using var ctx = RenderPageWithPageSize(
            $"http://localhost/Persons/Search?execute=1&PersonEmployee={employee}&PersonTUnion={union}&PersonValidAt=15.01.2026",
            out var page, out _, out _, 30, false, 1, SearchPage(1, (7, "Тест", null)));
        var filters = page.FindComponent<PersonSearchFilters>();
        filters.WaitForAssertion(() =>
        {
            Assert.Contains("Доп. ограничения", filters.Markup);
            Assert.Contains(employeeLabel, filters.Markup);
            Assert.Contains(unionLabel, filters.Markup);
            Assert.Contains("Лица с реквизитами, действующими на", filters.Markup);
            Assert.Contains("15.01.2026", filters.Markup);
        });
    }

    /// <summary>Каждое направление связи выводится с доступным псевдонимом и переживает сброс.</summary>
    [Theory]
    [InlineData(1, "Работники")]
    [InlineData(2, "Места работы")]
    [InlineData(21, "Подчиненные организации")]
    [InlineData(22, "Головные организации")]
    [InlineData(31, "Представители")]
    [InlineData(32, "Руководители")]
    [InlineData(41, "Собственность")]
    [InlineData(42, "Владельцы")]
    public async Task ExternalLinkUsesLegacyDirectionAndAccessibleName(int linkType, string label)
    {
        await using var ctx = RenderPageWithPageSize(
            $"http://localhost/Persons/Search?execute=1&PersonLink=7&PersonLinkType={linkType}",
            out var page, out _, out _, 30, false, 1,
            SearchPage(1, (8, "Результат", null)),
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 1), ("Verified", true))),
            Script.Rows(Script.Row(("Id", 7), ("Name", "Связанное лицо"), ("CardType", 1), ("TerritoryId", 188))));
        var filters = page.FindComponent<PersonSearchFilters>();
        filters.WaitForAssertion(() =>
        {
            Assert.Contains(label, filters.Markup);
            Assert.Contains("Связанное лицо", filters.Markup);
        });
        filters.FindAll("button").Single(button => button.TextContent.Trim() == "Убрать ограничения на поиск").Click();
        Assert.Contains(label, filters.Markup);
        Assert.Contains("Связанное лицо", filters.Markup);
        Assert.Equal(7, filters.Instance.Search.Query.Link);
        Assert.Equal(linkType, filters.Instance.Search.Query.LinkType);
    }

    /// <summary>Закрытый PersonLink не раскрывает псевдоним и не инициирует чтение сведений после отказа.</summary>
    [Fact]
    public async Task ExternalLinkDoesNotRevealDeniedPersonName()
    {
        await using var ctx = RenderPageWithPageSize(
            "http://localhost/Persons/Search?execute=1&PersonLink=7&PersonLinkType=1",
            out var page, out var persons, out _, 30, false, 1,
            SearchPage(1, (8, "Результат", null)),
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 0), ("Verified", false))),
            Script.Rows(Script.Row(("Id", 7), ("Name", "Секретное имя"), ("CardType", 1), ("TerritoryId", 188))));
        var filters = page.FindComponent<PersonSearchFilters>();
        filters.WaitForAssertion(() => Assert.Contains("#7", filters.Markup));
        Assert.DoesNotContain("Секретное имя", filters.Markup);
        Assert.Equal(2, persons.CommandLog.Count);
    }

    /// <summary>Отмена текущего чтения сохраняет последнюю успешную выдачу и показывает отдельное состояние.</summary>
    [Fact]
    public async Task EditDuringReadCancelsWithoutReplacingPreviousSuccessWithEmptyResult()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = SearchPage(1, (2, "Новый", null));
        var entry = new ScriptEntry
        {
            ReaderFactory = delayed.ReaderFactory,
            Started = started,
            Release = release
        };
        await using var ctx = RenderPageWithPageSize("http://localhost/Persons/Search?execute=1",
            out var page, out _, out _, 30, false, 1, SearchPage(1, (1, "Прежний", null)), entry);
        page.WaitForAssertion(() => Assert.Contains("Прежний", page.Markup));
        var text = page.FindComponent<ClayText>();
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Новый"));
        page.Find("button[aria-label='поиск']").Click();
        await started.Task;
        await text.InvokeAsync(() => text.Instance.ValueChanged.InvokeAsync("Отменённый"));
        release.SetResult();
        var session = page.FindComponent<PersonSearchFilters>().Instance.Search;
        page.WaitForAssertion(() => Assert.True(session.Canceled));
        Assert.Equal(1, Assert.Single(session.Rows).Id);

        page.WaitForAssertion(() => Assert.Contains("Поиск отменён", page.Markup));
        Assert.Contains("Прежний", page.Markup);
        Assert.DoesNotContain("По данному критерию лица не найдены", page.Markup);
    }

    /// <summary>Обычная строка открывает одно досье без возврата выбора.</summary>
    [Fact]
    public async Task BrowseRowActivationOpensSingleDossierWithoutSelection()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?Search=Тест&clid=20", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody tr")));
        page.Find("#persons-search-grid tbody tr").Click();

        var call = Assert.Single(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.Equal("http://localhost/Dossier.aspx?id=7&clid=20", call.Arguments[0]);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Псевдоним в окне выбора открывает досье и не завершает выбор.</summary>
    [Fact]
    public async Task PickerNicknameOpensDossierWithoutReturningSelection()
    {
        const string requestId = "0123456789abcdef0123456789abcdef";
        await using var ctx = RenderPage(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=Тест",
            out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        page.Find("#persons-search-grid tbody a").Click();

        Assert.Single(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Имя ответственного открывает карточку именно сотрудника и сохраняет фильтр.</summary>
    [Fact]
    public async Task EmployeeNameOpensEmployeeCardWithoutChangingFilter()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?Search=Тест", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        var filters = page.FindComponent<PersonSearchFilters>();
        filters.Instance.Search.UpdateQuery(query => query with { ResponsibleEmployees = [] });
        filters.Render();
        await ApplyFilter(filters, "ApplyEmployeesAsync", "[{\"value\":4,\"label\":\"Сотрудник 4\"}]");
        filters.Render();
        var link = filters.Find("a[data-employee-id='4']");
        await filters.InvokeAsync(() => link.Click());

        var call = Assert.Single(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.Equal("http://localhost/Users/user?id=4", call.Arguments[0]);
        Assert.Equal("persons-employee-4", call.Arguments[1]);
        Assert.Equal([4], filters.Instance.Search.Query.ResponsibleEmployees);
    }

    /// <summary>После смены URL отложенная проверка не отправляет прежний ID новому requestId.</summary>
    [Fact]
    public async Task DelayedSelectionCannotDeliverToReplacementAddress()
    {
        const string oldRequest = "0123456789abcdef0123456789abcdef";
        const string newRequest = "fedcba9876543210fedcba9876543210";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkPage = SearchPage(1, (7, "Прежняя строка", null));
        var check = new ScriptEntry
        {
            ReaderFactory = checkPage.ReaderFactory,
            Scalar = 1,
            Started = started,
            Release = release
        };
        await using var ctx = RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={oldRequest}&returnOrigin=http%3A%2F%2Flocalhost&Search=Тест",
            out var page, out _, out _, 30, false, 2,
            SearchPage(1, (7, "Прежняя строка", null)), check);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        Task? returning = null;
        await button.InvokeAsync(() => { returning = button.Instance.OnClick.InvokeAsync(); });
        await started.Task;
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={newRequest}&returnOrigin=http%3A%2F%2Flocalhost&clid=21"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        page.WaitForAssertion(() => Assert.Equal(newRequest, typeof(PersonHome).GetField("_requestId",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)));
        release.SetResult();
        await returning!;

        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
    }

    /// <summary>Сброс во время чтения отменяет его, сохраняет прежний успех и позволяет повторный пустой результат.</summary>
    [Fact]
    public async Task ResetDuringReadPreservesPreviousSuccessAndRejectsLateRows()
    {
        using var session = new PersonSearchSession();
        session.EditSearch("А");
        await session.EnterAsync((_, _, _) => Task.FromResult(Result(1)), 30);
        var release = new TaskCompletionSource<PersonSearchDataResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.EditSearch("Б");
        var pending = session.EnterAsync((_, _, _) => release.Task, 30);
        session.ResetEditable();
        release.SetResult(Result(2));
        await pending;

        Assert.True(session.Canceled);
        Assert.True(session.HasExecutedQuery);
        Assert.Equal(1, Assert.Single(session.Rows).Id);
        Assert.Null(session.Query.Search);
        await session.EnterAsync((_, _, _) => Task.FromResult(Result()), 30);
        Assert.False(session.Canceled);
        Assert.Empty(session.Rows);
        Assert.False(session.Failed);
    }

    /// <summary>Изменение дополнительного фильтра во время чтения обновляет статус всей формы.</summary>
    [Fact]
    public async Task AdditionalFilterDuringReadCancelsOnRenderedPage()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = SearchPage(1, (2, "Новый", null));
        var entry = new ScriptEntry { ReaderFactory = delayed.ReaderFactory, Started = started, Release = release };
        await using var ctx = RenderPageWithPageSize("http://localhost/Persons/Search?execute=1",
            out var page, out _, out _, 30, false, 1, SearchPage(1, (1, "Прежний", null)), entry);
        page.WaitForAssertion(() => Assert.Contains("Прежний", page.Markup));
        page.Find("button[aria-label='поиск']").Click();
        await started.Task;
        var checkbox = page.FindComponents<ClayCheckbox>().Single(item => item.Instance.Label == "Показывать только");
        await checkbox.InvokeAsync(() => checkbox.Find("div").Click());
        release.SetResult();

        page.WaitForAssertion(() => Assert.Contains("Поиск отменён", page.Markup));
        Assert.Contains("Прежний", page.Markup);
        Assert.Null(page.FindComponent<PersonSearchFilters>().Instance.Search.Query.PersonType);
    }

    /// <summary>Повторная активация во время проверки не создаёт второй SQL и второй возврат.</summary>
    [Fact]
    public async Task PickerRepeatedActivationChecksAndDeliversOnce()
    {
        const string requestId = "0123456789abcdef0123456789abcdef";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var check = new ScriptEntry { Scalar = 1, Started = started, Release = release };
        await using var ctx = RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=Тест",
            out var page, out var persons, out _, 30, false, 1, SearchPage(1, (7, "Тест", null)), check);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        Task? returning = null;
        await button.InvokeAsync(() => { returning = button.Instance.OnClick.InvokeAsync(); });
        await started.Task;
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());
        release.SetResult();
        await returning!;

        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(2, persons.CommandLog.Count);
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
    }

    /// <summary>Закрытие Home во время проверки отменяет доставку отложенного результата.</summary>
    [Fact]
    public async Task ClosedHomeDoesNotDeliverDelayedSelection()
    {
        const string requestId = "0123456789abcdef0123456789abcdef";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var check = new ScriptEntry { Scalar = 1, Started = started, Release = release };
        await using var ctx = RenderPageWithPageSize(
            $"http://localhost/Persons/Search.aspx?return=1&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost&Search=Тест",
            out var page, out _, out _, 30, false, 1, SearchPage(1, (7, "Тест", null)), check);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid button[aria-label='Выбрать']")));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        Task? returning = null;
        await button.InvokeAsync(() => { returning = button.Instance.OnClick.InvokeAsync(); });
        await started.Task;
        await page.InvokeAsync(() => page.Instance.Dispose());
        release.SetResult();
        await returning!;

        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Размер страницы 5 применяется к восьми результатам при первом и повторном открытии.</summary>
    [Fact]
    public async Task PageSizeFiveWithEightRowsPersistsAcrossReopening()
    {
        static (int Id, string Name, string? Inn)[] Rows() =>
            Enumerable.Range(1, 5).Select(id => (id, $"Лицо {id}", (string?)null)).ToArray();
        await using var ctx = RenderPageWithPageSize("http://localhost/Persons/Search?execute=1", out var page,
            out var persons, out _, 5, false, 2, SearchPage(8, Rows()), SearchPage(8, Rows()));
        page.WaitForAssertion(() => Assert.Equal(5, page.FindAll("#persons-search-grid tbody tr").Count));
        Assert.Equal(8, page.FindComponent<ClayGrid<PersonSearchRow>>().Instance.TotalCount);
        Assert.Equal(5, persons.ParameterLog[0]["__end"]);

        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Persons/Search?execute=1&PersonType=2"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        page.WaitForAssertion(() => Assert.Equal(2, persons.CommandLog.Count));
        Assert.Equal(5, page.FindAll("#persons-search-grid tbody tr").Count);
        Assert.Equal(5, persons.ParameterLog[1]["__end"]);
        Assert.Equal(8, page.FindComponent<ClayGrid<PersonSearchRow>>().Instance.TotalCount);
    }

    /// <summary>Создание из просмотра передаёт text в Natural и не запускает новый поиск.</summary>
    [Fact]
    public async Task CreateNaturalBrowsePreservesSearchWithoutRead()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?Search=Иванова", out var page, out var persons);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("button")));
        var reads = persons.CommandLog.Count;
        await page.FindAll("button").Single(button => button.TextContent.Contains("Создание физического лица")).ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        var address = call.Arguments[0]?.ToString();
        Assert.Contains("Natural.aspx", address);
        Assert.Contains("text=%D0%98%D0%B2%D0%B0%D0%BD%D0%BE%D0%B2%D0%B0", address);
        Assert.Equal(reads, persons.CommandLog.Count);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Clay-создание возвращает новый ID исходному окну; отмена не меняет поиск и не читает БД.</summary>
    [Fact]
    public async Task CreateNaturalClayReturnsOnceAndCancelKeepsSearch()
    {
        const string requestId = "0123456789abcdef0123456789abcdef";
        await using var ctx = RenderPageAtBase(
            $"http://localhost/Persons/Search.aspx?return=1&returnFormat=items&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost&sectionId=12&Search=Тест",
            "http://localhost/Persons/", out var page, out var persons);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("button")));
        var reads = persons.CommandLog.Count;
        var opening = page.FindAll("button").Single(button => button.TextContent.Contains("Создание физического лица")).ClickAsync();
        var open = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        Assert.StartsWith("http://localhost/Persons/Natural.aspx", open.Arguments[0]?.ToString());
        Assert.Contains("text=%D0%A2%D0%B5%D1%81%D1%82", open.Arguments[0]?.ToString());
        Assert.Contains("returnFormat=items", open.Arguments[0]?.ToString());
        Assert.Contains("sectionId=12", open.Arguments[0]?.ToString());
        var childId = open.Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var created = JsonDocument.Parse("[{\"value\":42,\"label\":\"Новое лицо\",\"sectionId\":12}]").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(childId, 1, created));
        await opening;
        var returned = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(requestId, returned.Arguments[0]);
        Assert.Contains("42", JsonSerializer.Serialize(returned.Arguments[^1]));
        Assert.Contains("sectionId", JsonSerializer.Serialize(returned.Arguments[^1]));
        Assert.Equal(reads, persons.CommandLog.Count);

        opening = page.FindAll("button").Single(button => button.TextContent.Contains("Создание физического лица")).ClickAsync();
        open = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        await service.CancelAsync(open.Arguments[1]!.ToString()!);
        await opening;
        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(reads, persons.CommandLog.Count);
    }

    /// <summary>Принудительный флаг подтипов переживает выключение и включение родительского фильтра.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe050Subthemes(bool forced)
    {
        var query = $"PersonSubThemes={(forced ? 1 : 0)}&_PersonSubThemes={(forced ? 0 : 1)}&_PersonThemes=7";
        await using var ctx = RenderPage("http://localhost/Persons/Search?" + query, out var page, out _);
        var filters = page.WaitForComponent<PersonSearchFilters>();
        for (var i = 0; i < 3; i++)
        {
            await filters.FindComponents<ClayCheckbox>().Single(x => x.Instance.Label == "Типы лиц").Find("div").ClickAsync();
            Assert.Equal(forced, filters.Instance.Search.Query.SubThemes);
        }
    }

    /// <summary>Фактические команды вызывают правильную область настроек.</summary>
    [Theory]
    [InlineData("Типы лиц", "8")]
    [InlineData("Ответственные сотрудники", "1")]
    public async Task Pe051Client(string label, string expected)
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search", out var page, out _);
        var filters = page.WaitForComponent<PersonSearchFilters>();
        var box = filters.FindComponents<ClayCheckbox>().Single(x => x.Instance.Label == label);
        if (box.Instance.State != true) await box.Find("div").ClickAsync();
        var button = filters.FindComponents<ClayButton>().Single(x => x.Instance.Text.StartsWith("Добавить") &&
            x.Instance.Text.Contains(expected == "1" ? "ответственных" : "тип", StringComparison.OrdinalIgnoreCase));
        var pending = button.Find("button").ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var url = new Uri(call.Arguments[0]!.ToString()!);
        await ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>().CancelAsync(call.Arguments[1]!.ToString()!);
        await pending;
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url.Query);
        Assert.Equal(expected, query["clid"].ToString());
        if (expected == "1")
        {
            Assert.Equal("true", query["UserOur"].ToString());
            Assert.Equal("true", query["UserStaffMembers"].ToString());
        }
    }

    /// <summary>Поиск только организаций не разрешает создание физлица для возврата.</summary>
    [Fact]
    public async Task Pe052ForcedKind()
    {
        await using var ctx = RenderPage("http://localhost/Persons/Search?PersonType=1", out var page, out _);
        page.WaitForAssertion(() => Assert.True(page.FindAll("button")
            .Single(button => button.TextContent.Contains("Создание физического лица")).HasAttribute("disabled")));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
    }

    internal static BunitContext RenderPageAtBase(string url, string baseUri, out IRenderedComponent<PersonHome> page,
        out ScriptedConnection personConnection) =>
        RenderPageCore(url, out page, out personConnection, out _, [30], false, [], baseUri: baseUri);

    internal static BunitContext RenderPage(string url, out IRenderedComponent<PersonHome> page,
        out ScriptedConnection personConnection) =>
        RenderPageWithPageSize(url, out page, out personConnection, out _, 30);

    internal static BunitContext RenderPageWithPageSize(string url, out IRenderedComponent<PersonHome> page,
        out ScriptedConnection personConnection, out ScriptedConnection userConnection, int pageSize,
        bool failPageSizeSave = false, int navigations = 1, params ScriptEntry[] personPages) =>
        RenderPageCore(url, out page, out personConnection, out userConnection,
            Enumerable.Repeat(pageSize, navigations).ToArray(), failPageSizeSave, personPages);

    internal static BunitContext RenderPageWithPageSizes(string url, out IRenderedComponent<PersonHome> page,
        out ScriptedConnection personConnection, out ScriptedConnection userConnection, int[] pageSizes,
        bool failPageSizeSave = false, params ScriptEntry[] personPages) =>
        RenderPageCore(url, out page, out personConnection, out userConnection, pageSizes, failPageSizeSave, personPages);

    internal static BunitContext RenderPageWithPageSizeStore(string url, out IRenderedComponent<PersonHome> page,
        out ScriptedConnection personConnection, out ScriptedConnection userConnection, int initialSize, int navigations,
        PersonPageSizeFixtureStore store, TaskCompletionSource saveStarted, TaskCompletionSource saveRelease,
        params ScriptEntry[] personPages) =>
        RenderPageCore(url, out page, out personConnection, out userConnection,
            Enumerable.Repeat(initialSize, navigations).ToArray(), false, personPages, store, saveStarted, saveRelease);

    internal static BunitContext RenderPageWithResponders(string url, out IRenderedComponent<PersonHome> page,
        out ScriptedConnection personConnection, out ScriptedConnection userConnection, int pageSize,
        Func<DbCommand, ScriptEntry> personRespond, Func<DbCommand, ScriptEntry>? userRespond = null) =>
        RenderPageCore(url, out page, out personConnection, out userConnection, [pageSize], false, [],
            personRespond: personRespond, userRespond: userRespond, repeatLookups: true);

    private static BunitContext RenderPageCore(string url, out IRenderedComponent<PersonHome> page,
        out ScriptedConnection personConnection, out ScriptedConnection userConnection, int[] pageSizes,
        bool failPageSizeSave, ScriptEntry[] personPages, PersonPageSizeFixtureStore? store = null,
        TaskCompletionSource? saveStarted = null, TaskCompletionSource? saveRelease = null,
        Func<DbCommand, ScriptEntry>? personRespond = null, Func<DbCommand, ScriptEntry>? userRespond = null,
        bool repeatLookups = false, string? baseUri = null)
    {
        DapperColumnMapper.Initialize();
        var userScripts = new List<ScriptEntry>();
        for (var index = 0; index < pageSizes.Length; index++)
        {
            userScripts.Add(Script.Rows(Script.Row(("КодСотрудника", 3), ("Сотрудник", "Тестов Оператор"))));
            userScripts.Add(Script.Rows());
            if (store is null)
                userScripts.Add(Script.Rows(Script.Row(("Name", "PersonPageSize"), ("Value", pageSizes[index].ToString()))));
            else
                userScripts.Add(new ScriptEntry
                {
                    ReaderFactory = () => new ScriptedDataReader([
                        Script.Row(("Name", "PersonPageSize"), ("Value", store.Value.ToString()))])
                });
            if (store is not null && index == 0)
            {
                userScripts.Add(new ScriptEntry
                {
                    AffectedRows = 1,
                    Started = saveStarted,
                    Release = saveRelease,
                    IgnoreCancellation = true,
                    SetNonQueryOutputs = store.Apply
                });
                userScripts.Add(new ScriptEntry { AffectedRows = 1, SetNonQueryOutputs = store.Apply });
            }
        }
        if (store is null)
            userScripts.Add(failPageSizeSave
                ? Script.Error(SqlExceptionFactory.Create(547, "preference rejected")) : Script.NonQuery());
        var users = new ScriptedConnection(new(userScripts), false) { Respond = userRespond };
        if (store is not null)
            users.FallbackEntry = new ScriptEntry { AffectedRows = 1, SetNonQueryOutputs = store.Apply };
        userConnection = users;
        personConnection = new ScriptedConnection(new(personPages.Length > 0
            ? personPages
            : [SearchPage(1, (7, "Тест & Ко", "123")), new ScriptEntry
            {
                ReaderFactory = SearchPage(1, (7, "Тест & Ко", "123")).ReaderFactory,
                Scalar = 1
            }]), false) { Respond = personRespond };
        var errors = new ClayErrorService();
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_user_form"] = "http://localhost/Users/user",
                ["URI_user_search"] = "http://localhost/Users/Search", ["URI_theme_search"] = "http://localhost/Themes/Search" }).Build());
        var persons = personConnection;
        ctx.Services.AddSingleton(new DbManager("Server=persons", errors, () => persons));
        var usersManager = new DbManager("Server=users", errors, () => users);
        ctx.Services.AddKeyedSingleton("DS_user", usersManager);
        ctx.Services.AddSingleton(new EmployeeSelectDataSource(usersManager));
        DbManager LookupDatabase(params Dictionary<string, object?>[] rows) => new("Server=lookup", errors,
            () => new ScriptedConnection(new([Script.Rows(rows), Script.Rows(rows)]), false)
            {
                FallbackEntry = repeatLookups ? Script.Rows(rows) : null
            });
        ctx.Services.AddKeyedSingleton("project", new PersonFilterLookupDataSource(LookupDatabase(), PersonFilterLookupKind.BusinessProject));
        ctx.Services.AddKeyedSingleton("country", new PersonFilterLookupDataSource(LookupDatabase(), PersonFilterLookupKind.Country));
        ctx.Services.AddKeyedSingleton("theme", new PersonFilterLookupDataSource(LookupDatabase(), PersonFilterLookupKind.Theme));
        ctx.Services.AddKeyedSingleton("incorporationForm", new PersonFilterLookupDataSource(LookupDatabase(
            Script.Row(("Id", 1), ("Name", "ООО"), ("PersonKind", 1)),
            Script.Row(("Id", 2), ("Name", "ИП"), ("PersonKind", 2))), PersonFilterLookupKind.IncorporationForm));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        var navigation = new FakeNavigationManager(baseUri);
        navigation.NavigateTo(url);
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        page = ctx.Render<PersonHome>();
        return ctx;
    }

    /// <summary>Сохранённый размер 5 открывает обе страницы восьми лиц.</summary>
    [Fact]
    public async Task G1RestoredFiveRows()
    {
        static ScriptEntry Slice(int start, int count) => SearchPage(8, Enumerable.Range(start, count)
            .Select(i => (i, $"Лицо-{i}!", (string?)null)).ToArray());
        await using var ctx = RenderPageWithPageSize("http://localhost/Persons/Search?execute=1",
            out var page, out var db, out _, 5, false, 1, Slice(1,5), Slice(6,3), Slice(1,5));
        void Check(int start, int count)
        {
            page.WaitForAssertion(() => Assert.Equal(count, page.FindAll("#persons-search-grid tbody tr").Count));
            var rows = page.FindAll("#persons-search-grid tbody tr");
            for (var i = 0; i < count; i++) Assert.Contains($"Лицо-{start+i}!", rows[i].TextContent);
            Assert.Equal(start, db.ParameterLog.Last()["__start"]);
            Assert.Equal(start+4, db.ParameterLog.Last()["__end"]);
            Assert.Single(page.FindAll("#persons-search-grid .clay-grid-paginator"));
        }
        Check(1,5);
        page.FindAll("#persons-search-grid .clay-grid-paginator button")[^2].Click();
        Check(6,3);
        page.FindAll("#persons-search-grid .clay-grid-paginator button")[^3].Click();
        Check(1,5);
    }

    // Одна команда возвращает сначала общее число строк, затем запрошенную страницу.
    private static ScriptEntry SearchPage(int count, params (int Id, string Name, string? Inn)[] items) => new()
    {
        ReaderFactory = () =>
        {
            var total = new System.Data.DataTable();
            total.Columns.Add("Total", typeof(int));
            total.Rows.Add(count);
            var rows = new System.Data.DataTable();
            rows.Columns.Add("КодЛица", typeof(int));
            rows.Columns.Add("Кличка", typeof(string));
            rows.Columns.Add("ИНН", typeof(string));
            foreach (var item in items) rows.Rows.Add(item.Id, item.Name, item.Inn);
            return new System.Data.DataTableReader([total, rows]);
        }
    };
}


/// <summary>Изменяемое хранилище PersonPageSize для проверки поколений записи.</summary>
internal sealed class PersonPageSizeFixtureStore(int initialValue)
{
    /// <summary>Последнее подтверждённое значение.</summary>
    public int Value { get; private set; } = initialValue;

    /// <summary>Успешные записи CLID и значения в порядке завершения.</summary>
    public List<(int Clid, int Value)> Writes { get; } = [];

    /// <summary>Применяет успешный INSERT фикстуры.</summary>
    public void Apply(System.Data.Common.DbParameterCollection parameters)
    {
        var values = parameters.Cast<System.Data.Common.DbParameter>().ToDictionary(item => item.ParameterName, item => item.Value);
        var clid = Convert.ToInt32(values["Clid"]);
        var value = Convert.ToInt32(values["Value"]);
        Writes.Add((clid, value));
        Value = value;
    }
}
