using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Transactions;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionLookupTests
{
    [Theory]
    [InlineData(TransactionDocumentKind.Basis, 1, 1)]
    [InlineData(TransactionDocumentKind.Proof, 12, 1)]
    [InlineData(TransactionDocumentKind.Contract, 1, 0)]
    [InlineData(TransactionDocumentKind.Basis, null, 0)]
    public async Task DocumentQuery_UsesWholeScope(TransactionDocumentKind kind, int? type, int completed)
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()]));
        using var db = Manager(connection);
        await TransactionDocuments.SearchAsync(db, new TransactionDocumentScope
        {
            Kind = kind, TransactionTypeId = type, PersonBeforeId = 10, PersonAfterId = 20, ContractDocumentId = 30
        }, "doc", 0, 9);
        var parameters = connection.ParameterLog.Single();
        Assert.Equal((int)kind, parameters["Kind"]);
        if (type is null) Assert.Equal(DBNull.Value, parameters["TransactionTypeId"]);
        else Assert.Equal(type, parameters["TransactionTypeId"]);
        Assert.Equal(10, parameters["PersonBeforeId"]);
        Assert.Equal(20, parameters["PersonAfterId"]);
        Assert.Equal(30, parameters["ContractDocumentId"]);
        Assert.Equal(completed, parameters["RequireCompleted"]);
        Assert.Equal("doc", parameters["Search"]);
    }

    [Fact]
    public async Task DocumentSource_CancelsOldContextEvenWhenTransportFinishesLate()
    {
        DapperColumnMapper.Initialize();
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var first = new ScriptEntry
        {
            Rows = [Document(1)], Started = started, Release = release, IgnoreCancellation = true
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([first, Script.Rows(Document(2))]));
        using var db = Manager(connection);
        using var source = new TransactionDocumentSelectDataSource(db, Scope(1));
        var old = source.SearchAsync(new ClaySelectSearchRequest { SearchText = "old", Limit = 8 });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Change(Scope(12));
        var pendingCurrent = source.SearchAsync(new ClaySelectSearchRequest { SearchText = "new", Limit = 8 });
        Assert.False(pendingCurrent.IsCompleted);
        release.SetResult();
        await Assert.ThrowsAsync<OperationCanceledException>(() => old);
        var current = await pendingCurrent.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, current.Items.Single().Id);
    }

    [Fact]
    public async Task DocumentSource_ABAAndCloseAcceptOnlyLatestSameId()
    {
        DapperColumnMapper.Initialize();
        var startedFirst = new TaskCompletionSource();
        var startedClosing = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var releaseClosing = new TaskCompletionSource();
        ScriptEntry Held(int type, string label, TaskCompletionSource? started = null, TaskCompletionSource? gate = null) => new()
        {
            Rows = [Document(77, label)], Started = started, Release = gate, IgnoreCancellation = true
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Held(1, "old A", startedFirst, release), Held(12, "old B", gate: release),
            Held(1, "current A", gate: release), Held(1, "closing A", startedClosing, releaseClosing)
        ]));
        using var db = Manager(connection);
        var source = new TransactionDocumentSelectDataSource(db, Scope(1));
        var firstA = source.GetByIdAsync(77);
        await startedFirst.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Change(Scope(12));
        var oldB = source.GetByIdAsync(77);
        source.Change(Scope(1));
        var currentA = source.GetByIdAsync(77);
        release.SetResult();
        await Assert.ThrowsAsync<OperationCanceledException>(() => firstA);
        await Assert.ThrowsAsync<OperationCanceledException>(() => oldB);
        Assert.Equal("current A", (await currentA.WaitAsync(TimeSpan.FromSeconds(5)))?.Name);
        Assert.Equal([1, 12, 1], connection.ParameterLog.Select(x => x["TransactionTypeId"]).ToArray());

        var closing = source.GetByIdAsync(77);
        await startedClosing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Dispose();
        releaseClosing.SetResult();
        await Assert.ThrowsAsync<OperationCanceledException>(() => closing);
    }

    [Fact]
    public async Task StoreQuery_PassesKeeperPeriodAndResourceIndependently()
    {
        var day = new DateTime(2028, 5, 20);
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()]));
        using var db = Manager(connection);
        await TransactionParties.StoresAsync(db, new TransactionStoreScope
        {
            PersonId = 10, KeeperId = 20, ResourceId = 30, Day = day
        }, "store", 42, 3);
        var p = connection.ParameterLog.Single();
        Assert.Equal(10, p["PersonId"]);
        Assert.Equal(20, p["KeeperId"]);
        Assert.Equal(30, p["ResourceId"]);
        Assert.Equal(day, p["Day"]);
        Assert.Equal(42, p["Id"]);
        Assert.Contains("ISNULL(s.От,'19800101')<=@Day", connection.CommandLog.Single());
        Assert.Contains("ISNULL(s.До,'20500101')>@Day", connection.CommandLog.Single());
        Assert.Contains("r.L<=selected.L AND r.R>=selected.R", connection.CommandLog.Single());
    }

    [Theory]
    [InlineData(TransactionDocumentKind.Basis, 1, 5)]
    [InlineData(TransactionDocumentKind.Basis, 12, 1)]
    [InlineData(TransactionDocumentKind.Proof, 1, 4)]
    [InlineData(TransactionDocumentKind.Proof, 12, 2)]
    [InlineData(TransactionDocumentKind.Contract, 1, 1)]
    [InlineData(TransactionDocumentKind.Annex, 12, 1)]
    public void DocumentFixedTypes_AreSharedBySearchAndCreateRules(TransactionDocumentKind kind,
        int type, int count)
    {
        Assert.Equal(count, TransactionDocuments.FixedTypes(kind, type).Count);
    }

    [Fact]
    public async Task DocumentCreate_RequiresSingleFixedTypeAndConfiguredUrl()
    {
        var empty = new ScriptedConnection(new Queue<ScriptEntry>());
        using var db = Manager(empty);
        Assert.Null(await TransactionDocuments.CreateAddressAsync(db, TransactionDocumentKind.Basis, 1));
        Assert.Empty(empty.CommandLog);

        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Value", "https://docs.invalid/create")))
        ]));
        using var documents = Manager(connection);
        Assert.Equal("https://docs.invalid/create", await TransactionDocuments.CreateAddressAsync(
            documents, TransactionDocumentKind.Contract, 1));
        Assert.Single(connection.CommandLog);
    }

    [Theory]
    [InlineData(202, true, 502)]
    [InlineData(303, true, 503)]
    [InlineData(505, true, null)]
    [InlineData(999, false, null)]
    [InlineData(null, false, null)]
    public void ContractStoreMatch_UsesFirstParticipantIndex(int? person, bool matched, int? store)
    {
        var contract = new ContractPartyStores
        {
            Person1 = 101, Person2 = 202, Person3 = 303, Person5 = 505,
            Store1 = 501, Store2 = 502, Store3 = 503
        };
        var result = TransactionParties.MatchContractStore(contract, person);
        Assert.Equal(matched, result.Matched);
        Assert.Equal(store, result.StoreId);
    }

    [Fact]
    public async Task StoreQuery_ZeroUeResourceMeansNoResourceRestriction()
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()]));
        using var db = Manager(connection);

        await TransactionParties.StoresAsync(db, new TransactionStoreScope
        {
            PersonId = 10, KeeperId = 20, ResourceId = 0, Day = new DateTime(2028, 5, 20)
        }, "", 42, 3);

        Assert.Equal(DBNull.Value, connection.ParameterLog.Single()["ResourceId"]);
    }

    private static TransactionDocumentScope Scope(int type) => new() { Kind = TransactionDocumentKind.Basis, TransactionTypeId = type };

    private static Dictionary<string, object?> Document(int id) => Document(id, "D" + id);

    private static Dictionary<string, object?> Document(int id, string name) => Script.Row(("КодДокумента", id),
        ("НазваниеДокумента", name), ("НомерДокумента", "N" + id), ("ДатаДокумента", DBNull.Value),
        ("TypeId", 1), ("Money", DBNull.Value), ("CurrencySymbol", ""));

    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
}
