using System.Data;
using System.Data.Common;
using Bunit;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Xunit;
using PersonHome = Kesco.App.Web.Persons.Components.Pages.Home;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет фактические записи PersonPageSize по CLID и поколениям входа.</summary>
public sealed class PersonSearchR4SettingsTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Начавшаяся запись завершается только для исходного CLID; новый вход читает собственное значение.</summary>
    [Theory]
    [InlineData(21, 15)]
    [InlineData(20, 20)]
    public async Task StartedWriteCannotControlReplacementEntry(int replacementClid, int replacementSize)
    {
        var settings = new PersonPageSizeSettingsSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        settings.DelayNextSave(started, release);
        var responses = new Queue<ScriptEntry>([Page(45, 30), Page(45, 20), Page(45, replacementSize), Page(45, replacementSize)]);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&clid=20&PersonType=1", out var page, out _, out _, 30,
            command => RespondSearch(command, responses), settings.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowCount(page)));
        var changing = await StartPageSize(page, 20);
        await started.Task.WaitAsync(Wait);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo($"http://localhost/Persons/Search?execute=1&clid={replacementClid}"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        release.TrySetResult();
        await changing.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Equal(replacementSize, RowCount(page)));

        Assert.Equal([(20, 20)], settings.StartedWrites);
        Assert.Equal([(20, 20)], settings.CompletedWrites);
        Assert.Equal(20, settings.Value(20));
        Assert.Equal(15, settings.Value(21));
        Assert.Equal(replacementSize, Numeric(page).Instance.Value);
        Assert.Empty(ctx.Services.GetRequiredService<ISnackbar>().ShownSnackbars);
        await page.InvokeAsync(() => navigation.NavigateTo($"http://localhost/Persons/Search?execute=1&clid={replacementClid}&PersonType=2"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        page.WaitForAssertion(() => Assert.Equal(replacementSize, Numeric(page).Instance.Value));
        Assert.Equal(replacementSize, RowCount(page));
        Assert.Single(settings.CompletedWrites);
    }

    /// <summary>Dispose не мешает начатой записи завершиться в исходном ключе без уведомления.</summary>
    [Fact]
    public async Task DisposeDuringStartedWriteKeepsOriginalClidAndNoNotification()
    {
        var settings = new PersonPageSizeSettingsSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        settings.DelayNextSave(started, release);
        var responses = new Queue<ScriptEntry>([Page(45, 30), Page(45, 20)]);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&clid=20", out var page, out _, out _, 30,
            command => RespondSearch(command, responses), settings.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowCount(page)));
        var changing = await StartPageSize(page, 20);
        await started.Task.WaitAsync(Wait);
        await page.InvokeAsync(() => page.Instance.Dispose());
        release.TrySetResult();
        await changing.WaitAsync(Wait);

        Assert.Equal([(20, 20)], settings.CompletedWrites);
        Assert.Equal(20, settings.Value(20));
        Assert.Equal(15, settings.Value(21));
        Assert.Empty(ctx.Services.GetRequiredService<ISnackbar>().ShownSnackbars);
    }

    /// <summary>Поздняя ошибка старого входа не меняет новые настройки и не создаёт его Snackbar.</summary>
    [Fact]
    public async Task LateWriteErrorDoesNotControlReplacementEntry()
    {
        var settings = new PersonPageSizeSettingsSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        settings.DelayNextSave(started, release, SqlExceptionFactory.Create(547, "late preference"));
        var responses = new Queue<ScriptEntry>([Page(45, 30), Page(45, 20), Page(45, 15)]);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&clid=20", out var page, out _, out _, 30,
            command => RespondSearch(command, responses), settings.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowCount(page)));
        var changing = await StartPageSize(page, 20);
        await started.Task.WaitAsync(Wait);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Persons/Search?execute=1&clid=21"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        release.TrySetResult();
        await changing.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Equal(15, RowCount(page)));

        Assert.Empty(settings.CompletedWrites);
        Assert.Equal(30, settings.Value(20));
        Assert.Equal(15, settings.Value(21));
        Assert.Empty(ctx.Services.GetRequiredService<ISnackbar>().ShownSnackbars);
        Assert.False(ctx.Services.GetRequiredService<ClayErrorService>().HasError);
    }

    /// <summary>Актуальная ошибка даёт одно предупреждение, сохраняет выдачу и допускает успешное сохранение.</summary>
    [Fact]
    public async Task CurrentWriteErrorWarnsOnceAndNextSaveSucceeds()
    {
        var settings = new PersonPageSizeSettingsSource();
        settings.FailNextSave(SqlExceptionFactory.Create(547, "current preference"));
        var responses = new Queue<ScriptEntry>([Page(45, 30), Page(45, 20), Page(45, 10)]);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&clid=20", out var page, out _, out _, 30,
            command => RespondSearch(command, responses), settings.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowCount(page)));
        await (await StartPageSize(page, 20)).WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Equal(20, RowCount(page)));
        var snackbar = ctx.Services.GetRequiredService<ISnackbar>();
        var warning = Assert.Single(snackbar.ShownSnackbars);
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Contains("не сохранён", warning.Message);
        Assert.Equal(30, settings.Value(20));

        await (await StartPageSize(page, 10)).WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Equal(10, RowCount(page)));
        Assert.Equal(10, settings.Value(20));
        Assert.Equal([(20, 10)], settings.CompletedWrites);
        Assert.Single(snackbar.ShownSnackbars);
    }

    /// <summary>Начавшаяся запись 20 и принятое 10 завершаются устойчивым хранилищем 10.</summary>
    [Fact]
    public async Task StartedTwentyThenTenPersistsTenAfterReopening()
    {
        var settings = new PersonPageSizeSettingsSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        settings.DelayNextSave(started, release);
        var responses = new Queue<ScriptEntry>([Page(45, 30), Page(45, 20), Page(45, 10), Page(45, 10)]);
        await using var ctx = PersonSearchFormTests.RenderPageWithResponders(
            "http://localhost/Persons/Search?execute=1&clid=20&PersonType=1", out var page, out _, out _, 30,
            command => RespondSearch(command, responses), settings.Respond);
        page.WaitForAssertion(() => Assert.Equal(30, RowCount(page)));
        var first = await StartPageSize(page, 20);
        await started.Task.WaitAsync(Wait);
        var second = await StartPageSize(page, 10);
        release.TrySetResult();
        await first.WaitAsync(Wait);
        await second.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Equal(10, RowCount(page)));
        Assert.Equal(10, settings.Value(20));
        Assert.Equal([(20, 20), (20, 10)], settings.CompletedWrites);

        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Persons/Search?execute=1&clid=20"));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        page.WaitForAssertion(() => Assert.Equal(10, Numeric(page).Instance.Value));
        Assert.Equal(10, RowCount(page));
        Assert.Equal(10, settings.Value(20));
    }

    private static ScriptEntry RespondSearch(DbCommand command, Queue<ScriptEntry> responses)
    {
        Assert.Contains("EXEC dbo.sp_Лица_Поиск", command.CommandText);
        Assert.NotEmpty(responses);
        return responses.Dequeue();
    }

    private static int RowCount(IRenderedComponent<PersonHome> page) => page.FindAll("#persons-search-grid tbody tr").Count;

    private static IRenderedComponent<MudNumericField<int>> Numeric(IRenderedComponent<PersonHome> page) =>
        page.FindComponent<MudNumericField<int>>();

    private static async Task<Task> StartPageSize(IRenderedComponent<PersonHome> page, int size)
    {
        var numeric = Numeric(page);
        Task? pending = null;
        await numeric.InvokeAsync(() => { pending = numeric.Instance.ValueChanged.InvokeAsync(size); });
        return pending!;
    }

    private static ScriptEntry Page(int total, int count) => PersonSearchR4PageSearch.Page(total,
        Enumerable.Range(1, count).Select(id => (id, $"Лицо {id:D3}")).ToArray());

    private sealed class ReleaseGuard(TaskCompletionSource release) : IDisposable
    {
        public void Dispose() => release.TrySetResult();
    }
}

