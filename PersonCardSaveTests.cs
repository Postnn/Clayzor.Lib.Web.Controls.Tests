using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P28 для типизированных InsUpd и серверной политики Check.</summary>
public sealed class PersonCardSaveTests
{
    /// <summary>Инициализирует сопоставления Employee и SaveIssue.</summary>
    public PersonCardSaveTests() => DapperColumnMapper.Initialize();

    /// <summary>Создание возвращает новый код, использует Check=false без подтверждения и фиксирует транзакцию.</summary>
    [Fact]
    public async Task NewIndividualReturnsKey()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Saved(42)]), false) { AllowTransactions = true };
        var result = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", Individual());
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        Assert.Equal(42, result.NewId);
        Assert.Equal(1, persons.CommittedTransactions);
        Assert.Equal(false, persons.ParameterLog[0]["Check"]);
        Assert.Equal((byte)0, persons.ParameterLog[0]["WhatDo"]);
        Assert.Equal(new DateTime(2026, 4, 2), persons.ParameterLog[0]["До"]);
    }

    /// <summary>Действие 2 проверяет доступ, ставит Check=true и не передаёт карточные поля.</summary>
    [Fact]
    public async Task EditPersonOmitsCardFields()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Access(7, 2), Saved(7)]), false) { AllowTransactions = true };
        var request = Individual();
        request.КодЛица = 7;
        request.WhatDo = SaveAction.РедактироватьЛицо;
        var result = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", request);
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        var parameters = persons.ParameterLog[1];
        Assert.Equal(true, parameters["Check"]);
        Assert.False(parameters.ContainsKey("От"));
        Assert.False(parameters.ContainsKey("ФамилияРус"));
        Assert.False(parameters.ContainsKey("КодКарточки"));
        Assert.Equal(7, parameters["КодЛица"]);
    }

    /// <summary>SaveIssue возвращается без SQL-исключения и откатывает операцию.</summary>
    [Fact]
    public async Task IssuesRollbackWithoutSqlException()
    {
        var issue = Script.Row(("R", 1), ("КодЛица", 9), ("Кличка", "Похожее"),
            ("Поле", "ИНН"), ("Значение", "001"), ("Доступ", true));
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([new ScriptEntry { Rows = [issue], SetReaderOutputs = ReturnId(0) }]), false)
            { AllowTransactions = true };
        var result = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", Individual());
        Assert.Equal(PersonSaveStatus.Issues, result.Status);
        Assert.Equal(9, Assert.Single(result.Issues).PersonId);
        Assert.Equal(0, result.NewId);
        Assert.Equal(0, persons.CommittedTransactions);
        Assert.Equal(1, persons.RolledBackTransactions);
    }

    /// <summary>Клиентское Confirmed с полным совпадением не даёт роли 11/12 и не вызывает SQL.</summary>
    [Fact]
    public async Task ConfirmationDoesNotGrantRole()
    {
        var snapshot = PersonDuplicatePolicy.Snapshot(["same"]);
        var confirmation = new PersonSaveConfirmation(0, snapshot, snapshot,
            [new PersonSaveIssue { R = 0, PersonId = 9 }]);
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new(), false) { AllowTransactions = true };
        var result = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", Individual(), confirmation);
        Assert.Equal(PersonSaveStatus.Denied, result.Status);
        Assert.Empty(persons.CommandLog);
    }

    /// <summary>Requisites новой версии использует Check=true после доступа, но нулевой NewID отклоняется.</summary>
    [Fact]
    public async Task RequisitesCheckAndInvalidReturnAreSeparated()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Access(7, 2, personType: 1), Saved(7),
            Access(7, 2, personType: 1), Saved(0)]), false)
            { AllowTransactions = true };
        var request = Juridical(7, SaveAction.СоздатьКарточку);
        var saved = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", request,
            requisitesOperation: true);
        Assert.Equal(PersonSaveStatus.Saved, saved.Status);
        Assert.Equal(true, persons.ParameterLog[1]["Check"]);
        var invalid = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", request,
            requisitesOperation: true);
        Assert.Equal(PersonSaveStatus.InvalidResult, invalid.Status);
        Assert.Equal(1, persons.CommittedTransactions);
        Assert.Equal(1, persons.RolledBackTransactions);
    }

    /// <summary>Несоответствие действия и кодов, равный период и неверный период не вызывают SQL.</summary>
    [Fact]
    public async Task InvalidActionAndPeriodDoNotTouchDatabase()
    {
        var users = new ScriptedConnection(new(), false);
        var persons = new ScriptedConnection(new(), false) { AllowTransactions = true };
        var wrong = Individual();
        wrong.КодЛица = 7;
        var period = Individual();
        period.До = period.От;
        Assert.Equal(PersonSaveStatus.Denied, (await PersonCardSaveData.SaveAsync(Db(persons), Db(users),
            "DOMAIN\\operator", wrong)).Status);
        Assert.Equal(PersonSaveStatus.Denied, (await PersonCardSaveData.SaveAsync(Db(persons), Db(users),
            "DOMAIN\\operator", period)).Status);
        Assert.Empty(users.CommandLog);
        Assert.Empty(persons.CommandLog);
    }

    private static IndividualCardForSave Individual() => new()
    {
        WhatDo = SaveAction.СоздатьЛицо, КодЛица = 0, КодКарточки = 0, Кличка = "Новое",
        От = new DateTime(2026, 4, 1), До = new DateTime(2026, 4, 2), ФамилияРус = "Иванов"
    };

    private static JuridicalCardForSave Juridical(int personId, SaveAction action) => new()
    {
        WhatDo = action, КодЛица = personId, КодКарточки = 0, Кличка = "Организация",
        От = new DateTime(2026, 4, 1), До = new DateTime(2026, 4, 2), КраткоеНазваниеРус = "Организация"
    };

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Access(int id, int level, bool verified = false, int personType = 2) => Script.Rows(Script.Row(("PersonId", id),
        ("AccessLevel", level), ("Verified", verified), ("PersonType", personType), ("BusinessProjectId", null)));
    private static ScriptEntry Saved(int id) => new() { Rows = [], SetReaderOutputs = ReturnId(id) };
    private static Action<DbParameterCollection> ReturnId(int id) => parameters =>
        parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id;
    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);

    /// <summary>Прежнее согласие нельзя применить к изменённому ИНН.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe042ChangedCommand(bool changed)
    {
        var issue = Script.Row(("R", 1), ("КодЛица", 9), ("Кличка", "Похожее"),
            ("Поле", "ИНН"), ("Значение", "001"), ("Доступ", true));
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([new ScriptEntry { Rows = [issue], SetReaderOutputs = ReturnId(0) }, Saved(7)]), false)
            { AllowTransactions = true };
        var card = Individual();
        card.ИНН = "001";
        var first = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", card);
        Assert.Equal(PersonSaveStatus.Issues, first.Status);
        var snapshot = PersonDuplicatePolicy.Snapshot([card.ИНН]);
        var confirmation = new PersonSaveConfirmation(0, snapshot, snapshot, first.Issues);
        if (changed) card.ИНН = "002";
        var result = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", card, confirmation);
        Assert.Equal(changed ? PersonSaveStatus.Denied : PersonSaveStatus.Saved, result.Status);
        Assert.Equal(changed ? 1 : 2, persons.CommandLog.Count);
        Assert.Equal(changed ? 0 : 1, persons.CommittedTransactions);
    }
}
