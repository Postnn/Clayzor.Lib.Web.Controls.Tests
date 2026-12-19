using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P12: секции, история и обновление досье.</summary>
public sealed class PersonDossierP12Tests
{
    /// <summary>Инициализирует сопоставления сущностей.</summary>
    public PersonDossierP12Tests() => DapperColumnMapper.Initialize();

    /// <summary>Секции имеют порядок 7–10, 5, 6; процедура получает версию 1 и DateOld.</summary>
    [Fact]
    public async Task SectionsUseLegacyOrderAndProcedureParameters()
    {
        using var connection = new ScriptedConnection(new([
            Access(7, 2),
            Script.Rows(Section(5), Section(6), Section(7), Section(8), Section(9), Section(10)),
            Script.Rows(Context(1, 5, "пять"), Context(2, 7, "семь"))
        ]), false);
        using var db = new DbManager("Server=persons", null, () => connection);
        var snapshot = await PersonDossierData.ReadAsync(db, 7, 1, 2);
        Assert.Equal([7, 8, 9, 10, 5, 6], snapshot.Sections.Select(item => item.Definition.Id));
        Assert.Equal(2, snapshot.DateOld);
        var parameters = connection.ParameterLog[2];
        Assert.Equal(7, parameters["КодЛица"]);
        Assert.Equal((byte)1, parameters["Версия"]);
        Assert.Equal((byte)2, parameters["DateOld"]);
        Assert.Equal(3, parameters.Count);
    }

    /// <summary>При потере доступа обновление не читает контекст и не оставляет старые строки.</summary>
    [Fact]
    public async Task RefreshRechecksAccess()
    {
        using var connection = new ScriptedConnection(new([Access(7, 0)]), false);
        using var db = new DbManager("Server=persons", null, () => connection);
        var snapshot = await PersonDossierData.ReadAsync(db, 7, 1, 1, 7);
        Assert.Empty(snapshot.Sections);
        Assert.Single(connection.CommandLog);
        Assert.Equal(PersonAccessLevel.None, snapshot.Access.Level);
    }

