using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionReplaceSetTests
{
    [Fact]
    public async Task Replace_DeletesAndInsertsOnceBeforeSingleCommit()
    {
        var original = Existing();
        var inserted = Stored(NewRow(), 501);
        var connection = Connection(Grant(), Grant(), Row(original), Script.Scalar(1), Script.Rows(),
            Type(), Script.Scalar(501), Row(inserted), Row(inserted));
        using var db = Manager(connection);
        var result = await Core(db, original, NewRow());
        Assert.Equal(TransactionWriteStatus.Saved, result.Status);
        Assert.Equal(501, result.Ids.Single());
        Assert.Equal(1, connection.CommittedTransactions);
        var commands = connection.CommandLog;
        Assert.True(commands.FindIndex(x => x.Contains("DELETE FROM")) < commands.FindIndex(x => x.Contains("INSERT INTO")));
    }

    [Fact]
    public async Task Replace_ConflictDoesNotDelete()
    {
        var original = Existing();
        var changed = original.Clone();
        changed.ChangedAt = changed.ChangedAt!.Value.AddMinutes(1);
        var connection = Connection(Grant(), Grant(), Row(changed));
        using var db = Manager(connection);
        var result = await Core(db, original, NewRow());
        Assert.Equal(TransactionWriteStatus.Conflict, result.Status);
        Assert.Equal(1, connection.RolledBackTransactions);
        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("DELETE FROM"));
    }

    [Fact]
    public async Task Replace_FailureAfterDeleteRollsBackBeforeCommit()
    {
        var original = Existing();
        var connection = Connection(Grant(), Grant(), Row(original), Script.Scalar(1), Script.Rows(), Type(),
            Script.Error(new InvalidOperationException("insert")));
        using var db = Manager(connection);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Core(db, original, NewRow()));
        Assert.Equal(1, connection.RolledBackTransactions);
        Assert.Equal(0, connection.CommittedTransactions);
    }

    [Fact]
    public async Task Replace_CommitUnknownContainsNewIds()
    {
        var original = Existing();
        var inserted = Stored(NewRow(), 501);
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Grant(), Grant(), Row(original), Script.Scalar(1), Script.Rows(), Type(), Script.Scalar(501), Row(inserted)
        ]))
        { AllowTransactions = true, CommitFailure = new InvalidOperationException("unknown") };
        using var db = Manager(connection);
        var error = await Assert.ThrowsAsync<TransactionCommitUnknownException>(() => Core(db, original, NewRow()));
        Assert.Equal(501, error.Ids.Single());
        Assert.Equal(0, connection.CommittedTransactions);
    }

    [Fact]
    public async Task Replace_SourceVersionConflictStopsBeforeDelete()
    {
        var original = Existing();
        var stamp = original.ChangedAt!.Value;
        var connection = Connection(Grant(), Grant(), Script.Rows(Script.Row(("Id", 900), ("ChangedAt", stamp.AddMinutes(1)))));
        using var db = Manager(connection);
        var result = await CoreWithStamps(db, original, [NewRow()], new Dictionary<int, DateTime> { [900] = stamp });
        Assert.Equal(TransactionWriteStatus.Conflict, result.Status);
        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("DELETE FROM") || x.Contains("INSERT INTO"));
    }

    [Fact]
    public async Task Replace_FailureAfterFirstNewRowRollsBackEverything()
    {
        var original = Existing();
        var first = Stored(NewRow(), 501);
        var second = NewRow();
        second.Description = "second";
        var connection = Connection(Grant(), Grant(), Row(original), Script.Scalar(1), Script.Rows(),
            Type(), Script.Scalar(501), Row(first), Type(), Script.Error(new InvalidOperationException("second")));
        using var db = Manager(connection);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Core(db, original, NewRow(), second));
        Assert.Equal(1, connection.RolledBackTransactions);
        Assert.Equal(0, connection.CommittedTransactions);
    }

    private static Task<TransactionSetWriteResult> Core(DbManager db, FinancialTransaction original,
        params FinancialTransaction[] rows) => CoreWithStamps(db, original, rows, null);

    private static Task<TransactionSetWriteResult> CoreWithStamps(DbManager db, FinancialTransaction original,
        FinancialTransaction[] rows, IReadOnlyDictionary<int, DateTime>? stamps) =>
        TransactionWriteCoordinator.ReplaceSetCoreAsync(db, new Employee { Id = 54 },
            new TransactionAccess { CanBrowse = true, CanCreate = true, CanDelete = true, WriteRealization = true },
            [original], rows, default, stamps);

    private static FinancialTransaction Existing() => Stored(NewRow(), 42);
    private static FinancialTransaction NewRow() => new()
    {
        TypeId = 12, GroupId = 2, Date = new DateTime(2028, 1, 1), BasisDocumentId = 101,
        ProofDocumentId = 102, ContractDocumentId = 103, AnnexDocumentId = 104,
        PersonBeforeId = 201, PersonAfterId = 202, StoreBeforeId = 301, StoreAfterId = 302,
        ProjectBeforeId = 401, ProjectAfterId = 402, AmountRub = 500, CurrencyId = 900,
        Amount = 10, ResourceId = 777, Quantity = 2.5m, Description = "new"
    };
    private static FinancialTransaction Stored(FinancialTransaction row, int id)
    {
        var result = row.Clone(); result.Id = id; result.ChangedBy = 54;
        result.ChangedAt = new DateTime(2028, 1, 2, 1, 2, 3, DateTimeKind.Utc); return result;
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
        ("КодРесурса", V(x.ResourceId)), ("Количество", V(x.Quantity)),
        ("Примечание", V(x.Description)), ("Изменил", V(x.ChangedBy)), ("Изменено", V(x.ChangedAt))));
    private static object V(object? value) => value ?? DBNull.Value;
    private static ScriptedConnection Connection(params ScriptEntry[] entries) =>
        new(new Queue<ScriptEntry>(entries)) { AllowTransactions = true };
    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
}
