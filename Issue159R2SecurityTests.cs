using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки PE-019: серверные ограничения создания и правки ЮЛ.</summary>
public sealed class Issue159R2SecurityTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public Issue159R2SecurityTests() => DapperColumnMapper.Initialize();

    /// <summary>Подмена Verified, проекта без роли, чужого типа и изменённого флага не вызывает InsUpd.</summary>
    [Fact]
    public async Task JuridicalProtectedFieldsAreDeniedBeforeInsUpd()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows(),
            Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Access(false, 3, 1), Access(true, 3, 1)]), false)
            { AllowTransactions = true };
        using var userDb = Db(users);
        using var personDb = Db(persons);
        var createdVerified = await PersonCardSaveData.SaveAsync(personDb, userDb, "DOMAIN\\operator",
            Card(SaveAction.СоздатьЛицо, verified: true));
        var createdProject = await PersonCardSaveData.SaveAsync(personDb, userDb, "DOMAIN\\operator",
            Card(SaveAction.СоздатьЛицо, project: 3));
        var changedVerified = await PersonCardSaveData.SaveAsync(personDb, userDb, "DOMAIN\\operator",
            Card(SaveAction.РедактироватьЛицо, verified: true, project: 3));
        var wrongType = await PersonCardSaveData.SaveAsync(personDb, userDb, "DOMAIN\\operator",
            new IndividualCardForSave
            {
                WhatDo = SaveAction.РедактироватьЛицо, КодЛица = 7, Кличка = "ФЛ",
                Проверено = false, КодБизнесПроекта = 3
            });
        Assert.Equal(PersonSaveStatus.Denied, createdVerified.Status);
        Assert.Equal(PersonSaveStatus.Denied, createdProject.Status);
        Assert.Equal(PersonSaveStatus.Denied, changedVerified.Status);
        Assert.Equal(PersonSaveStatus.Denied, wrongType.Status);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonJuridicalCardSave ||
            sql == SQLQueries.SP_PersonIndividualCardSave);
    }

    /// <summary>Обычная правка ЮЛ с совпадающими защищёнными полями проходит и возвращает тот же ID.</summary>
    [Fact]
    public async Task JuridicalOrdinaryEditKeepsMatchingProtectedFields()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Access(false, 3, 1), Saved(7)]), false) { AllowTransactions = true };
        using var userDb = Db(users);
        using var personDb = Db(persons);
        var result = await PersonCardSaveData.SaveAsync(personDb, userDb, "DOMAIN\\operator",
            Card(SaveAction.РедактироватьЛицо, verified: false, project: 3));
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        Assert.Equal(7, result.NewId);
        var call = persons.CommandLog.IndexOf(SQLQueries.SP_PersonJuridicalCardSave);
        Assert.Equal(3, persons.ParameterLog[call]["КодБизнесПроекта"]);
        Assert.Equal(false, persons.ParameterLog[call]["Проверено"]);
    }

    private static JuridicalCardForSave Card(SaveAction action, bool verified = false, int? project = null) => new()
    {
        WhatDo = action, КодЛица = action == SaveAction.СоздатьЛицо ? 0 : 7, Кличка = "Организация",
        Проверено = verified, КодБизнесПроекта = project, От = new DateTime(2026, 1, 1),
        До = new DateTime(2026, 1, 2)
    };
    private static ScriptEntry Access(bool verified, int? project, int type) => Script.Rows(Script.Row(("PersonId", 7),
        ("AccessLevel", 2), ("Verified", verified), ("PersonType", type), ("BusinessProjectId", project)));
    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Saved(int id) => new() { Rows = [], SetReaderOutputs = parameters =>
        parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id };
    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);
}
