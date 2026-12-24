using System.Data;
using System.Data.Common;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Воспроизведение K2–K11 issue 147 на изолированном транспорте.</summary>
public sealed class Issue147EntityTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public Issue147EntityTests() => DapperColumnMapper.Initialize();

    /// <summary>K2: JSRuntime camelCase и PascalCase читаются одинаково, обязательные поля присутствуют, null открывает границу.</summary>
    [Theory]
    [InlineData("{\"personID\":7,\"from\":\"2024-04-03\",\"to\":null}", 2024, 4, 3)]
    [InlineData("{\"PersonID\":7,\"From\":\"2024-04-03\",\"To\":null}", 2024, 4, 3)]
    public void K2PeriodReadsWireContract(string json, int year, int month, int day)
    {
        var result = PersonDialogResult.ParsePeriod(json);
        Assert.NotNull(result);
        Assert.Equal(7, result.PersonId);
        Assert.Equal(new DateTime(year, month, day), result.From);
        Assert.Null(result.To);
    }

    /// <summary>K2: фактический JSON после Web-сериализации содержит personID/from/to и читается получателем.</summary>
    [Fact]
    public void K2PeriodSerializesExplicitWireContract()
    {
        var json = PersonDialogResult.PeriodJson(new(7, new DateTime(2024, 4, 3), null));
        Assert.Equal("{\"personID\":7,\"from\":\"2024-04-03T00:00:00\",\"to\":null}", json);
        var parsed = PersonDialogResult.ParsePeriod(json);
        Assert.Equal(new PersonCardPeriodChoice(7, new DateTime(2024, 4, 3), null), parsed);
    }

    /// <summary>K2: неверный владелец, пропущенное поле и некорректная дата отклоняются.</summary>
    [Theory]
    [InlineData("{\"personID\":0,\"from\":null,\"to\":null}")]
    [InlineData("{\"personID\":7,\"to\":null}")]
    [InlineData("{\"personID\":7,\"from\":null}")]
    [InlineData("{\"personID\":7,\"from\":\"31.02.2024\",\"to\":null}")]
    public void K2PeriodRejectsIncompleteContract(string json) => Assert.Null(PersonDialogResult.ParsePeriod(json));

    /// <summary>K3: включительный один день, открытые края и граница 2049 года проходят до преобразования P28.</summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData("2024-02-29", "2024-02-29")]
    [InlineData("2049-12-31", "2049-12-31")]
    [InlineData("2024-04-03", "2024-04-04")]
    public void K3EditorPeriodUsesInclusiveDates(string? fromText, string? toText)
    {
        var card = Card(SaveAction.СоздатьЛицо);
        card.От = Day(fromText);
        card.До = Day(toText);
        Assert.Empty(NaturalPersonRules.Validate(card, true, null, 1, 1));
    }

    /// <summary>K3: обратный и выходящий за открытые границы период отклоняются без ослабления P28.</summary>
    [Theory]
    [InlineData("2024-04-05", "2024-04-04")]
    [InlineData("1979-12-31", "2024-04-04")]
    [InlineData("2024-04-03", "2050-01-01")]
    [InlineData("2050-01-01", null)]
    public void K3EditorRejectsInvalidRange(string? fromText, string? toText)
    {
        var card = Card(SaveAction.СоздатьЛицо);
        card.От = Day(fromText);
        card.До = Day(toText);
        Assert.NotEmpty(NaturalPersonRules.Validate(card, true, null, 1, 1));
    }

    /// <summary>K4: чтение Natural ограничено физическим лицом.</summary>
    [Fact]
    public void K4NaturalReadRequiresPhysicalPerson() =>
        Assert.Contains("ТипЛица=2", SQLQueries.SELECT_NaturalPerson, StringComparison.Ordinal);

    /// <summary>K4: юрлицо, неразрешённая смена проекта и устаревшая проверенность не достигают InsUpd.</summary>
    [Theory]
    [InlineData("kind")]
    [InlineData("project")]
    [InlineData("verified")]
    public async Task K4WriteContextBlocksInvalidIndividual(string mode)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true),
                ("PersonType", mode == "kind" ? 1 : 2), ("BusinessProjectId", 3))), Saved(7)
        ]), false) { AllowTransactions = true };
        var card = Card(SaveAction.РедактироватьЛицо);
        card.КодЛица = 7;
        card.КодБизнесПроекта = 3;
        card.Проверено = true;
        if (mode == "project") card.КодБизнесПроекта = 4;
        if (mode == "verified") card.Проверено = false;
        var result = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", card);
        Assert.Equal(PersonSaveStatus.Denied, result.Status);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>K5: команда 9/10 принимает id=0 только с владельцем и act=1; неполная версия не становится созданием.</summary>
    [Fact]
    public void K5RequestSeparatesRequisitesFromCreate()
    {
        var request = NaturalPersonRequest.Parse(new Uri("http://localhost/Natural.aspx?id=0&personID=7&act=1"));
        Assert.Equal(0, request.CardId);
        Assert.Equal(7, request.PersonId);
        Assert.True(request.EditCard);
        Assert.Throws<FormatException>(() => NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?act=1")));
        Assert.Throws<FormatException>(() => NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?id=0")));
    }

    /// <summary>K7: ошибка commit классифицируется как неизвестный исход, а не безопасный повтор.</summary>
    [Fact]
    public async Task K7CommitFailureHasUnknownOutcome()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Saved(42)]), false)
        {
            AllowTransactions = true,
            CommitFailure = new InvalidOperationException("commit failed")
        };
        var error = await Assert.ThrowsAnyAsync<Exception>(() => PersonCompositeSaveData.SaveAsync(
            Db(persons), Db(users), "DOMAIN\\operator", new(Card(SaveAction.СоздатьЛицо))));
        Assert.Equal("Clayzor.Lib.Entities.Persons.PersonSaveUnknownOutcomeException", error.GetType().FullName);
        Assert.IsType<InvalidOperationException>(error.InnerException);
    }

    /// <summary>K7: ошибка rollback не скрывает исходную ошибку commit.</summary>
    [Fact]
    public async Task K7RollbackFailurePreservesCommitFailure()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Saved(42)]), false)
        {
            AllowTransactions = true,
            CommitFailure = new InvalidOperationException("commit failed"),
            RollbackFailure = new ApplicationException("rollback failed")
        };
        var error = await Assert.ThrowsAnyAsync<Exception>(() => PersonCompositeSaveData.SaveAsync(
            Db(persons), Db(users), "DOMAIN\\operator", new(Card(SaveAction.СоздатьЛицо))));
        Assert.Equal("Clayzor.Lib.Entities.Persons.PersonSaveUnknownOutcomeException", error.GetType().FullName);
        Assert.IsType<InvalidOperationException>(error.InnerException);
    }

    /// <summary>K8: SQL использует пересечение полуинтервалов и сначала самый ранний длинный занятый диапазон.</summary>
    [Fact]
    public void K8FreePeriodSqlUsesOverlapAndDeterministicOrder()
    {
        Assert.Contains("WHERE От < @До AND До > @От", SQLQueries.SELECT_PersonCardFreePeriod, StringComparison.Ordinal);
        Assert.Contains("ORDER BY От,До DESC", SQLQueries.SELECT_PersonCardFreePeriod, StringComparison.Ordinal);
    }

    /// <summary>K8: пошаговая модель исключает вложенность и сохраняет свободные места до, между и после.</summary>
    [Fact]
    public void K8FreePeriodModelHasNoNestedFalseGap()
    {
        var cases = new[]
        {
            (Request: (From: 4, To: 8), Busy: new[] { (1, 10), (3, 5) }, Expected: ((int?)null, (int?)null)),
            (Request: (From: 4, To: 12), Busy: new[] { (1, 10), (3, 5) }, Expected: ((int?)10, (int?)12)),
            (Request: (From: 4, To: 8), Busy: new[] { (1, 5), (1, 10) }, Expected: ((int?)null, (int?)null)),
            (Request: (From: 0, To: 8), Busy: new[] { (2, 4), (5, 6) }, Expected: ((int?)0, (int?)2)),
            (Request: (From: 4, To: 8), Busy: new[] { (2, 4), (5, 6) }, Expected: ((int?)4, (int?)5)),
            (Request: (From: 7, To: 12), Busy: new[] { (2, 4), (5, 7) }, Expected: ((int?)7, (int?)12))
        };
        foreach (var item in cases)
        {
            var actual = FreePeriod(item.Request.From, item.Request.To, item.Busy);
            Assert.Equal(item.Expected, actual);
        }
    }

    /// <summary>K10: текущая ОПФ ограничена датой SQL Server и не подменяется будущей версией.</summary>
    [Fact]
    public void K10CurrentFormUsesCurrentDateAndExclusiveEnd()
    {
        Assert.Contains("От<=CONVERT(date,GETDATE())", SQLQueries.SELECT_NaturalCurrentForm, StringComparison.Ordinal);
        Assert.Contains("До>CONVERT(date,GETDATE())", SQLQueries.SELECT_NaturalCurrentForm, StringComparison.Ordinal);
    }

    /// <summary>K11: обычная правка передаёт день рождения в SP без сдвига, повторное чтение возвращает тот же день.</summary>
    [Fact]
    public async Task K11BirthdaySurvivesEditAndReread()
    {
        var birthday = new DateTime(2000, 1, 2);
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", false),
                ("PersonType", 2), ("BusinessProjectId", 3))), Saved(7)
        ]), false) { AllowTransactions = true };
        var card = Card(SaveAction.РедактироватьЛицо);
        card.КодЛица = 7;
        card.КодБизнесПроекта = 3;
        card.ДатаРождения = birthday;
        var result = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", card);
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        var call = persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave);
        Assert.True(call >= 0);
        Assert.Equal(birthday, persons.ParameterLog[call]["ДатаРождения"]);

        var reading = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("Nickname", "Иванова"), ("BusinessProjectId", 3),
                ("Birthday", birthday), ("Verified", false), ("AccessLevel", 2))),
            Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows()
        ]), false);
        var restored = await NaturalPersonData.ReadAsync(Db(reading), 0, 7, false);
        Assert.Equal(birthday, restored!.Card.ДатаРождения);
        Assert.Equal(91, restored.Card.КодОргПравФормы);
    }

    /// <summary>K11: явная очистка даты передаёт NULL, а не пропуск параметра.</summary>
    [Fact]
    public async Task K11BirthdayCanBeCleared()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", false),
                ("PersonType", 2), ("BusinessProjectId", 3))), Saved(7)
        ]), false) { AllowTransactions = true };
        var card = Card(SaveAction.РедактироватьЛицо);
        card.КодЛица = 7;
        card.КодБизнесПроекта = 3;
        card.ДатаРождения = null;
        var result = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", card);
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        var call = persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave);
        Assert.True(persons.ParameterLog[call].ContainsKey("ДатаРождения"));
        Assert.Equal(DBNull.Value, persons.ParameterLog[call]["ДатаРождения"]);
    }

    private static DateTime? Day(string? value) => value is null ? null : DateTime.ParseExact(value, "yyyy-MM-dd", null);

    private static IndividualCardForSave Card(SaveAction action) => new()
    {
        WhatDo = action, Кличка = "Новое", ФамилияРус = "Иванова", Пол = 'М',
        От = new DateTime(1980, 1, 1), До = new DateTime(2050, 1, 1)
    };

    private static (int? From, int? To) FreePeriod(int from, int to, IEnumerable<(int From, int To)> source)
    {
        var busy = source.ToList();
        while (busy.Any(item => item.From < to && item.To > from))
        {
            var current = busy.Where(item => item.From < to && item.To > from)
                .OrderBy(item => item.From).ThenByDescending(item => item.To).First();
            if (from < current.From)
            {
                to = current.From;
                break;
            }
            from = current.To;
            busy.Remove(current);
        }
        return from < to ? (from, to) : (null, null);
    }

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Saved(int id) => new() { Rows = [], SetReaderOutputs = ReturnId(id) };
    private static Action<DbParameterCollection> ReturnId(int id) => parameters =>
        parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id;
    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);
}
