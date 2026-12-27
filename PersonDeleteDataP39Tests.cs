using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P39 на изолированном транспорте: права, снимок, параметры и однократный вызов.</summary>
public sealed class PersonDeleteDataP39Tests
{
    /// <summary>Неизвестный режим не даёт разрешения на удаление без замены.</summary>
    [Fact]
    public async Task UnknownModeCannotDelete()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = command => PersonResponse(command, () => false) };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        var preview = await PersonDeleteData.PreviewAsync(personsDb, 7, null, PersonDeleteMode.WithoutReplacement);
        var invalid = preview.Preview!.Confirmation with { Mode = (PersonDeleteMode)99 };
        var result = await PersonDeleteData.ExecuteConfirmedAsync(personsDb, usersDb, "DOMAIN\\operator", invalid);
        Assert.DoesNotContain(Procedure, users.CommandLog);
        Assert.Equal(PersonDeleteStatus.Invalid, result.Status);
        Assert.Equal(PersonDeleteStatus.Invalid, (await PersonDeleteData.PreviewAsync(personsDb, 7, null, invalid.Mode)).Status);
    }

    private const string Procedure = "master.dbo.sp_Delete_Лицо";

    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public PersonDeleteDataP39Tests() => DapperColumnMapper.Initialize();

    /// <summary>P39-A: режим, самозамена, разные виды и смена Verified до подтверждения.</summary>
    [Fact]
    public async Task PreviewAndFreshStatusAreCheckedBeforeWrite()
    {
        var verified = false;
        using var persons = new ScriptedConnection(new(), false) { Respond = command => PersonResponse(command, () => verified) };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);

        var required = await PersonDeleteData.PreviewAsync(personsDb, 7, null, PersonDeleteMode.Unspecified);
        Assert.Equal(PersonDeleteStatus.ModeRequired, required.Status);
        var self = await PersonDeleteData.PreviewAsync(personsDb, 7, 7, PersonDeleteMode.WithReplacement);
        Assert.Equal(PersonDeleteStatus.SelfReplacement, self.Status);
        var preview = await PersonDeleteData.PreviewAsync(personsDb, 7, 42, PersonDeleteMode.WithReplacement);
        Assert.Equal(PersonDeleteStatus.Ready, preview.Status);
        Assert.True(preview.Preview!.DifferentPersonTypeWarning);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == Procedure);

        verified = true;
        var result = await PersonDeleteData.ExecuteConfirmedAsync(personsDb, usersDb, "DOMAIN\\operator",
            preview.Preview.Confirmation);
        Assert.Equal(PersonDeleteStatus.Conflict, result.Status);
        Assert.DoesNotContain(users.CommandLog, sql => sql == Procedure);
    }

    /// <summary>P39-B: вызов без замены получает -1 ровно один раз.</summary>
    [Fact]
    public async Task WithoutReplacementCallsProcedureOnce()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = command => PersonResponse(command, () => false) };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        var preview = await PersonDeleteData.PreviewAsync(personsDb, 7, null, PersonDeleteMode.WithoutReplacement);
        var result = await PersonDeleteData.ExecuteConfirmedAsync(personsDb, usersDb, "DOMAIN\\operator",
            preview.Preview!.Confirmation);
        Assert.Equal(PersonDeleteStatus.Ready, result.Status);
        Assert.Null(result.ReplacementPersonId);
        var call = Assert.Single(users.CommandLog.Select((sql, index) => (sql, index)), item => item.sql == Procedure);
        Assert.Equal(7, users.ParameterLog[call.index]["КодЛицаУдаляемого"]);
        Assert.Equal(-1, users.ParameterLog[call.index]["КодЛицаЗамещающего"]);
        Assert.Equal(1, users.ParameterLog[call.index]["Выполнить"]);
    }

    /// <summary>P39-B: вызов с заменой возвращает её ID ровно один раз.</summary>
    [Fact]
    public async Task WithReplacementCallsProcedureOnceAndReturnsId()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = command => PersonResponse(command, () => false) };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        var preview = await PersonDeleteData.PreviewAsync(personsDb, 7, 42, PersonDeleteMode.WithReplacement);
        var result = await PersonDeleteData.ExecuteConfirmedAsync(personsDb, usersDb, "DOMAIN\\operator",
            preview.Preview!.Confirmation);
        Assert.Equal(PersonDeleteStatus.Ready, result.Status);
        Assert.Equal(42, result.ReplacementPersonId);
        var call = Assert.Single(users.CommandLog.Select((sql, index) => (sql, index)), item => item.sql == Procedure);
        Assert.Equal(42, users.ParameterLog[call.index]["КодЛицаЗамещающего"]);
    }

    /// <summary>P39-A: исчезнувшая перед подтверждением замена отклоняется без записи.</summary>
    [Fact]
    public async Task MissingReplacementConflictsWithoutWrite()
    {
        var available = true;
        using var persons = new ScriptedConnection(new(), false)
        {
            Respond = command =>
            {
                var missing = !available && command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot &&
                    Convert.ToInt32(command.Parameters.Cast<DbParameter>()
                        .Single(parameter => parameter.ParameterName == "PersonId").Value) == 42;
                return missing ? Script.Rows() : PersonResponse(command, () => false);
            }
        };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        var preview = await PersonDeleteData.PreviewAsync(personsDb, 7, 42, PersonDeleteMode.WithReplacement);
        available = false;
        var result = await PersonDeleteData.ExecuteConfirmedAsync(personsDb, usersDb, "DOMAIN\\operator",
            preview.Preview!.Confirmation);
        Assert.Equal(PersonDeleteStatus.Conflict, result.Status);
        Assert.DoesNotContain(users.CommandLog, sql => sql == Procedure);
    }

    /// <summary>P39-B: отсутствие изолированной регистрации запрещает вызов даже при валидном согласии.</summary>
    [Fact]
    public async Task OrdinaryRegistrationCannotDelete()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = command => PersonResponse(command, () => false) };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        var preview = await PersonDeleteData.PreviewAsync(personsDb, 7, null, PersonDeleteMode.WithoutReplacement);
        var result = await PersonDeleteData.ExecuteConfirmedAsync(personsDb, usersDb, "DOMAIN\\operator",
            preview.Preview!.Confirmation);
        Assert.Equal(PersonDeleteStatus.GateBlocked, result.Status);
        Assert.DoesNotContain(users.CommandLog, sql => sql == Procedure);
    }

    private static ScriptEntry PersonResponse(DbCommand command, Func<bool> verified)
    {
        if (command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot)
        {
            var personId = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
            return Script.Rows(Script.Row(("PersonId", personId), ("AccessLevel", personId == 7 ? 3 : 2),
                ("Verified", verified()), ("PersonType", personId == 7 ? 1 : 2), ("BusinessProjectId", null)));
        }
        if (command.CommandText == SQLQueries.SELECT_PersonInfo)
        {
            var personId = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
            return Script.Rows(Script.Row(("Id", personId), ("Name", personId == 7 ? "Источник" : "Замена"), ("CardType", personId == 7 ? 1 : 2)));
        }
        return Script.Rows();
    }

    private static ScriptEntry UserResponse(DbCommand command) => command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
        ? Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)))
        : command.CommandText == Procedure ? new ScriptEntry { AffectedRows = 1 } : Script.Rows();

    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);
}
