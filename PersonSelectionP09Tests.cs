using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.Persons;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P09: простой выбор, подсказка, доступ и устаревшие ответы.</summary>
public sealed class PersonSelectionP09Tests
{
    /// <summary>Инициализирует сопоставление русских имён колонок.</summary>
    public PersonSelectionP09Tests() => Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();

    /// <summary>Десятый результат ограничивает выдачу и включает HasMore, все фильтры параметризованы.</summary>
    [Fact]
    public async Task SimpleSelectFiltersAndLimitsResults()
    {
        var connection = new ScriptedConnection(new([
            Script.Rows(Enumerable.Range(1, 10).Select(id => Script.Row(("КодЛица", id), ("Кличка", $"Лицо {id}"))).ToArray()),
            Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var filter = new PersonSimpleSearchFilter
        {
            StartsWith = true, Ids = [1, 2], NotIds = [3], PersonTypes = [1], IsState = false,
            IsChecked = true, IsBank = false, Inns = ["123"], NotInns = ["456"],
            TerritoryIds = [7], NotTerritoryIds = [8], BusinessProjectIds = [20], NotBusinessProjectIds = [21]
        };
        var source = new PersonSimpleSelectDataSource(db, filter);
        var result = await source.SearchAsync(new() { SearchText = "А", Limit = 9 });

        Assert.Equal(9, result.Items.Count);
        Assert.True(result.HasMore);
        var sql = connection.CommandLog[0];
        foreach (var column in new[] { "КодЛица", "ТипЛица", "ГосОрганизация", "Проверено", "БИК", "ИНН", "КодТерритории", "КодБизнесПроекта" })
            Assert.Contains(column, sql);
        Assert.Contains("НазваниеRL LIKE", sql);
        var bound = connection.ParameterLog[0];
        Assert.Equal("А", bound["SearchWord0"]);
        Assert.Equal(10, bound["LimitPlusOne"]);
        Assert.Equal(1, bound["КодЛицаIds1"]);
        Assert.Equal(2, bound["КодЛицаIds2"]);
        Assert.Equal(3, bound["КодЛицаNotIds1"]);
        Assert.Equal(1, bound["ТипЛицаIds1"]);
        Assert.Equal("123", bound["ИННValues1"]);
        Assert.Equal("456", bound["ИННNotValues1"]);
        Assert.Equal(7, bound["КодТерриторииIds1"]);
        Assert.Equal(8, bound["КодТерриторииNotIds1"]);
        Assert.Equal(20, bound["КодБизнесПроектаIds1"]);
        Assert.Equal(21, bound["КодБизнесПроектаNotIds1"]);
        Assert.Null(await source.GetByIdAsync(99));
        Assert.Equal(2, connection.CommandLog.Count);
        Assert.DoesNotContain("@Search", connection.CommandLog[1]);
        Assert.False(connection.ParameterLog[1].ContainsKey("Search"));
        Assert.Equal(99, connection.ParameterLog[1]["Id"]);
    }

    /// <summary>Ровно Limit строк не создают ложний признак продолжения.</summary>
    [Fact]
    public async Task SimpleSelectExactLimitHasNoMore()
    {
        var connection = new ScriptedConnection(new([
            Script.Rows(Enumerable.Range(1, 9).Select(id => Script.Row(("КодЛица", id), ("Кличка", $"Лицо {id}"))).ToArray())]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var source = new PersonSimpleSelectDataSource(db);
        var result = await source.SearchAsync(new() { SearchText = "", Limit = 9 });
        Assert.Equal(9, result.Items.Count);
        Assert.False(result.HasMore);
    }

    /// <summary>Восстановление разрешает included ID, отклоняет excluded ID и не добавляет текстовый фильтр.</summary>
    [Fact]
    public async Task SimpleSelectGetByIdKeepsRestrictionsWithoutSearch()
    {
        var connection = new ScriptedConnection(new([
            Script.Rows(Script.Row(("КодЛица", 7), ("Кличка", "Разрешённое"))),
            Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var source = new PersonSimpleSelectDataSource(db, new()
        {
            Ids = [7, 8], NotIds = [8], PersonTypes = [1], TerritoryIds = [188],
            BusinessProjectIds = [20], Inns = ["123"], IsState = false, IsChecked = true, IsBank = false
        });

        Assert.Equal(7, (await source.GetByIdAsync(7))?.Id);
        Assert.Null(await source.GetByIdAsync(8));
        Assert.Equal(2, connection.CommandLog.Count);
        foreach (var sql in connection.CommandLog)
        {
            Assert.DoesNotContain("НазваниеRL", sql);
            Assert.DoesNotContain("@Search", sql);
            Assert.Contains("КодЛица = @Id", sql);
            Assert.Contains("КодЛица IN (", sql);
            Assert.Contains("КодЛица NOT IN (", sql);
            Assert.Contains("ТипЛица IN (", sql);
            Assert.Contains("КодТерритории IN (", sql);
            Assert.Contains("КодБизнесПроекта IN (", sql);
            Assert.Contains("ИНН IN (", sql);
            Assert.Contains("ГосОрганизация = 0", sql);
            Assert.Contains("Проверено = 1", sql);
            Assert.Contains("БИК = '' AND SWIFT = ''", sql);
        }
        Assert.Equal(7, connection.ParameterLog[0]["Id"]);
        Assert.Equal(8, connection.ParameterLog[1]["Id"]);
    }

    /// <summary>Пустой разрешающий набор остаётся строгим, а пустой исключающий не запрещает выдачу.</summary>
    [Fact]
    public async Task SimpleSelectEmptySetsKeepTheirDistinctMeaning()
    {
        var connection = new ScriptedConnection(new([
            Script.Rows(),
            Script.Rows(Script.Row(("КодЛица", 7), ("Кличка", "Разрешённое")))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var emptyIncluded = new PersonSimpleSelectDataSource(db, new() { Ids = [] });
        Assert.Empty((await emptyIncluded.SearchAsync(new() { SearchText = "", Limit = 9 })).Items);
        Assert.Contains("1 = 0", connection.CommandLog[0]);

        var emptyExcluded = new PersonSimpleSelectDataSource(db, new() { NotIds = [] });
        Assert.Equal(7, (await emptyExcluded.GetByIdAsync(7))?.Id);
        Assert.Contains("NOT IN", connection.CommandLog[1]);
        Assert.Contains("1 = 0", connection.CommandLog[1]);
    }

    /// <summary>Недопустимый ID отклоняется до создания SQL-команды.</summary>
    [Fact]
    public async Task SimpleSelectRejectsInvalidIdWithoutRead()
    {
        var connection = new ScriptedConnection(new(), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var source = new PersonSimpleSelectDataSource(db);
        foreach (var id in new int?[] { null, 0, -1 })
            Assert.Null(await source.GetByIdAsync(id));
        Assert.Empty(connection.CommandLog);
    }

    /// <summary>Несколько слов ищутся независимо, StartsWith означает начало слова, спецсимволы параметризованы.</summary>
    [Fact]
    public async Task SimpleSelectUsesLegacyWordSearchSemantics()
    {
        Assert.Equal(["Альфа", "Мост", "Most_100", "50%"],
            PersonSimpleLookupData.SearchWords("  Альфа-\r\nМост\u00A0 Most_100  50% "));
        var connection = new ScriptedConnection(new([Script.Rows(), Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var starts = new PersonSimpleSelectDataSource(db, new() { StartsWith = true });
        await starts.SearchAsync(new() { SearchText = "Альфа   Мост", Limit = 9 });
        var startsSql = connection.CommandLog[0];
        Assert.Contains("LIKE '% ' +", startsSql);
        Assert.Equal(2, Regex.Matches(startsSql, "НазваниеRL").Count);
        Assert.Equal("Альфа", connection.ParameterLog[0]["SearchWord0"]);
        Assert.Equal("Мост", connection.ParameterLog[0]["SearchWord1"]);

        var contains = new PersonSimpleSelectDataSource(db);
        await contains.SearchAsync(new() { SearchText = "50%_[x]", Limit = 9 });
        Assert.Contains("LIKE '%' +", connection.CommandLog[1]);
        Assert.Contains("fn_ReplaceKeySymbols(@SearchWord0)", connection.CommandLog[1]);
        Assert.Equal("50%_[x]", connection.ParameterLog[1]["SearchWord0"]);
    }

    /// <summary>Существующий полный источник сохраняет лимит, HasMore и восстановление по ID.</summary>
    [Fact]
    public async Task FullSelectKeepsExistingContract()
    {
        var connection = new ScriptedConnection(new([
            Script.Rows(Enumerable.Range(1, 10).Select(id => Script.Row(("КодЛица", id), ("Кличка", $"Лицо {id}"))).ToArray()),
            Script.Rows(Script.Row(("КодЛица", 7), ("Кличка", "Существующее")))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var source = new PersonSelectDataSource(db);
        var result = await source.SearchAsync(new() { SearchText = "А", Limit = 9 });
        Assert.Equal(9, result.Items.Count);
        Assert.True(result.HasMore);
        var existing = await source.GetByIdAsync(7);
        Assert.Equal("Существующее", existing?.Name);
        Assert.Equal(10, connection.ParameterLog[0]["PersonSelectTop"]);
    }

    /// <summary>Закрытое лицо не раскрывает ни сведения, ни дополнительные запросы.</summary>
    [Fact]
    public async Task InfoStopsAtDeniedAccess()
    {
        var persons = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 0), ("Verified", false)))]), false);
        using var personsDb = new DbManager("Server=persons", null, () => persons);
        using var usersDb = new DbManager("Server=users", null, () => new ScriptedConnection(new(), false));
        var info = await PersonInfoData.ReadAsync(personsDb, usersDb, 7);
        Assert.Null(info);
        Assert.Single(persons.CommandLog);
    }

    /// <summary>Физическое лицо получает контакты, сотрудника, проход и признак логотипа по разрешённым запросам.</summary>
    [Fact]
    public async Task InfoReadsNaturalPersonDetails()
    {
        var persons = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 1), ("Verified", true))),
            Script.Rows(Script.Row(("Id", 7), ("Name", "Физическое лицо"), ("CardType", 2))),
            Script.Rows(Script.Row(("КодТипаКонтакта", 20), ("ТипКонтакта", "Телефон"), ("Контакт", "101"),
                ("НомерМеждународный", "100"), ("Примечание", "внутренний"), ("Порядок", 2)),
                Script.Row(("КодТипаКонтакта", 21), ("ТипКонтакта", "Факс"), ("Контакт", "201"),
                ("НомерМеждународный", "+200"), ("Примечание", ""), ("Порядок", 3))),
            Script.Scalar(1)]), false);
        var users = new ScriptedConnection(new([
            Script.Rows(Script.Row(("Id", 4), ("Name", "Сотрудник"))),
            Script.Rows(Script.Row(("Reader", "Вход"), ("PassedAt", new DateTime(2026, 12, 17, 10, 0, 0)))),
            Script.Rows(Script.Row(("КодТипаКонтакта", 40), ("ТипКонтакта", "Email"), ("Контакт", "user@example.test"),
                ("ТелефонныйНомер", "+999"), ("Примечание", ""), ("Порядок", 1), ("ВСправочнике", true)),
                Script.Row(("КодТипаКонтакта", -1), ("ТипКонтакта", "Вне справочника"), ("Контакт", "102"),
                ("ТелефонныйНомер", "ignored"), ("Примечание", "локальный"), ("Порядок", 4), ("ВСправочнике", false)))]), false);
        using var personsDb = new DbManager("Server=persons", null, () => persons);
        using var usersDb = new DbManager("Server=users", null, () => users);
        var info = await PersonInfoData.ReadAsync(personsDb, usersDb, 7);

        Assert.NotNull(info);
        Assert.True(info.HasLogotypes);
        Assert.Equal("Сотрудник", info.EmployeeName);
        Assert.Equal("Вход", info.LastPassageReader);
        Assert.Equal(4, info.Contacts.Count);
        Assert.Equal("Email", info.Contacts[0].Type);
        Assert.Equal("", info.Contacts[0].PhoneNumber);
        Assert.Equal("+100", info.Contacts[1].PhoneNumber);
        Assert.Equal(20, info.Contacts[1].ContactType);
        Assert.Equal("+200", info.Contacts[2].PhoneNumber);
        Assert.Equal("102", info.Contacts[3].Text);
        Assert.Equal("102", info.Contacts[3].PhoneNumber);
        Assert.Equal(-1, info.Contacts[3].ContactType);
        Assert.False(info.Contacts[3].InDictionary);
        Assert.Equal(7, persons.CommandLog.Count + users.CommandLog.Count);
    }

    /// <summary>Подсказка не выбирает произвольного сотрудника и его проход/контакты при неоднозначной связи.</summary>
    [Fact]
    public async Task InfoSkipsAmbiguousEmployeeDetails()
    {
        var persons = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 1), ("Verified", true))),
            Script.Rows(Script.Row(("Id", 7), ("Name", "Физическое лицо"), ("CardType", 2))),
            Script.Rows(), Script.Scalar(0)]), false);
        var users = new ScriptedConnection(new([
            Script.Rows(Script.Row(("Id", 4), ("Name", "Сотрудник А")), Script.Row(("Id", 5), ("Name", "Сотрудник Б")))]), false);
        using var personsDb = new DbManager("Server=persons", null, () => persons);
        using var usersDb = new DbManager("Server=users", null, () => users);
        var info = await PersonInfoData.ReadAsync(personsDb, usersDb, 7);
        Assert.NotNull(info);
        Assert.Null(info.EmployeeName);
        Assert.Null(info.LastPassageAt);
        Assert.Single(users.CommandLog);
    }

