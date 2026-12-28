using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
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
        await using var ctx = RenderWithMenu(out var page, out _,
            Access(7, 2), Script.Rows(Section(7, "<script>alert(1)</script>"), Section(8, "Info")),
            Script.Rows(Context(1, 7, "неизвестное"), Context(2, 8, "известное")), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Неподдерживаемое представление", page.Markup));
        Assert.Contains("&lt;script&gt;", page.Markup);
        Assert.DoesNotContain("<script", page.Markup);
        Assert.DoesNotContain("неизвестное</", page.Markup);
        Assert.Contains("известное</", page.Markup);
        await Invoke(page, "PrintAsync");
        var html = Assert.Single(ctx.JSInterop.Invocations["window.print"]).Arguments[0]?.ToString();
        Assert.NotNull(html);
        Assert.DoesNotContain("неизвестное", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("известное", html);
    }

    /// <summary>Скрыты пустые разделы, в том числе вторая вкладка с общим набором связей.</summary>
    [Fact]
    public async Task EmptyTabsAreOmittedAfterRowFiltering()
    {
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7, "Info"), Section(8, "Props"), Section(9, "Stores"),
                Section(11, "LinksEmpls"), Section(12, "LinksEmpls"), Section(13, "Contacts")),
            Script.Rows(Context(1, 11, "Работник")), Access(7, 2), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Работник", page.Markup));
        Assert.Equal("11", Assert.Single(page.FindAll("[data-section-id]")).GetAttribute("data-section-id"));
        Assert.DoesNotContain("Нет данных.", page.Markup);
    }

    /// <summary>Обновление удаляет последнюю строку только своей секции и сохраняет соседнюю.</summary>
    [Fact]
    public async Task RefreshKeepsOtherSections()
    {
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7), Section(8)), Script.Rows(Context(1, 7, "старая"), Context(2, 8, "соседняя")),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(3, 7, "новая")));
        page.WaitForAssertion(() => Assert.Contains("соседняя", page.Markup));
        await Invoke(page, "RefreshAsync", 7);
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-section-id='7']")));
        Assert.DoesNotContain("старая", page.Markup);
        Assert.Contains("соседняя", page.Markup);
        await Invoke(page, "RefreshAsync", 7);
        Assert.Contains("новая", page.Find("[data-section-id='7']").TextContent);
        Assert.Contains("соседняя", page.Find("[data-section-id='8']").TextContent);
    }

    /// <summary>Обновление применяет новые пороги и Verified, не сохраняя закрытые строки.</summary>
    [Fact]
    public async Task RefreshUsesNewThresholdAndVerified()
    {
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7, null, 1)), Script.Rows(Context(1, 7, "исходная")),
            Access(7, 2, false), Script.Rows(Section(7, null, 3)), Script.Rows(Context(2, 7, "закрытая")),
            Access(7, 2, false), Script.Rows(Section(7, null, 3)), Script.Rows(Context(2, 7, "закрытая")));
        page.WaitForAssertion(() => Assert.Contains("исходная", page.Markup));
        await Invoke(page, "RefreshAsync", 7);
        page.WaitForAssertion(() => Assert.Contains("Раздел недоступен.", page.Markup));
        Assert.DoesNotContain("закрытая", page.Markup);
    }

    /// <summary>Переход 3→1 при частичном обновлении пересчитывает все секции и сохраняет их раскрытие.</summary>
    [Fact]
    public async Task AccessLevelChangeReloadsAllSectionsAndKeepsExpansion()
    {
        var preferences = PersonEditorPreferences.Default with { SectionsJ = "7,8" };
        await using var ctx = Render(out var page, out var connection, preferences, 20, 1,
            Access(7, 3), Script.Rows(Section(7), Section(8, min: 2)),
            Script.Rows(Context(1, 7, "прежняя семь"), Context(2, 8, "прежняя восемь")),
            Access(7, 1), Script.Rows(Section(7)), Script.Rows(Context(3, 7, "новая семь")),
            Access(7, 1), Script.Rows(Section(7), Section(8, min: 2)),
            Script.Rows(Context(3, 7, "новая семь"), Context(4, 8, "скрытая восемь")));
        page.WaitForAssertion(() => Assert.Contains("прежняя восемь", page.Markup));
        await Invoke(page, "RefreshAsync", 7);
        page.WaitForAssertion(() => Assert.Contains("новая семь", page.Markup));
        Assert.DoesNotContain("прежняя восемь", page.Markup);
        Assert.DoesNotContain("скрытая восемь", page.Markup);
        Assert.Contains("Раздел недоступен", page.Find("[data-section-id='8']").TextContent);
        Assert.Equal(9, connection.CommandLog.Count);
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

    /// <summary>Настройки применяются до первого контекста; пустой набор не раскрывается и не записывается.</summary>
    [Fact]
    public async Task PreferencesRestoreBeforeFirstReadWithoutWrite()
    {
        var preferences = PersonEditorPreferences.Default with { DateOld = 2, ShowChanged = true, SectionsJ = "7" };
        await using var ctx = Render(out var page, out var connection, preferences, 20, 1,
            Access(7, 2), Script.Rows(Section(7), Section(8)),
            Script.Rows(Context(1, 7, "семь"), Context(2, 8, "восемь")));
        page.WaitForAssertion(() => Assert.Contains("семь", page.Markup));
        Assert.DoesNotContain("восемь", page.Markup);
        Assert.Equal((byte)2, connection.ParameterLog[2]["DateOld"]);
        Assert.Equal(3, connection.CommandLog.Count);
    }

    /// <summary>Пустой набор физического лица независим; скрытые ID сохраняются при переключении.</summary>
    [Fact]
    public async Task NaturalEmptySectionsSaveOnlyNaturalMaskAndKeepHiddenIds()
    {
        var preferences = PersonEditorPreferences.Default with { SectionsJ = "7,99", SectionsN = "" };
        await using var ctx = Render(out var page, out var connection, preferences, 21, 2,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "скрыто")), Script.NonQuery());
        page.WaitForAssertion(() => Assert.DoesNotContain("скрыто", page.Markup));
        await Invoke(page, "Toggle", 7);
        var write = Assert.Single(connection.ParameterLog, parameters => parameters.ContainsKey("Name"));
        Assert.Equal("PersonDSectionsN", write["Name"]);
        Assert.Equal("7", write["Value"]);
        Assert.Equal(21, write["Clid"]);

        await using var second = Render(out var legal, out var legalConnection, preferences, 21, 1,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "открыто")), Script.NonQuery());
        legal.WaitForAssertion(() => Assert.Contains("открыто", legal.Markup));
        await Invoke(legal, "Toggle", 7);
        Assert.Equal("99", legalConnection.ParameterLog.Last()["Value"]);
        Assert.Equal("PersonDSectionsJ", legalConnection.ParameterLog.Last()["Name"]);
    }

    /// <summary>Свёрнутая секция остаётся свёрнутой после её обновления и общего возврата редактора.</summary>
    [Fact]
    public async Task CollapsedSectionSurvivesRefreshAndReload()
    {
        var preferences = PersonEditorPreferences.Default with { SectionsJ = "7,8" };
        await using var ctx = Render(out var page, out _, preferences, 20, 1,
            Access(7, 2), Script.Rows(Section(7), Section(8)),
            Script.Rows(Context(1, 7, "семь"), Context(2, 8, "восемь")), Script.NonQuery(),
            Access(7, 2), Script.Rows(Section(8)), Script.Rows(Context(3, 8, "обновлено")),
            Access(7, 2), Script.Rows(Section(7), Section(8)),
            Script.Rows(Context(4, 7, "семья"), Context(5, 8, "возврат")));
        page.WaitForAssertion(() => Assert.Contains("восемь", page.Markup));
        await Invoke(page, "Toggle", 8);
        await Invoke(page, "RefreshAsync", 8);
        Assert.DoesNotContain("обновлено", page.Markup);
        await Invoke(page, "ReloadAsync");
        page.WaitForAssertion(() => Assert.Contains("семья", page.Markup));
        Assert.DoesNotContain("возврат", page.Markup);
    }

    /// <summary>Каждый осознанный режим 0→1→2→0 сохраняет только PersonDateOld.</summary>
    [Fact]
    public async Task HistorySequencePersistsEachSelectedMode()
    {
        await using var ctx = Render(out var page, out var connection, PersonEditorPreferences.Default, 20, 1,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "ноль")),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(2, 7, "один")), Script.NonQuery(),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(3, 7, "два")), Script.NonQuery(),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(4, 7, "снова ноль")), Script.NonQuery());
        page.WaitForAssertion(() => Assert.Contains("ноль", page.Markup));
        await Invoke(page, "ChangeHistoryAsync", 1);
        await Invoke(page, "ChangeHistoryAsync", 2);
        await Invoke(page, "ChangeHistoryAsync", 0);
        var writes = connection.ParameterLog.Where(parameters => parameters.ContainsKey("Name")).ToArray();
        Assert.Equal(["PersonDateOld", "PersonDateOld", "PersonDateOld"], writes.Select(parameters => parameters["Name"]));
        Assert.Equal(["1", "2", "0"], writes.Select(parameters => parameters["Value"]));
        Assert.All(writes, parameters => Assert.Equal(20, parameters["Clid"]));
    }

    /// <summary>Сохранения сериализуются, а последний выбор записывается после ранее начатой операции.</summary>
    [Fact]
    public async Task RapidPreferenceChangesKeepLatestChoice()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new ScriptEntry { AffectedRows = 1, Started = started, Release = release };
        await using var ctx = Render(out var page, out var connection, PersonEditorPreferences.Default, 20, 1,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "начальная")), delayed,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(2, 7, "история")), Script.NonQuery());
        page.WaitForAssertion(() => Assert.Contains("начальная", page.Markup));
        var first = await Start(page, "ToggleChangesAsync");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = await Start(page, "ChangeHistoryAsync", 1);
        release.TrySetResult();
        await first;
        await second;
        var writes = connection.ParameterLog.Where(parameters => parameters.ContainsKey("Name")).ToArray();
        Assert.Equal(["PersonChange", "PersonDateOld"], writes.Select(parameters => parameters["Name"]));
        Assert.Equal("1", writes[^1]["Value"]);
        Assert.Contains("история", page.Markup);
    }

    /// <summary>Сбой записи настройки не повторяет чтение и не скрывает успешное досье.</summary>
    [Fact]
    public async Task SettingsFailureDoesNotRepeatBusinessRead()
    {
        await using var ctx = Render(out var page, out var connection, PersonEditorPreferences.Default, 20, 1,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "сохранено")),
            Script.Error(SqlExceptionFactory.Create(547, "settings rejected")));
        page.WaitForAssertion(() => Assert.Contains("сохранено", page.Markup));
        await Invoke(page, "ToggleChangesAsync");
        Assert.Equal(4, connection.CommandLog.Count);
        Assert.Contains("сохранено", page.Markup);
    }

    /// <summary>После частичного отказа исходный снимок содержит только подтверждённые поля; следующий выбор повторяет лишь долг.</summary>
    [Fact]
    public async Task PartialSettingsFailureRetriesOnlyUnconfirmedValues()
    {
        var error = SqlExceptionFactory.Create(547, "settings rejected");
        await using var ctx = Render(out var page, out var connection, PersonEditorPreferences.Default, 20, 1,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "начальная")), Script.Error(error),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(2, 7, "один")), Script.NonQuery(), Script.Error(error),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(3, 7, "два")), Script.NonQuery(), Script.NonQuery(),
            Script.NonQuery());
        page.WaitForAssertion(() => Assert.Contains("начальная", page.Markup));
        await Invoke(page, "ToggleChangesAsync");
        await Invoke(page, "ChangeHistoryAsync", 1);
        await Invoke(page, "ChangeHistoryAsync", 2);
        await Invoke(page, "ToggleChangesAsync");
        var writes = connection.ParameterLog.Where(parameters => parameters.ContainsKey("Name")).ToArray();
        Assert.Equal(["PersonChange", "PersonDateOld", "PersonChange", "PersonDateOld", "PersonChange", "PersonChange"],
            writes.Select(parameters => parameters["Name"]));
        Assert.Equal("0", writes[^1]["Value"]);
        Assert.Equal(6, connection.CommandLog.Count(command => command.Contains("INSERT", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Печать использует экранные подписи и значения без служебной разметки контактов.</summary>
    [Fact]
    public async Task PrintUsesDisplayFormattingForContactsDatesAndHtml()
    {
        await using var ctx = Render(out var page, out _,
            Access(7, 2), Script.Rows(Section(7, "Info"), Section(8, "Props"), Section(9, "Contacts")),
            Script.Rows(
                Script.Row(("Код", 1), ("Надпись", "КОРСЧЕТ"), ("Поле", "<b>Bank &amp; Co</b>"), ("КодВкладки", 7),
                    ("Ссылка", 0), ("ТекстСсылки", null), ("Порядок", 1), ("КодСотрудникаКтоИзменил", null)),
                Script.Row(("Код", 2), ("Надпись", "Дата@"), ("Поле", "2024-01-01#2050-01-01"), ("КодВкладки", 8),
                    ("Ссылка", 0), ("ТекстСсылки", null), ("Порядок", 2), ("КодСотрудникаКтоИзменил", null)),
                Script.Row(("Код", 3), ("Надпись", "Рабочий"), ("Поле", "доб. 17"), ("КодВкладки", 9),
                    ("Ссылка", 0), ("ТекстСсылки", "Синтетический контакт\u001F74951234567"), ("Порядок", 20),
                    ("КодСотрудникаКтоИзменил", 4))),
            Access(7, 2), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Bank &amp; Co", page.Markup));
        var method = page.Instance.GetType().GetMethod("BuildPrintHtml",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var html = (string)method.Invoke(page.Instance, null)!;
        Assert.Contains("Корреспондентский счёт", html);
        Assert.Contains("Bank &amp; Co", html);
        Assert.DoesNotContain("&lt;b&gt;", html);
        Assert.Contains("С 01.01.2024", html);
        Assert.DoesNotContain("Дата@", html);
        Assert.DoesNotContain("2024-01-01#", html);
        Assert.True(html.Contains("Синтетический контакт", StringComparison.Ordinal), html);
        Assert.Contains("Телефон: 74951234567", html);
        Assert.Contains("доб. 17", html);
        Assert.DoesNotContain('\u001F', html);
    }

    /// <summary>Печать исключает скрытую ссылку и недоступный раздел, но сохраняет видимую ссылку.</summary>
    [Fact]
    public async Task PrintOmitsHiddenLinksAndUnavailableSection()
    {
        await using var ctx = RenderWithMenu(out var page, out _,
            Access(7, 1), Script.Rows(Section(7, "Links"), Section(9, "Props", 3)),
            Script.Rows(
                Script.Row(("Код", 1), ("Надпись", "Поле"), ("Поле", "row-visible"), ("КодВкладки", 7),
                    ("Ссылка", 0), ("ТекстСсылки", "hidden-zero"), ("Порядок", 1), ("КодСотрудникаКтоИзменил", null)),
                Script.Row(("Код", 2), ("Надпись", "Поле"), ("Поле", "row-positive"), ("КодВкладки", 7),
                    ("Ссылка", 42), ("ТекстСсылки", "visible-link"), ("Порядок", 2), ("КодСотрудникаКтоИзменил", null)),
                Script.Row(("Код", 3), ("Надпись", "Поле"), ("Поле", "denied-row"), ("КодВкладки", 9),
                    ("Ссылка", 0), ("ТекстСсылки", null), ("Порядок", 3), ("КодСотрудникаКтоИзменил", null))),
            Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("row-positive", page.Markup));
        await Invoke(page, "PrintAsync");
        var html = Assert.Single(ctx.JSInterop.Invocations["window.print"]).Arguments[0]?.ToString();
        Assert.NotNull(html);
        Assert.Contains("visible-link", html);
        Assert.Contains("row-positive", html);
        Assert.DoesNotContain("hidden-zero", html);
        Assert.DoesNotContain("denied-row", html);
        Assert.DoesNotContain("Раздел 9", html);
        Assert.DoesNotContain("Раздел недоступен", html);
    }

    /// <summary>Печать Props не добавляет LinkText, которого нет на экране даже при положительном Link.</summary>
    [Fact]
    public async Task PrintOmitsHiddenLinkTextInProps()
    {
        await using var ctx = RenderWithMenu(out var page, out _,
            Access(7, 2), Script.Rows(Section(7, "Props")),
            Script.Rows(Script.Row(("Код", 1), ("Надпись", "Поле"), ("Поле", "видно"), ("КодВкладки", 7),
                ("Ссылка", 42), ("ТекстСсылки", "hidden-positive-props"), ("Порядок", 1), ("КодСотрудникаКтоИзменил", null))),
            Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("видно", page.Markup));
        Assert.DoesNotContain("hidden-positive-props", page.Markup);
        await Invoke(page, "PrintAsync");
        var html = Assert.Single(ctx.JSInterop.Invocations["window.print"]).Arguments[0]?.ToString();
        Assert.NotNull(html);
        Assert.Contains("видно", html);
        Assert.DoesNotContain("hidden-positive-props", html);
    }

    /// <summary>Печать Links и LinksEmpls не раскрывает Caption, которого нет на экране.</summary>
    [Theory]
    [InlineData("Links")]
    [InlineData("LinksEmpls")]
    public async Task PrintOmitsHiddenCaptionInLinks(string view)
    {
        await using var ctx = RenderWithMenu(out var page, out _,
            Access(7, 2), Script.Rows(Section(7, view)),
            Script.Rows(Script.Row(("Код", 1), ("Надпись", "Скрытая подпись"), ("Поле", "row-visible"), ("КодВкладки", 7),
                ("Ссылка", 42), ("ТекстСсылки", "visible-link"), ("Порядок", 1), ("КодСотрудникаКтоИзменил", null))),
            Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("row-visible", page.Markup));
        Assert.DoesNotContain("Скрытая подпись", page.Markup);
        await Invoke(page, "PrintAsync");
        var html = Assert.Single(ctx.JSInterop.Invocations["window.print"]).Arguments[0]?.ToString();
        Assert.NotNull(html);
        Assert.Contains("visible-link", html);
        Assert.Contains("row-visible", html);
        Assert.DoesNotContain("Скрытая подпись", html);
    }

    /// <summary>Удаление досье отменяет активную печатную сессию перед сменой лица.</summary>
    [Fact]
    public async Task DisposeCancelsActivePrintSession()
    {
        var ctx = RenderWithMenu(out var page, out _,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "начальная")), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("начальная", page.Markup));
        await Invoke(page, "PrintAsync");
        Assert.Single(ctx.JSInterop.Invocations["window.print"]);
        await ctx.DisposeAsync();
        Assert.Single(ctx.JSInterop.Invocations["personsDossierPrint.cancel"]);
    }

    /// <summary>Отсутствие печатаемых строк не вызывает системную печать пустого листа.</summary>
    [Fact]
    public async Task PrintSkipsEmptyDossier()
    {
        await using var ctx = RenderWithMenu(out var page, out _,
            Access(7, 2), Script.Rows(), Script.Rows());
        page.WaitForElement("[role=menubar] button[title='Лицо']");
        await Invoke(page, "PrintAsync");
        Assert.Empty(ctx.JSInterop.Invocations["window.print"]);
    }

    /// <summary>Печать недоступна, пока хотя бы одна секция обновляется.</summary>
    [Fact]
    public async Task PrintWaitsForSectionRefresh()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new ScriptEntry { Rows = Script.Rows(Context(2, 7, "обновлённая")).Rows,
            Started = started, Release = release };
        await using var ctx = RenderWithMenu(out var page, out _,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "начальная")), Script.Rows(),
            Access(7, 2), Script.Rows(Section(7)), delayed,
            Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"), ("Employee", "Browser04"), ("КодЛицаЗаказчика", 1))),
            Script.Rows(), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("начальная", page.Markup));
        var refresh = await Start(page, "RefreshAsync", 7);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Invoke(page, "PrintAsync");
        Assert.Empty(ctx.JSInterop.Invocations["window.print"]);
        release.SetResult();
        await refresh;
        await Invoke(page, "PrintAsync");
        Assert.Single(ctx.JSInterop.Invocations["window.print"]);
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
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, args)!);
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, params ScriptEntry[] scripts) =>
        Render(out page, out connection, null, 0, 1, scripts);

    private static BunitContext RenderWithMenu(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, params ScriptEntry[] scripts) =>
        Render(out page, out connection, null, 0, 1, true, scripts);

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, PersonEditorPreferences? preferences, int clid, int personType,
        params ScriptEntry[] scripts) => Render(out page, out connection, preferences, clid, personType, false, scripts);

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, PersonEditorPreferences? preferences, int clid, int personType, bool showMainMenu,
        params ScriptEntry[] scripts)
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
        ctx.Services.AddSingleton(new DbManager("Server=persons", errors, () => scripted));
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, personType)
            .Add(component => component.CurrentUser, new Employee { Id = 4 })
            .Add(component => component.Preferences, preferences)
            .Add(component => component.Clid, clid)
            .Add(component => component.ShowMainMenu, showMainMenu));
        return ctx;
    }

    private static ScriptEntry Access(int id, int level, bool verified = true) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", verified)));
    private static Dictionary<string, object?> Section(int id, string? view = null, int min = 0) => Script.Row(
        ("Id", id), ("PersonType", 1), ("ViewName", view), ("Caption", $"Раздел {id}"),
        ("MinLevelChecked", min), ("MinLevelNotChecked", min));
    private static Dictionary<string, object?> Context(int id, int tab, string text) => Script.Row(
        ("Код", id), ("Надпись", "Поле"), ("Поле", text), ("КодВкладки", tab), ("Порядок", id));

    /// <summary>S7. Даже при игнорировании отмены следующий режим остаётся владельцем раскрытия.</summary>
    [Fact]
    public async Task Pe062LateHistoryThenExpand()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new ScriptEntry { Rows = Script.Rows(Context(2, 7, "прежняя история")).Rows,
            Started = started, Release = release, IgnoreCancellation = true };
        await using var ctx = Render(out var page, out var db,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(1, 7, "начальная")),
            Access(7, 2), Script.Rows(Section(7)), delayed,
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(3, 7, "режим два")),
            Access(7, 2), Script.Rows(Section(7)), Script.Rows(Context(4, 7, "финальная")));
        page.WaitForAssertion(() => Assert.Contains("начальная", page.Markup));
        var first = Invoke(page, "ChangeHistoryAsync", 1);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = Invoke(page, "ChangeHistoryAsync", 2);
        try
        {
            await page.InvokeAsync(() => { });
            Assert.False(second.IsCompleted);
            Assert.DoesNotContain("прежняя история", page.Markup);
        }
        finally { release.SetResult(); }
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        page.WaitForAssertion(() => Assert.Contains("режим два", page.Markup));
        Assert.DoesNotContain("прежняя история", page.Markup);
        Assert.Equal(2, Convert.ToInt32(db.ParameterLog.Last(x => x.ContainsKey("DateOld"))["DateOld"]));
        await page.Find("button[aria-label='Показать или скрыть раздел']").ClickAsync();
        Assert.DoesNotContain("режим два", page.Markup);
        await page.Find("button[aria-label='Показать или скрыть раздел']").ClickAsync();
        Assert.Contains("режим два", page.Markup);
        await Invoke(page, "ChangeHistoryAsync", 0);
        page.WaitForAssertion(() => Assert.Contains("финальная", page.Markup));
        await page.Find("button[aria-label='Показать или скрыть раздел']").ClickAsync();
        Assert.DoesNotContain("финальная", page.Markup);
        await page.Find("button[aria-label='Показать или скрыть раздел']").ClickAsync();
        Assert.Contains("финальная", page.Markup);
        Assert.DoesNotContain("прежняя история", page.Markup);
    }
}
