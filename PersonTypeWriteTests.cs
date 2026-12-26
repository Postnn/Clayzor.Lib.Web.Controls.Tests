using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Services;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P20: атомарная разность, права, идемпотентность и индикатор записи.</summary>
public sealed class PersonTypeWriteTests
{
    /// <summary>{A,B} заменяется на {B,C} двумя вызовами; повтор не вызывает DML, скрытые/служебные сохранены.</summary>
    [Fact]
    public async Task DiffAndIdempotencePreserveInvisibleAndServiceAssignments()
    {
        var connection = new ScriptedConnection(new([
            Current(1, 0, true, 2, 0, true, 99, 0, false, 500, 4, true), Access(3), Allowed(2, 3), Write(), Write(),
            Current(1, 0, true, 2, 0, true, 99, 0, false, 500, 4, true), Access(3), Allowed(1, 2)
        ]), false) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        var changed = await PersonTypeWriteData.SaveAsync(db, Request([1, 2], [2, 3]));
        var repeated = await PersonTypeWriteData.SaveAsync(db, Request([1, 2], [1, 2]));
        Assert.Equal(PersonTypeSaveStatus.Saved, changed);
        Assert.Equal(PersonTypeSaveStatus.NoChanges, repeated);
        var writes = connection.CommandLog.Select((sql, index) => (sql, index))
            .Where(item => item.sql == SQLQueries.SP_PersonTypeWrite).ToArray();
        Assert.Equal(2, writes.Length);
        Assert.Equal(1, connection.ParameterLog[writes[0].index]["КодТипаЛица"]);
        Assert.Equal(2, connection.ParameterLog[writes[0].index]["WhatDo"]);
        Assert.Equal(3, connection.ParameterLog[writes[1].index]["КодТипаЛица"]);
        Assert.Equal(1, connection.ParameterLog[writes[1].index]["WhatDo"]);
        Assert.Equal(2, connection.CommittedTransactions);
    }

    /// <summary>Ошибка второго вызова откатывает первый и не подтверждает транзакцию.</summary>
    [Fact]
    public async Task SecondWriteFailureRollsBackFirst()
    {
        var connection = new ScriptedConnection(new([
            Current(1, 0, true, 2, 0, true), Access(3), Allowed(2, 3), Write(),
            new ScriptEntry { Exception = SqlExceptionFactory.Create(50000, "second") }
        ]), false) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        await Assert.ThrowsAsync<SqlException>(() => PersonTypeWriteData.SaveAsync(db, Request([1, 2], [2, 3])));
        Assert.Equal(0, connection.CommittedTransactions);
        Assert.Equal(1, connection.RolledBackTransactions);
        Assert.Equal(2, connection.CommandLog.Count(sql => sql == SQLQueries.SP_PersonTypeWrite));
    }

    /// <summary>Пустой обязательный набор отклонён без SQL; конфликт и отзыв права не вызывают DML.</summary>
    [Fact]
    public async Task RequiredEmptyConflictAndRevocationAreSafe()
    {
        using var emptyConnection = new ScriptedConnection(new(), false);
        using var emptyDb = new DbManager("Server=fixture", null, () => emptyConnection);
        Assert.Equal(PersonTypeSaveStatus.Denied, await PersonTypeWriteData.SaveAsync(emptyDb, Request([], [])));
        Assert.Empty(emptyConnection.CommandLog);

        var conflictConnection = new ScriptedConnection(new([Current(1, 0, true), Access(3)]), false) { AllowTransactions = true };
        using var conflictDb = new DbManager("Server=fixture", null, () => conflictConnection);
        Assert.Equal(PersonTypeSaveStatus.Conflict, await PersonTypeWriteData.SaveAsync(conflictDb, Request([9], [1])));
        Assert.Empty(conflictConnection.CommandLog.Where(sql => sql == SQLQueries.SP_PersonTypeWrite));
        Assert.Equal(1, conflictConnection.RolledBackTransactions);

        var deniedConnection = new ScriptedConnection(new([Current(1, 0, true), Access(0)]), false) { AllowTransactions = true };
        using var deniedDb = new DbManager("Server=fixture", null, () => deniedConnection);
        Assert.Equal(PersonTypeSaveStatus.Denied, await PersonTypeWriteData.SaveAsync(deniedDb, Request([1], [1])));
        Assert.Empty(deniedConnection.CommandLog.Where(sql => sql == SQLQueries.SP_PersonTypeWrite));
    }

