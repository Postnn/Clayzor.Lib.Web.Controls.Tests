using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.PersonTypes;
using Kesco.App.Web.Persons.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P19: распределение типов, исключения, отмена и поколения.</summary>
public sealed class PersonTypeSelectionTests
{
    /// <summary>Распределение 0+2 не вызывает автоприсвоение и требует уточнения обеих тем.</summary>
    [Fact]
    public void ExtendedZeroAndTwoRequireChoiceWithoutMutation()
    {
        var plan = PersonTypeSelection.FromExtended([1, 2], [Type(201, 2, 20), Type(202, 2, 21)]);
        Assert.False(plan.CanApply);
        Assert.Equal([1, 2], plan.ThemesToClarify);
        Assert.Empty(plan.Rows);
    }

    /// <summary>Потомок заменяет связанного предка даже при цикле, не затрагивая соседнюю тему и не дублируя ID.</summary>
    [Fact]
    public void AddDescendantPreservesUnrelatedAndSurvivesCycle()
    {
        var current = new[] { Type(100, 10, 1), Type(300, 30, 3) };
        var themes = new[]
        {
            new PersonTheme(10, "Предок", 20, 1, 4, 1),
            new PersonTheme(20, "Потомок", 10, 2, 3, 1),
            new PersonTheme(30, "Соседняя", null, 5, 6, 1)
        };
        var plan = PersonTypeSelection.AddTheme(current, 20, [Type(200, 20, 2)], themes);
        Assert.True(plan.CanApply);
        Assert.Equal([200, 300], plan.Rows.Select(row => row.Id).Order().ToArray());
        var repeated = PersonTypeSelection.AddTheme(plan.Rows, 20, [Type(200, 20, 2)], themes);
        Assert.Equal([200, 300], repeated.Rows.Select(row => row.Id).Order().ToArray());
    }

    /// <summary>Два каталога подтверждаются вместе, пустой/посторонний набор и отмена не меняют состав.</summary>
    [Fact]
    public void CatalogChoiceIsAtomicAndKeepsNeighbours()
    {
        var current = new[] { Type(100, 10, 1), Type(300, 30, 3) };
        var options = new[] { Type(201, 20, 20), Type(202, 20, 21) };
        var confirmed = PersonTypeSelection.Confirm(current, 20, [202, 201], options);
        Assert.True(confirmed.CanApply);
        Assert.Equal([100, 201, 202, 300], confirmed.Rows.Select(row => row.Id).Order().ToArray());
        Assert.False(PersonTypeSelection.Confirm(confirmed.Rows, 20, [], options).CanApply);
        Assert.False(PersonTypeSelection.Confirm(confirmed.Rows, 20, [999], options).CanApply);
    }

    /// <summary>Сессия не применяет 0+2, отмена сохраняет прежний набор, явная очистка заменяет его пустым.</summary>
    [Fact]
    public async Task SessionSeparatesChoiceCancelAndClear()
    {
        var connection = new ScriptedConnection(new([
            TypedRows(AvailableRow(99, 9, 90)),
            TypedRows(AvailableRow(201, 2, 20), AvailableRow(202, 2, 21)),
            TypedRows(AvailableRow(99, 9, 90))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        using var session = new PersonTypeSelectionSession(db);
        session.Initialize([99]);
        Assert.False(await session.ReplaceFromExtendedAsync([1, 2]));
        Assert.Equal([99], session.SelectedIds);
        Assert.Equal([1, 2], session.ThemesToClarify);
        session.CancelChoice();
        Assert.Empty(session.ThemesToClarify);
        Assert.Equal([99], session.SelectedIds);
        Assert.True(await session.ReplaceFromExtendedAsync([]));
        Assert.Empty(session.SelectedIds);
        Assert.Equal(3, connection.CommandLog.Count);
    }

    /// <summary>K9: расширенный выбор сохраняет назначения, скрытые правами текущего чтения.</summary>
    [Fact]
    public async Task K9ExtendedChoicePreservesHiddenTypeIds()
    {
        var connection = new ScriptedConnection(new([
            TypedRows(AvailableRow(99, 9, 90)), TypedRows(AvailableRow(201, 2, 20))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        using var session = new PersonTypeSelectionSession(db);
        session.Initialize([99, 1000]);
        Assert.True(await session.ReplaceFromExtendedAsync([2]));
        Assert.Equal([201, 1000], session.SelectedIds);
        Assert.Equal(2, connection.CommandLog.Count);
    }

    /// <summary>Поздний список А после успешного Б не возвращает удалённый ID или старую подпись.</summary>
    [Fact]
    public void StaleExtendedResponseDoesNotReplaceLatest()
    {
        using var db = new DbManager("Server=fixture", null, () => new ScriptedConnection(new(), false));
        using var session = new PersonTypeSelectionSession(db);
        var apply = typeof(PersonTypeSelectionSession).GetMethod("Apply",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        const long firstVersion = 0;
        session.CancelChoice();
        var second = new PersonTypeSelectionPlan([Type(202, 2, 20)], []);
        Assert.True((bool)apply.Invoke(session, [second, 1L, Array.Empty<int>()])!);
        var first = new PersonTypeSelectionPlan([Type(101, 1, 10)], []);
        Assert.False((bool)apply.Invoke(session, [first, firstVersion, Array.Empty<int>()])!);
        Assert.Equal([202], session.SelectedIds);
        Assert.Equal("Б", Assert.Single(session.Current).ThemeName);
    }

    /// <summary>Чтение текущих типов использует XML-параметр и не обращается к БД для пустого набора.</summary>
    [Fact]
    public async Task CurrentTypesReadByIdsWithoutExpandingScope()
    {
        var connection = new ScriptedConnection(new([TypedRows(AvailableRow(100, 10, 1))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var lookup = new PersonTypeLookup(db);
        Assert.Empty(await lookup.ByIdsAsync([]));
        Assert.Empty(connection.CommandLog);
        var rows = await lookup.ByIdsAsync([new PersonTypeKey(100), new PersonTypeKey(100)]);
        Assert.Equal(100, Assert.Single(rows).Id);
        Assert.Equal("<id>100</id>", connection.ParameterLog[0]["TypeIds"]);
        Assert.Contains("vwТипыЛицСотрудника", connection.CommandLog[0]);
    }

    internal static ScriptEntry TypedRows(params Dictionary<string, object?>[] rows)
    {
        var table = new System.Data.DataTable();
        foreach (var name in rows[0].Keys)
        {
            var type = rows.Select(row => row[name]).FirstOrDefault(value => value is not null)?.GetType() ?? typeof(string);
            table.Columns.Add(name, type);
        }
        foreach (var row in rows) table.Rows.Add(row.Values.Select(value => value ?? DBNull.Value).ToArray());
        return new ScriptEntry { ReaderFactory = () => table.CreateDataReader() };
    }

    private static AvailablePersonType Type(int id, int theme, int catalog) =>
        new(id, catalog, theme, $"Каталог {catalog}", ((char)('А' + theme - 1)).ToString());

    private static Dictionary<string, object?> AvailableRow(int id, int theme, int catalog) => Script.Row(
        ("Id", id), ("CatalogId", catalog), ("ThemeId", theme),
        ("CatalogName", $"Каталог {catalog}"), ("ThemeName", ((char)('А' + theme - 1)).ToString()));
}
