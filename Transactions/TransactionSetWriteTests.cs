using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionSetWriteTests
{
    [Fact]
    public async Task Set_CommitsOnceAndReturnsEveryId()
    {
        var rows = Rows();
        var stored = rows.Select((x, i) => Stored(x, 501 + i)).ToArray();
        var connection = Connection(Grant(), Script.Rows(), Type(), Script.Scalar(501), Row(stored[0]),
            Type(), Script.Scalar(502), Row(stored[1]), Row(stored[0]), Row(stored[1]));
        using var db = Manager(connection);
        var result = await Core(db, rows);
        Assert.Equal(TransactionWriteStatus.Saved, result.Status);
        Assert.Equal([501, 502], result.Ids);
        Assert.Equal(2, result.Rows.Count);
        Assert.Equal(1, connection.CommittedTransactions);
        Assert.Equal(2, connection.CommandLog.Count(x => x.Contains("INSERT INTO dbo.vwТранзакции")));
    }

    [Fact]
    public async Task Set_RollsBackFirstInsertWhenSecondFails()
    {
        var rows = Rows();
        var first = Stored(rows[0], 501);
        var connection = Connection(Grant(), Script.Rows(), Type(), Script.Scalar(501), Row(first), Type(),
            Script.Error(new InvalidOperationException("second")));
        using var db = Manager(connection);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Core(db, rows));
        Assert.Equal(1, connection.RolledBackTransactions);
        Assert.Equal(0, connection.CommittedTransactions);
    }

    [Fact]
    public async Task Set_CommitUnknownContainsAllIds()
    {
        var rows = Rows();
        var stored = rows.Select((x, i) => Stored(x, 501 + i)).ToArray();
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Grant(), Script.Rows(), Type(), Script.Scalar(501), Row(stored[0]), Type(), Script.Scalar(502), Row(stored[1])
        ]))
        { AllowTransactions = true, CommitFailure = new InvalidOperationException("unknown") };
        using var db = Manager(connection);
        var error = await Assert.ThrowsAsync<TransactionCommitUnknownException>(() => Core(db, rows));
        Assert.Equal([501, 502], error.Ids);
        Assert.True(error.Creating);
    }

    [Fact]
    public async Task Set_ReadFailureAfterCommitIsNotRollback()
    {
        var rows = Rows();
        var stored = rows.Select((x, i) => Stored(x, 501 + i)).ToArray();
        var connection = Connection(Grant(), Script.Rows(), Type(), Script.Scalar(501), Row(stored[0]),
            Type(), Script.Scalar(502), Row(stored[1]), Script.Error(new InvalidOperationException("read")));
        using var db = Manager(connection);
        var result = await Core(db, rows);
        Assert.Equal(TransactionWriteStatus.ReadFailed, result.Status);
        Assert.True(result.Committed);
        Assert.Equal(1, connection.CommittedTransactions);
    }

    private static Employee Actor()
    {
        var employee = new Employee { Id = 54 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)Роли.Финансист_реализации, PersonId = 0 }]);
        return employee;
    }

    private static Task<TransactionSetWriteResult> Core(DbManager db, FinancialTransaction[] rows) =>
        TransactionWriteCoordinator.CreateSetCoreAsync(db, Actor(),
            new TransactionAccess { CanBrowse = true, CanCreate = true, WriteRealization = true }, rows, default);

    private static FinancialTransaction[] Rows() => [Valid("A"), Valid("B")];

    private static FinancialTransaction Valid(string description) => new()
    {
        TypeId = 12, GroupId = 2, Date = new DateTime(2028, 1, 1), BasisDocumentId = 101,
        ProofDocumentId = 102, ContractDocumentId = 103, AnnexDocumentId = 104,
        PersonBeforeId = 201, PersonAfterId = 202, StoreBeforeId = 301, StoreAfterId = 302,
        ProjectBeforeId = 401, ProjectAfterId = 402, AmountRub = 500, CurrencyId = 900,
        Amount = 10, ResourceId = 777, Quantity = 2.5m, Description = description
    };

    private static FinancialTransaction Stored(FinancialTransaction row, int id)
    {
        var result = row.Clone();
        result.Id = id;
        result.ChangedBy = 54;
        result.ChangedAt = new DateTime(2028, 1, 2, 1, 2, 3, DateTimeKind.Utc);
        return result;
    }

    private static ScriptEntry Grant() => Script.Rows(Script.Row(("CanBrowse", true), ("CanSelect", true),
        ("CanInsert", true), ("CanUpdate", true), ("CanDelete", true)));
    private static ScriptEntry Type() => Script.Rows(Script.Row(("Id", 12), ("GroupId", 2)));

    private static ScriptEntry Row(FinancialTransaction x) => Script.Rows(Script.Row(
        ("КодТранзакции", x.Id), ("КодТипаТранзакции", V(x.TypeId)), ("КодГруппыТиповТранзакций", V(x.GroupId)),
        ("Дата", V(x.Date)), ("КодДокументаОснования", V(x.BasisDocumentId)),
        ("КодДокументаПодтверждения", V(x.ProofDocumentId)), ("КодДокументаДоговора", V(x.ContractDocumentId)),
        ("КодДокументаПриложения", V(x.AnnexDocumentId)), ("КодДокументаСФ", V(x.InvoiceDocumentId)),
        ("КодХранителяДо", V(x.KeeperBeforeId)), ("КодХранителяПосле", V(x.KeeperAfterId)),
        ("КодЛицаДО", V(x.PersonBeforeId)), ("КодЛицаПОСЛЕ", V(x.PersonAfterId)),
        ("КодСкладаДО", V(x.StoreBeforeId)), ("КодСкладаПОСЛЕ", V(x.StoreAfterId)),
        ("КодБизнесПроектаДО", V(x.ProjectBeforeId)), ("КодБизнесПроектаПОСЛЕ", V(x.ProjectAfterId)),
        ("СуммаРуб", V(x.AmountRub)), ("КодВалюты", V(x.CurrencyId)), ("Сумма", V(x.Amount)),
        ("КодРесурса", V(x.ResourceId)), ("Количество", V(x.Quantity)), ("Примечание", V(x.Description)),
        ("Изменил", V(x.ChangedBy)), ("Изменено", V(x.ChangedAt))));

    private static object V(object? value) => value ?? DBNull.Value;
    private static ScriptedConnection Connection(params ScriptEntry[] entries) =>
        new(new Queue<ScriptEntry>(entries)) { AllowTransactions = true };
    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
}
