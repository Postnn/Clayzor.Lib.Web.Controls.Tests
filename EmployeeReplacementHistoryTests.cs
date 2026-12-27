using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P45: направления замещений и отсутствие записи при чтении истории.</summary>
public sealed class EmployeeReplacementHistoryTests
{
    /// <summary>Действующее, будущее, завершённое и чужое замещения сохраняют исходные коды и не вызывают DML.</summary>
    [Fact]
    public async Task HistoryReadsBothDirectionsWithoutChangingRows()
    {
        var rows = new[]
        {
            Row(1, 42, 43, "2026-12-24", "2026-12-25"),
            Row(2, 42, 44, "2027-01-01", "2027-01-02"),
            Row(3, 45, 42, "2026-01-01", "2026-01-02"),
            Row(4, 45, 46, "2026-12-24", "2026-12-25")
        };
        using var connection = new ScriptedConnection(new([Script.Rows(rows)]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var history = await EmployeeReplacementHistory.ReadAsync(db, 42);
        Assert.Equal(4, history.Count);
        Assert.Equal(rows.Select(row => (DateTime)row["StartDate"]!), history.Select(row => row.StartDate));
        Assert.Equal(rows.Select(row => (DateTime)row["ReturnDate"]!), history.Select(row => row.ReturnDate));
        Assert.Equal([1, 2], EmployeeReplacementHistory.ReplacedByOthers(history, 42).Select(row => row.Id));
        Assert.Equal([3], EmployeeReplacementHistory.ReplacesOthers(history, 42).Select(row => row.Id));
        Assert.Empty(EmployeeReplacementHistory.ReplacedByOthers(history, 42).Where(row => row.DeputyId == 42));
        Assert.Empty(EmployeeReplacementHistory.ReplacesOthers(history, 42).Where(row => row.EmployeeId == 42));
        var sql = Assert.Single(connection.CommandLog);
        Assert.DoesNotContain("UPDATE ", sql);
        Assert.DoesNotContain("INSERT ", sql);
        Assert.DoesNotContain("DELETE ", sql);
        Assert.Equal(42, connection.ParameterLog[0]["EmployeeId"]);
    }

    /// <summary>Перепутанное направление не относится к текущему сотруднику, независимо от дат и состояния строки.</summary>
    [Fact]
    public void DirectionUsesImmutableSideIds()
    {
        var rows = new[] { new EmployeeReplacementHistoryItem { Id = 1, EmployeeId = 42, DeputyId = 43 } };
        Assert.Empty(EmployeeReplacementHistory.ReplacedByOthers(rows, 43));
        Assert.Single(EmployeeReplacementHistory.ReplacesOthers(rows, 43));
        Assert.Empty(EmployeeReplacementHistory.ReplacesOthers(rows, 99));
    }

    private static Dictionary<string, object?> Row(int id, int employeeId, int deputyId, string from, string to) => Script.Row(
        ("Id", id), ("EmployeeId", employeeId), ("EmployeeName", $"Сотрудник {employeeId}"),
        ("DeputyId", deputyId), ("DeputyName", $"Сотрудник {deputyId}"),
        ("StartDate", DateTime.Parse(from)), ("ReturnDate", DateTime.Parse(to)),
        ("Notes", "История"), ("ChangedAt", DateTime.Parse("2026-12-01")));
}
