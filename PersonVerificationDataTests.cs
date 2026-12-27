using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P29: уровень 4, исходное состояние и сохранность полей действия 2.</summary>
public sealed class PersonVerificationDataTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public PersonVerificationDataTests() => DapperColumnMapper.Initialize();

    /// <summary>Уровень 3 не вызывает InsUpd; устаревшее исходное состояние второго окна отклонено.</summary>
    [Fact]
    public async Task LevelThreeAndStaleWindowCannotToggle()
    {
        var persons = new ScriptedConnection(new([CurrentNatural(3, false), CurrentNatural(4, true)]), false)
            { AllowTransactions = true };
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        using var personDb = Db(persons);
        using var userDb = Db(users);
        var denied = await PersonVerificationData.SaveAsync(personDb, userDb, "DOMAIN\\operator", 7, 2, false, true);
        var conflict = await PersonVerificationData.SaveAsync(personDb, userDb, "DOMAIN\\operator", 7, 2, false, true);
        Assert.Equal(PersonSaveStatus.Denied, denied.Status);
        Assert.Equal(PersonSaveStatus.Conflict, conflict.Status);
        Assert.NotEmpty(users.CommandLog);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
    }

    /// <summary>Действие 2 передаёт только поля лица и желаемый Verified, не затирая пол, ФИО и реквизиты.</summary>
    [Fact]
    public async Task NaturalToggleUsesExplicitDesiredStateAndPersonFields()
    {
        var persons = new ScriptedConnection(new([
            CurrentNatural(4, false), Access(4, false), Saved(7)
        ]), false) { AllowTransactions = true };
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        using var personDb = Db(persons);
        using var userDb = Db(users);
        var result = await PersonVerificationData.SaveAsync(personDb, userDb, "DOMAIN\\operator", 7, 2, false, true);
        Assert.True(result.Status == PersonSaveStatus.Saved,
            $"{result}\nUsers: {string.Join("\n", users.CommandLog)}\nPersons: {string.Join("\n", persons.CommandLog)}");
        var call = persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave);
        var parameters = persons.ParameterLog[call];
        Assert.Equal((byte)2, parameters["WhatDo"]);
        Assert.Equal(true, parameters["Проверено"]);
        Assert.Equal("001", parameters["ИНН"]);
        Assert.False(parameters.ContainsKey("Пол"));
        Assert.False(parameters.ContainsKey("ОКОНХ"));
        Assert.False(parameters.ContainsKey("ФамилияРус"));
        Assert.Equal(1, persons.CommittedTransactions);
    }

    /// <summary>Банковские поля ЮЛ сохраняются, а скрытые реквизиты версии не входят в действие 2.</summary>
    [Fact]
    public async Task JuridicalTogglePreservesBankAndSkipsCardFields()
    {
        var persons = new ScriptedConnection(new([
            CurrentJuridical(), Access(4, true, 1), Saved(7)
        ]), false) { AllowTransactions = true };
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        using var personDb = Db(persons);
        using var userDb = Db(users);
        var result = await PersonVerificationData.SaveAsync(personDb, userDb, "DOMAIN\\operator", 7, 1, true, false);
        Assert.True(result.Status == PersonSaveStatus.Saved,
            $"{result}\nUsers: {string.Join("\n", users.CommandLog)}\nPersons: {string.Join("\n", persons.CommandLog)}");
        var parameters = persons.ParameterLog[persons.CommandLog.IndexOf(SQLQueries.SP_PersonJuridicalCardSave)];
        Assert.Equal(false, parameters["Проверено"]);
        Assert.Equal("044525001", parameters["БИК"]);
        Assert.Equal("DEUTDEFF", parameters["SWIFT"]);
        Assert.Equal("30101810000000000001", parameters["КорСчет"]);
        Assert.False(parameters.ContainsKey("КраткоеНазваниеРус"));
        Assert.False(parameters.ContainsKey("ПолноеНазвание"));
    }

    /// <summary>PE-020: изменение примечания при том же Verified не откатывается командой проверки.</summary>
    [Fact]
    public async Task VerificationUsesCurrentFieldsUnderLock()
    {
        var persons = new ScriptedConnection(new([
            CurrentNatural(4, false, "Новое примечание"), Access(4, false), Saved(7)
        ]), false) { AllowTransactions = true };
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        using var personDb = Db(persons);
        using var userDb = Db(users);
        var result = await PersonVerificationData.SaveAsync(personDb, userDb, "DOMAIN\\operator", 7, 2, false, true);
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        var parameters = persons.ParameterLog[persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave)];
        Assert.Equal("Новое примечание", parameters["Примечание"]);
    }

    private static ScriptEntry CurrentNatural(int access, bool verified, string comment = "Прежнее") => Script.Rows(Script.Row(("PersonId", 7),
        ("PersonType", 2), ("Nickname", "Лицо"), ("Inn", "001"), ("Comment", comment),
        ("Verified", verified), ("AccessLevel", access)));
    private static ScriptEntry CurrentJuridical() => Script.Rows(Script.Row(("PersonId", 7), ("PersonType", 1),
        ("Nickname", "Банк"), ("Bik", "044525001"), ("Swift", "DEUTDEFF"),
        ("CorrespondentAccount", "30101810000000000001"), ("RkcBik", "044525000"),
        ("Verified", true), ("AccessLevel", 4), ("IsStateOrganization", false)));
    private static ScriptEntry Access(int level, bool verified, int personType = 2) => Script.Rows(Script.Row(("PersonId", 7),
        ("AccessLevel", level), ("Verified", verified), ("PersonType", personType), ("BusinessProjectId", null)));
    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Saved(int id) => new() { Rows = [], SetReaderOutputs = parameters =>
        parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id };
    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);

    /// <summary>Повторное чтение обнаруживает изменение лица при том же флаге проверки.</summary>
    [Fact]
    public async Task Pe042VerificationChanged()
    {
        var issue = new ScriptEntry
        {
            Rows = [Script.Row(("R", 1), ("КодЛица", 9), ("Кличка", "Другое"), ("Доступ", true))],
            SetReaderOutputs = Saved(0).SetReaderOutputs
        };
        var persons = new ScriptedConnection(new([CurrentNatural(4, false), Access(4, false), issue,
            CurrentNatural(4, false, "Изменено"), Access(4, false), Saved(7)]), false) { AllowTransactions = true };
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var first = await PersonVerificationData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", 7, 2, false, true);
        Assert.Equal(PersonSaveStatus.Issues, first.Status);
        var key = PersonDuplicatePolicy.Snapshot(["7"]);
        var result = await PersonVerificationData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", 7, 2, false, true,
            default, new PersonSaveConfirmation(7, key, key, first.Issues));
        Assert.NotEqual(PersonSaveStatus.Saved, result.Status);
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        Assert.Equal(0, persons.CommittedTransactions);
    }
}
