using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет read-only контракты Persons и маппинг результата сохранения.</summary>
public class PersonAccessDataTests
{
    private static DbManager Database(params ScriptEntry[] entries)
    {
        DapperColumnMapper.Initialize();
        return new DbManager("Server=fixture", null, () => new ScriptedConnection(new(entries), false));
    }

    /// <summary>Код лица передаётся параметром, а подтверждённый уровень сохраняется.</summary>
    [Fact]
    public async Task AccessLevelUsesPersonIdAndDefinedValue()
    {
        DapperColumnMapper.Initialize();
        var connection = new ScriptedConnection(new([Script.Rows(Script.Row(("AccessLevel", 2)))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var level = await PersonAccessData.GetAccessLevelAsync(db, 42);
        Assert.Equal(PersonAccessLevel.ResponsibleForPerson, level);
        Assert.Equal(42, connection.ParameterLog.Single()["PersonId"]);
        Assert.Contains("fn_Лица_УровеньДоступа", connection.CommandLog.Single());
    }

    /// <summary>Пустой ответ и неизвестный уровень не превращаются в разрешение.</summary>
    [Fact]
    public async Task AccessLevelRejectsEmptyAndUnknownValues()
    {
        using var empty = Database(Script.Rows());
        await Assert.ThrowsAsync<InvalidOperationException>(() => PersonAccessData.GetAccessLevelAsync(empty, 1));
        using var overflow = Database(Script.Rows(Script.Row(("AccessLevel", 256))));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PersonAccessData.GetAccessLevelAsync(overflow, 1));
        using var unknown = Database(Script.Rows(Script.Row(("AccessLevel", 9))));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PersonAccessData.GetAccessLevelAsync(unknown, 1));
    }

    /// <summary>SQL-отказ не подменяется пустым набором или разрешением.</summary>
    [Fact]
    public async Task AccessLevelPropagatesSqlFailure()
    {
        var expected = SqlExceptionFactory.Create(207, "fixture access failure");
        var connection = new ScriptedConnection(new([Script.Error(expected)]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var actual = await Assert.ThrowsAsync<SqlException>(() => PersonAccessData.GetAccessLevelAsync(db, 1));
        Assert.Same(expected, actual);
    }

    /// <summary>Отмена пробрасывается без чтения или подмены результата.</summary>
    [Fact]
    public async Task AccessLevelPropagatesCancellation()
    {
        using var db = Database(Script.Rows(Script.Row(("AccessLevel", 1))));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PersonAccessData.GetAccessLevelAsync(db, 1, cancellation.Token));
    }

    /// <summary>Unicode, NULL и Granted сохраняются, а NewID не отделяется от совпадений.</summary>
    [Fact]
    public async Task SaveIssueMapsUnicodeNullAndKeepsNewId()
    {
        using var db = Database(Script.Rows(Script.Row(
            ("R", 0), ("КодЛица", 7), ("Кличка", "Тест Я"), ("Поле", "ИНН"),
            ("Значение", DBNull.Value), ("Доступ", true))));
        var issue = (await db.QueryRequiredAsync<PersonSaveIssue>("fixture")).Single();
        Assert.Equal("Тест Я", issue.Nickname);
        Assert.Equal("ИНН", issue.Field);
        Assert.Null(issue.Value);
        Assert.True(issue.Granted);
        var result = new PersonSaveResult(17, [issue]);
        Assert.Equal(17, result.NewId);
        Assert.Same(issue, Assert.Single(result.Issues));
    }
}