    /// <summary>Подсказка показывает локальные контакты без лишнего номера и скрывает битый логотип.</summary>
    [Fact]
    public async Task HintKeepsContactSemanticsAndHidesBrokenLogo()
    {
        var info = new PersonInfo(7, "Лицо", true, null, null, null, [
            new PersonInfoContact("Email", "user@example.test", "", "", 1, true, 40),
            new PersonInfoContact("Телефон", "101", "+100", "внутренний", 2, true, 20),
            new PersonInfoContact("Вне справочника", "102", "102", "", 3, false, -1)
        ]);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(new DbManager("Server=persons", null, () => new ScriptedConnection(new(), false)));
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", null, () => new ScriptedConnection(new(), false)));
        var popovers = ctx.Render<MudPopoverProvider>();
        var hint = ctx.Render<PersonInfoHint>(builder => builder.Add(x => x.PersonId, 7));
        SetInfo(hint, info);
        var tooltip = hint.FindComponent<MudTooltip>();
        await tooltip.InvokeAsync(() => tooltip.Instance.SetParametersAsync(ParameterView.FromDictionary(
            new Dictionary<string, object> { [nameof(MudTooltip.Visible)] = true })));
        popovers.WaitForAssertion(() => Assert.Contains("101", popovers.Markup));
        Assert.Contains("user@example.test", popovers.Markup);
        Assert.DoesNotContain("+100", popovers.Markup);
        Assert.DoesNotContain("+999", popovers.Markup);
        Assert.Contains("mud-text-secondary", popovers.Markup);
        await popovers.Find("img").TriggerEventAsync("onerror", EventArgs.Empty);
        popovers.WaitForAssertion(() => Assert.Empty(popovers.FindAll("img")));
        SetInfo(hint, info with { HasLogotypes = false, Contacts = [] });
        popovers.WaitForAssertion(() => Assert.Contains("Контакты отсутствуют.", popovers.Markup));
    }

