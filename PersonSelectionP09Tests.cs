using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.Persons;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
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
        Assert.Null(await source.GetByIdAsync(99));
        Assert.Equal(2, connection.CommandLog.Count);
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
            Script.Rows(Script.Row(("ТипКонтакта", "Телефон"), ("Контакт", "101"),
                ("НомерМеждународный", "+100"), ("Примечание", "внутренний"), ("Порядок", 2))),
            Script.Scalar(1)]), false);
        var users = new ScriptedConnection(new([
            Script.Rows(Script.Row(("Id", 4), ("Name", "Сотрудник"))),
            Script.Rows(Script.Row(("Reader", "Вход"), ("PassedAt", new DateTime(2026, 12, 17, 10, 0, 0)))),
            Script.Rows(Script.Row(("ТипКонтакта", "Email"), ("Контакт", "user@example.test"),
                ("ТелефонныйНомер", ""), ("Примечание", ""), ("Порядок", 1), ("ВСправочнике", true)))]), false);
        using var personsDb = new DbManager("Server=persons", null, () => persons);
        using var usersDb = new DbManager("Server=users", null, () => users);
        var info = await PersonInfoData.ReadAsync(personsDb, usersDb, 7);

        Assert.NotNull(info);
        Assert.True(info.HasLogotypes);
        Assert.Equal("Сотрудник", info.EmployeeName);
        Assert.Equal("Вход", info.LastPassageReader);
        Assert.Equal(2, info.Contacts.Count);
        Assert.Equal("Email", info.Contacts[0].Type);
        Assert.Equal(7, persons.CommandLog.Count + users.CommandLog.Count);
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

    private static PersonInfo? CurrentInfo(IRenderedComponent<PersonInfoHint> hint) =>
        typeof(PersonInfoHint).GetField("_info", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(hint.Instance) as PersonInfo;
}
