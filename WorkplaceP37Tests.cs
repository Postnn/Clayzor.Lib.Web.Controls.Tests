using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P37 на изолированном транспорте: запрет, отмена, подтверждение и отказ записи.</summary>
public sealed class WorkplaceP37Tests
{
    /// <summary>Организованное место и отмена обязательного вопроса не выполняют DML.</summary>
    [Fact]
    public async Task ProtectedAndRejectedConfirmationDoNotWrite()
    {
        using var connection = new ScriptedConnection(new(), false);
        using var db = Db(connection);
        var protectedPlace = State("<Protected>1</Protected>");
        Assert.False(await protectedPlace.SaveAsync(db, "DOMAIN\\operator", 4, true));
        var confirmation = State("<Occupant><Id>3</Id><Name>Петров</Name><PersonId>32</PersonId></Occupant>");
        Assert.False(await confirmation.SaveAsync(db, "DOMAIN\\operator", 4, false));
        Assert.Empty(connection.CommandLog);
    }

    /// <summary>Подтверждение совместной работы вызывает штатный UPDATE один раз; нулевой результат не является успехом.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public async Task ConfirmedSaveUsesExistingCommandAndHonorsResult(int scalar, bool expected)
    {
        using var connection = new ScriptedConnection(new([
            Script.Rows(Script.Row(("Value", 1))), new ScriptEntry { Scalar = scalar }
        ]), false);
        using var db = Db(connection);
        var state = State("<Occupant><Id>3</Id><Name>Петров</Name><PersonId>32</PersonId></Occupant>");
        Assert.Equal(expected, await state.SaveAsync(db, "DOMAIN\\operator", 4, true));
        Assert.Equal(2, connection.CommandLog.Count);
        var sql = connection.CommandLog[^1];
        Assert.Equal(SQLQueries.UPDATE_WorkplaceState, sql);
        Assert.Equal(42, connection.ParameterLog[0]["EmployeeId"]);
        Assert.Equal(4, connection.ParameterLog[0]["ActorId"]);
    }

    /// <summary>PE-027: отсутствие роли запрещает чтение и DML даже при действующем SID.</summary>
    [Fact]
    public async Task MissingRoleBlocksReadAndSave()
    {
        using var connection = new ScriptedConnection(new([
            Script.Rows(Script.Row(("Value", 0))), Script.Rows(Script.Row(("Value", 0)))
        ]), false);
        using var db = Db(connection);
        Assert.Null(await EmployeeWorkplace.ReadAuthorizedAsync(db, "DOMAIN\\operator", 4, 42, 1, 2));
        var state = State("<Occupant><Id>3</Id><Name>Петров</Name><PersonId>32</PersonId></Occupant>");
        Assert.False(await state.SaveAsync(db, "DOMAIN\\operator", 4, true));
        Assert.DoesNotContain(connection.CommandLog, sql => sql == SQLQueries.UPDATE_WorkplaceState);
        Assert.Equal(2, connection.CommandLog.Count);
    }

    /// <summary>То же место не требует записи; исчезнувшее расположение не даёт объекта для команды.</summary>
    [Fact]
    public async Task UnchangedAndMissingPlaceAreSafe()
    {
        using var connection = new ScriptedConnection(new([Script.Rows()]), false);
        using var db = Db(connection);
        var same = State("", 1, 1);
        Assert.True(same.Check().Unchanged);
        Assert.False(await same.SaveAsync(db, "DOMAIN\\operator", 4, false));
        Assert.Null(await EmployeeWorkplace.ReadAsync(db, 42, 1, 2));
        Assert.Single(connection.CommandLog);
    }

    private static EmployeeWorkplace State(string body, int? source = 1, int? target = 2) =>
        (EmployeeWorkplace)Activator.CreateInstance(typeof(EmployeeWorkplace),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
            null, [$"<State><Employee>Иванов</Employee><PlaceType>1</PlaceType>{body}</State>", 42, source, target], null)!;

    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);
}