    /// <summary>SQL-сбой отличается от отказа доступа и допускает повторное чтение.</summary>
    [Fact]
    public async Task HintSqlFailureCanRetry()
    {
        var persons = new ScriptedConnection(new([
            Script.Error(SqlExceptionFactory.Create(207, "temporary")),
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 1), ("Verified", true))),
            Script.Rows(Script.Row(("Id", 7), ("Name", "Восстановлено"), ("CardType", 1))),
            Script.Rows(), Script.Scalar(0)]), false);
        using var personsDb = new DbManager("Server=persons", null, () => persons);
        using var usersDb = new DbManager("Server=users", null, () => new ScriptedConnection(new(), false));
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(personsDb);
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        var popovers = ctx.Render<MudPopoverProvider>();
        var hint = ctx.Render<PersonInfoHint>(builder => builder.Add(x => x.PersonId, 7));
        await hint.Find("span").MouseEnterAsync();
        var tooltip = hint.FindComponent<MudTooltip>();
        await tooltip.InvokeAsync(() => tooltip.Instance.SetParametersAsync(ParameterView.FromDictionary(
            new Dictionary<string, object> { [nameof(MudTooltip.Visible)] = true })));
        popovers.WaitForAssertion(() => Assert.Contains("Не удалось загрузить сведения", popovers.Markup));
        await hint.Find("span").MouseEnterAsync();
        hint.WaitForAssertion(() => Assert.Equal("Восстановлено", CurrentInfo(hint)?.Name));
    }

    /// <summary>Полные PNG/JPEG/GIF принимаются; пустые, неизвестные и обрезанные байты отклоняются.</summary>
    [Fact]
    public void ImageFormatsRejectUnknownAndTruncatedData()
    {
        var png = Png();
        Assert.Equal("image/png", ImageType(png));
        Assert.Equal("image/jpeg", ImageType([0xFF, 0xD8, 0xFF, 0x00, 0xFF, 0xD9]));
        Assert.Equal("image/gif", ImageType([.. "GIF89a"u8.ToArray(), 0x3B]));
        Assert.Null(ImageType([]));
        Assert.Null(ImageType([1, 2, 3]));
        Assert.Null(ImageType(png[..^1]));
        Assert.Null(ImageType([0xFF, 0xD8, 0xFF, 0x00]));
        Assert.Null(ImageType([.. "GIF89a"u8.ToArray()]));
    }

    /// <summary>Чтение логотипа повторно проверяет доступ и не использует старое разрешение.</summary>
    [Fact]
    public async Task LogotypeChecksAccessOnEveryRead()
    {
        var png = Png();
        var persons = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 1), ("Verified", true))),
            Script.Rows(Script.Row(("Логотип", png))),
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 0), ("Verified", false)))]), false);
        using var db = new DbManager("Server=persons", null, () => persons);
        Assert.Equal(png, await PersonInfoData.ReadLogotypeAsync(db, 7));
        Assert.Null(await PersonInfoData.ReadLogotypeAsync(db, 7));
        Assert.Equal(3, persons.CommandLog.Count);
    }

    /// <summary>Недоступный сотрудник не раскрывает имя и показывает явное состояние подсказки.</summary>
    [Fact]
    public async Task EmployeeHintHidesUnavailableEmployee()
    {
        var users = new ScriptedConnection(new([Script.Rows()]), false);
        using var usersDb = new DbManager("Server=users", null, () => users);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        var popovers = ctx.Render<MudPopoverProvider>();
        var hint = ctx.Render<EmployeeInfoHint>(builder => builder.Add(x => x.EmployeeId, 7));
        await hint.Find("span").MouseEnterAsync();
        var tooltip = hint.FindComponent<MudTooltip>();
        await tooltip.InvokeAsync(() => tooltip.Instance.SetParametersAsync(ParameterView.FromDictionary(
            new Dictionary<string, object> { [nameof(MudTooltip.Visible)] = true })));
        popovers.WaitForAssertion(() => Assert.Contains("Сведения недоступны", popovers.Markup));
        Assert.Single(users.CommandLog);
    }

    /// <summary>Подсказка сотрудника применяет только ответ текущего EmployeeId.</summary>
    [Fact]
    public async Task EmployeeHintDropsStaleResponseAndKeepsEntityKind()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var users = new ScriptedConnection(new([
            new ScriptEntry { Rows = [Script.Row(("Id", 1), ("Name", "Прежний сотрудник"))], Release = release },
            Script.Rows(Script.Row(("Id", 2), ("Name", "Новый сотрудник")))]), false);
        using var usersDb = new DbManager("Server=users", null, () => users);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        var hint = ctx.Render<EmployeeInfoHint>(builder => builder.Add(x => x.EmployeeId, 1));
        _ = hint.Find("span").MouseEnterAsync();
        await Task.Yield();
        await hint.InvokeAsync(() => hint.Instance.SetParametersAsync(ParameterView.FromDictionary(
            new Dictionary<string, object> { [nameof(EmployeeInfoHint.EmployeeId)] = 2 })));
        await hint.Find("span").MouseEnterAsync();
        release.SetResult();

        hint.WaitForAssertion(() => Assert.Equal("Новый сотрудник", CurrentEmployee(hint)?.Name));
        Assert.Equal(2, CurrentEmployee(hint)?.Id);
        Assert.Equal(2, hint.Instance.EmployeeId);
        Assert.All(users.CommandLog, command => Assert.Contains("Сотрудники", command));
    }

    private static EmployeeSearchName? CurrentEmployee(IRenderedComponent<EmployeeInfoHint> hint) =>
        typeof(EmployeeInfoHint).GetField("_employee", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(hint.Instance) as EmployeeSearchName;

    private static string? ImageType(byte[] bytes) => (string?)typeof(PersonInfoEndpoints).GetMethod("ImageContentType",
        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [bytes]);

    private static byte[] Png()
    {
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        return [.. signature, .. Chunk("IHDR", 13), .. Chunk("IDAT", 1), .. Chunk("IEND", 0)];
    }

    private static byte[] Chunk(string type, int length)
    {
        var result = new byte[length + 12];
        BinaryPrimitives.WriteInt32BigEndian(result, length);
        Encoding.ASCII.GetBytes(type).CopyTo(result, 4);
        return result;
    }

    private static void SetInfo(IRenderedComponent<PersonInfoHint> hint, PersonInfo info)
    {
        typeof(PersonInfoHint).GetField("_info", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(hint.Instance, info);
        typeof(PersonInfoHint).GetField("_loaded", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(hint.Instance, true);
        hint.Render();
    }

    /// <summary>Ответ прежнего ID после смены записи не попадает в подсказку.</summary>
    [Fact]
    public async Task HintDropsStaleResponse()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var persons = new ScriptedConnection(new([
            new ScriptEntry
            {
                Rows = [Script.Row(("PersonId", 1), ("AccessLevel", 1), ("Verified", true))],
                Release = release
            },
            Script.Rows(Script.Row(("PersonId", 2), ("AccessLevel", 1), ("Verified", true))),
            Script.Rows(Script.Row(("Id", 2), ("Name", "Новое"), ("CardType", 1))),
            Script.Rows(), Script.Scalar(0)]), false);
        using var personsDb = new DbManager("Server=persons", null, () => persons);
        using var usersDb = new DbManager("Server=users", null, () => new ScriptedConnection(new(), false));
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(personsDb);
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        var hint = ctx.Render<PersonInfoHint>(builder => builder.Add(x => x.PersonId, 1));
        _ = hint.Find("span").MouseEnterAsync();
        await Task.Yield();
        await hint.InvokeAsync(() => hint.Instance.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(PersonInfoHint.PersonId)] = 2
        })));
        await hint.Find("span").MouseEnterAsync();
        release.SetResult();

        hint.WaitForAssertion(() => Assert.Equal("Новое", CurrentInfo(hint)?.Name));
        Assert.Equal(2, CurrentInfo(hint)?.Id);
        Assert.Null(CurrentInfo(hint)?.EmployeeName);
    }

    /// <summary>Отмена А после регистрации Б обрабатывается токеном А и не выбрасывает исключение из задачи.</summary>
    [Fact]
    public async Task HintCancellationUsesItsOwnOperationToken()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var persons = new ScriptedConnection(new([
            new ScriptEntry
            {
                Rows = [Script.Row(("PersonId", 1), ("AccessLevel", 1), ("Verified", true))],
                Release = release
            },
            Script.Rows(Script.Row(("PersonId", 2), ("AccessLevel", 1), ("Verified", true))),
            Script.Rows(Script.Row(("Id", 2), ("Name", "Новое"), ("CardType", 1))),
            Script.Rows(), Script.Scalar(0)]), false);
        using var personsDb = new DbManager("Server=persons", null, () => persons);
        using var usersDb = new DbManager("Server=users", null, () => new ScriptedConnection(new(), false));
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(personsDb);
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        var hint = ctx.Render<PersonInfoHint>(builder => builder.Add(x => x.PersonId, 1));
        var load = typeof(PersonInfoHint).GetMethod("LoadAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Task? first = null;
        Task? second = null;
        await hint.InvokeAsync(async () =>
        {
            first = (Task)load.Invoke(hint.Instance, null)!;
            await hint.Instance.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(PersonInfoHint.PersonId)] = 2
            }));
            second = (Task)load.Invoke(hint.Instance, null)!;
        });

        await second!;
        await first!;
        Assert.Equal(2, CurrentInfo(hint)?.Id);
        Assert.Equal("Новое", CurrentInfo(hint)?.Name);
    }

    private static PersonInfo? CurrentInfo(IRenderedComponent<PersonInfoHint> hint) =>
        typeof(PersonInfoHint).GetField("_info", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(hint.Instance) as PersonInfo;

    /// <summary>Повторный фокус и наведение заново проверяют доступ к тому же лицу.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe048RecheckSamePerson(bool keyboard)
    {
        using var db = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", false))),
            Script.Rows(Script.Row(("Id", 7), ("Name", "Видимое"), ("CardType", 1))),
            Script.Rows(), Script.Scalar(0),
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 0), ("Verified", false)))]), false);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var manager = new DbManager("Server=fixture", null, () => db);
        ctx.Services.AddSingleton(manager);
        ctx.Services.AddKeyedSingleton("DS_user", manager);
        var hint = ctx.Render<PersonInfoHint>(args => args.Add(x => x.PersonId, 7)
            .AddChildContent("<a href='/Dossier?id=7'>Лицо</a>"));
        Task Open() => keyboard
            ? hint.Find("a").TriggerEventAsync("onfocusin", new Microsoft.AspNetCore.Components.Web.FocusEventArgs())
            : hint.Find("span").MouseEnterAsync();
        await Open();
        Assert.Equal("Видимое", CurrentInfo(hint)?.Name);
        await Open();
        Assert.Null(CurrentInfo(hint));
        Assert.Equal(5, db.CommandLog.Count);
    }

    /// <summary>Повторный фокус вытесняет незавершённое наведение на то же лицо.</summary>
    [Fact]
    public async Task Pe048FocusDuringHover()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var db = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", false))),
            Script.Rows(Script.Row(("Id", 7), ("Name", "Старое"), ("CardType", 1))),
            Script.Rows(Script.Row(("КодТипаКонтакта", 20), ("Контакт", "Закрытый телефон"))),
            new ScriptEntry { Scalar = 0, Started = started, Release = release, IgnoreCancellation = true },
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 0), ("Verified", false)))]), false);
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var manager = new DbManager("Server=fixture", null, () => db);
        ctx.Services.AddSingleton(manager);
        ctx.Services.AddKeyedSingleton("DS_user", manager);
        var popovers = ctx.Render<MudPopoverProvider>();
        var hint = ctx.Render<PersonInfoHint>(args => args.Add(x => x.PersonId, 7)
            .AddChildContent("<a href='/Dossier?id=7'>Лицо</a>"));
        var first = hint.Find("span").MouseEnterAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = hint.Find("a").TriggerEventAsync("onfocusin", new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
        release.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        var tooltip = hint.FindComponent<MudTooltip>();
        await tooltip.InvokeAsync(() => tooltip.Instance.SetParametersAsync(ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(MudTooltip.Visible)] = true })));
        popovers.WaitForAssertion(() => Assert.Contains("Сведения недоступны", popovers.Markup));
        Assert.DoesNotContain("Закрытый телефон", popovers.Markup);
        Assert.Equal(5, db.CommandLog.Count);
    }

    /// <summary>Проверяет ID одноимённых лица, территории и сотрудника на штатном контроле.</summary>
    [Fact]
    public void Pe062KeyboardSelection()
    {
        Check(new PersonLookup[] { new() { Id = 7, Name = "Лицо" }, new() { Id = 8, Name = "Лицо" } },
            x => x.Id, x => x.Name);
        Check(new PersonFilterLookup[] { new() { Id = 7, Name = "Страна" }, new() { Id = 8, Name = "Страна" } },
            x => x.Id, x => x.Name);
        Check(new EmployeeSearchName[] { new() { Id = 7, Name = "Сотрудник" }, new() { Id = 8, Name = "Сотрудник" } },
            x => x.Id, x => x.Name);

        static void Check<T>(T[] items, Func<T, int?> id, Func<T, string> name) where T : class
        {
            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.Services.AddMudServices();
            var cut = ctx.Render<ClaySelect<T, int?>>(args => args.Add(x => x.Items, items)
                .Add(x => x.ValueSelector, id).Add(x => x.TextSelector, name)
                .Add(x => x.Options, new ClaySelectOptions()));
            cut.Find(".clay-select-button").Click();
            cut.FindAll(".clay-select-option")[1].Click();
            Assert.Equal(8, cut.Instance.Value);
            cut.Find("input").Input("Не выбран");
            Assert.Null(cut.Instance.Value);
            cut.Find("input").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
            Assert.Equal(8, cut.Instance.Value);
            Assert.Equal(name(items[1]), cut.Find("input").GetAttribute("value"));
            cut.Find(".clay-select-button").Click();
            cut.Find("input").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowDown" });
            cut.Find("input").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Enter" });
            Assert.NotNull(cut.Instance.Value);
            Assert.Empty(cut.FindAll(".clay-select-popup"));
        }
    }
}