/// <summary>Изменяемое хранилище PersonPageSize, разделённое по CLID, с журналом начала и завершения.</summary>
internal sealed class PersonPageSizeSettingsSource
{
    private readonly Dictionary<int, int> _values = new() { [20] = 30, [21] = 15 };
    private TaskCompletionSource? _started;
    private TaskCompletionSource? _release;
    private SqlException? _error;

    internal List<(int Clid, int Value)> StartedWrites { get; } = [];
    internal List<(int Clid, int Value)> CompletedWrites { get; } = [];

    internal int Value(int clid) => _values[clid];

    internal void DelayNextSave(TaskCompletionSource started, TaskCompletionSource release, SqlException? error = null)
    {
        _started = started;
        _release = release;
        _error = error;
    }

    internal void FailNextSave(SqlException error) => _error = error;

    internal ScriptEntry Respond(DbCommand command)
    {
        var parameters = command.Parameters.Cast<DbParameter>().ToDictionary(item => item.ParameterName, item => item.Value);
        if (command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
            return Script.Rows(Script.Row(("КодСотрудника", 3), ("Сотрудник", "Тестов Оператор")));
        if (command.CommandText == SQLQueries.SELECT_ТекущиеРолиДляСотрудника) return Script.Rows();
        if (command.CommandText == SQLQueries.SELECT_PersonPreferences)
        {
            var clid = Convert.ToInt32(parameters["Clid"]);
            return new ScriptEntry
            {
                ReaderFactory = () => new ScriptedDataReader([
                    Script.Row(("Name", "PersonPageSize"), ("Value", Value(clid).ToString()))])
            };
        }
        if (command.CommandText == SQLQueries.INSERT_PersonPreference)
        {
            var clid = Convert.ToInt32(parameters["Clid"]);
            var value = Convert.ToInt32(parameters["Value"]);
            Assert.Equal("PersonPageSize", parameters["Name"]);
            StartedWrites.Add((clid, value));
            var response = new ScriptEntry
            {
                AffectedRows = 1,
                Started = _started,
                Release = _release,
                IgnoreCancellation = true,
                Exception = _error,
                SetNonQueryOutputs = _ =>
                {
                    _values[clid] = value;
                    CompletedWrites.Add((clid, value));
                }
            };
            _started = null;
            _release = null;
            _error = null;
            return response;
        }
        Assert.Fail($"Неожиданная DS_user команда: {command.CommandText}");
        return null!;
    }
}