    /// <summary>ФЛ может снять последний тип; это не меняет запрет пустого обязательного набора ЮЛ.</summary>
    [Fact]
    public async Task NaturalPersonMayBecomeEmpty()
    {
        var connection = new ScriptedConnection(new([Current(1, 0, true), Access(3, 2), Write()]), false) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        var request = Request([1], []) with { PersonType = 2 };
        Assert.Equal(PersonTypeSaveStatus.Saved, await PersonTypeWriteData.SaveAsync(db, request));
        Assert.Single(connection.CommandLog.Where(sql => sql == SQLQueries.SP_PersonTypeWrite));
        Assert.Equal(1, connection.CommittedTransactions);
    }

    /// <summary>Saving снимается после успеха/отказа/ошибки, повторная запись отклонена, refresh вызывается только для успеха.</summary>
    [Fact]
    public async Task SavingResetsAndRefreshesOnlyTargetAfterSuccess()
    {
        using var db = new DbManager("Server=fixture", null, () => new ScriptedConnection(new(), false));
        using var session = new PersonTypeSelectionSession(db);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshed = new List<int>();
        var pending = session.SaveAsync(15, async _ => { await release.Task; return PersonTypeSaveStatus.Saved; },
            (section, _) => { refreshed.Add(section); return Task.CompletedTask; });
        Assert.True(session.Saving);
        Assert.Equal(PersonTypeSaveStatus.Conflict, await session.SaveAsync(15,
            _ => Task.FromResult(PersonTypeSaveStatus.Saved), (_, _) => Task.CompletedTask));
        release.SetResult();
        Assert.Equal(PersonTypeSaveStatus.Saved, await pending);
        Assert.False(session.Saving);
        Assert.Equal([15], refreshed);
        Assert.Equal(PersonTypeSaveStatus.Denied, await session.SaveAsync(15,
            _ => Task.FromResult(PersonTypeSaveStatus.Denied), (_, _) => Task.CompletedTask));
        Assert.Equal([15], refreshed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SaveAsync(15,
            _ => throw new InvalidOperationException("failure"), (_, _) => Task.CompletedTask));
        Assert.False(session.Saving);
    }

    private static PersonTypeWriteRequest Request(int[] expected, int[] desired) => new(7, 1, 4, expected, desired);
    private static ScriptEntry Access(int level, int type = 1) => Script.Rows(Script.Row(("PersonId", 7), ("PersonType", type), ("AccessLevel", level), ("Verified", true)));
    private static ScriptEntry Allowed(params int[] ids) => Script.Rows(ids.Select(id => Script.Row(("КодТипаЛица", id))).ToArray());
    private static ScriptEntry Write() => new() { AffectedRows = 1 };

    private static ScriptEntry Current(params object[] values)
    {
        var rows = new List<Dictionary<string, object?>>();
        for (var index = 0; index < values.Length; index += 3)
            rows.Add(Script.Row(("TypeId", values[index]), ("EmployeeId", values[index + 1]), ("Visible", values[index + 2])));
        return Script.Rows(rows.ToArray());
    }

    /// <summary>Переданный вид ФЛ не разрешает снимать последний тип ЮЛ.</summary>
    [Fact]
    public async Task Pe040ActualKindWins()
    {
        var connection = new ScriptedConnection(new([Current(1, 0, true), Access(3, 1), Write()]), false) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        var status = await PersonTypeWriteData.SaveAsync(db, Request([1], []) with { PersonType = 2 });
        Assert.Equal(PersonTypeSaveStatus.Denied, status);
        Assert.DoesNotContain(SQLQueries.SP_PersonTypeWrite, connection.CommandLog);
        Assert.Equal(0, connection.CommittedTransactions);
    }
}