    /// <summary>Неизвестное представление выводится текстом и не создаёт исполняемую разметку.</summary>
    [Fact]
    public async Task UnknownViewNameIsSafeText()
    {
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7, "<script>alert(1)</script>"), Section(8, "Info")),
            Script.Rows(Context(1, 7, "неизвестное"), Context(2, 8, "известное")));
        page.WaitForAssertion(() => Assert.Contains("Неподдерживаемое представление", page.Markup));
        Assert.Contains("&lt;script&gt;", page.Markup);
        Assert.DoesNotContain("<script", page.Markup);
        Assert.DoesNotContain("неизвестное</", page.Markup);
        Assert.Contains("известное</", page.Markup);
    }

    /// <summary>Обновление удаляет последнюю строку только своей секции и сохраняет соседнюю.</summary>
    [Fact]
    public async Task RefreshKeepsOtherSections()
    {
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7), Section(8)), Script.Rows(Context(1, 7, "старая"), Context(2, 8, "соседняя")),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("соседняя", page.Markup));
        await Invoke(page, "RefreshAsync", 7);
        page.WaitForAssertion(() => Assert.Contains("Нет данных.", page.Markup));
        Assert.DoesNotContain("старая", page.Markup);
        Assert.Contains("соседняя", page.Markup);
    }

    /// <summary>Обновление применяет новые пороги и Verified, не сохраняя закрытые строки.</summary>
    [Fact]
    public async Task RefreshUsesNewThresholdAndVerified()
    {
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7, null, 1)), Script.Rows(Context(1, 7, "исходная")),
            Access(7, 2, false), Script.Rows(Section(7, null, 3)), Script.Rows(Context(2, 7, "закрытая")));
        page.WaitForAssertion(() => Assert.Contains("исходная", page.Markup));
        await Invoke(page, "RefreshAsync", 7);
        page.WaitForAssertion(() => Assert.Contains("Раздел недоступен.", page.Markup));
        Assert.DoesNotContain("закрытая", page.Markup);
    }

    /// <summary>Последовательность 1→2→0 отменяет прежние запросы и не возвращает их строки.</summary>
    [Fact]
    public async Task HistorySequenceDropsStaleResults()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new ScriptEntry { Rows = Script.Rows(Context(2, 7, "прежняя история")).Rows, Started = started, Release = release };
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "начальная")),
            Access(7, 2), Script.Rows(Section(7)), delayed,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(3, 7, "режим два")),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(4, 7, "финальная")));
        page.WaitForAssertion(() => Assert.Contains("начальная", page.Markup));
        var first = Invoke(page, "ChangeHistoryAsync", 1);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Invoke(page, "ChangeHistoryAsync", 2);
        await Invoke(page, "ChangeHistoryAsync", 0);
        await first;
        page.WaitForAssertion(() => Assert.Contains("финальная", page.Markup));
        Assert.DoesNotContain("прежняя история", page.Markup);
        Assert.DoesNotContain("режим два", page.Markup);
        release.TrySetCanceled();
    }

    /// <summary>Finally прежнего запроса не удаляет регистрацию нового запроса той же секции.</summary>
    [Fact]
    public async Task OldRefreshFinallyKeepsNewRegistration()
    {
        var startedA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayedA = new ScriptEntry { Rows = Script.Rows(Context(1, 7, "A")).Rows, Started = startedA, Release = releaseA };
        var delayedB = new ScriptEntry { Rows = Script.Rows(Context(2, 7, "B")).Rows, Started = startedB, Release = releaseB };
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(0, 7, "начальная")),
            Access(7, 2), Script.Rows(Section(7)), delayedA,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(3, 7, "история")),
            Access(7, 2), Script.Rows(Section(7)), delayedB);
        page.WaitForAssertion(() => Assert.Contains("начальная", page.Markup));
        var taskA = await Start(page, "RefreshAsync", 7);
        await startedA.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Invoke(page, "ChangeHistoryAsync", 1);
        var taskB = await Start(page, "RefreshAsync", 7);
        await startedB.Task.WaitAsync(TimeSpan.FromSeconds(2));
        releaseA.TrySetCanceled();
        await taskA;
        Assert.True(RefreshRegistrations(page).ContainsKey(7));
        Assert.False(RefreshRegistrations(page)[7].IsCancellationRequested);
        RefreshRegistrations(page)[7].Cancel();
        await taskB;
        Assert.Empty(RefreshRegistrations(page));
    }

    private static Dictionary<int, CancellationTokenSource> RefreshRegistrations(IRenderedComponent<PersonDossierSections> page) =>
        (Dictionary<int, CancellationTokenSource>)page.Instance.GetType().GetField("_refreshes",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;

    private static async Task<Task> Start(IRenderedComponent<PersonDossierSections> page, string name, params object[] args)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Task? operation = null;
        await page.InvokeAsync(() => { operation = (Task)method.Invoke(page.Instance, args)!; });
        return operation!;
    }

    private static async Task Invoke(IRenderedComponent<PersonDossierSections> page, string name, params object[] args)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, args)!);
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), false);
        var scripted = connection;
        var errors = new ClayErrorService();
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => scripted));
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, 1)
            .Add(component => component.ShowMainMenu, false));
        return ctx;
    }

    private static ScriptEntry Access(int id, int level, bool verified = true) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", verified)));
    private static Dictionary<string, object?> Section(int id, string? view = null, int min = 0) => Script.Row(
        ("Id", id), ("PersonType", 1), ("ViewName", view), ("Caption", $"Раздел {id}"),
        ("MinLevelChecked", min), ("MinLevelNotChecked", min));
    private static Dictionary<string, object?> Context(int id, int tab, string text) => Script.Row(
        ("Код", id), ("Надпись", "Поле"), ("Поле", text), ("КодВкладки", tab), ("Порядок", id));
}
