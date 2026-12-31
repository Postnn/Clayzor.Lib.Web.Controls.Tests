using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionAdditionalTests
{
    [Theory]
    [InlineData(2297, 13)]
    [InlineData(2338, 13)]
    [InlineData(2237, 11)]
    public async Task WarehouseTypes_UseZeroRubAndExpectedLinks(int type, int expectedType)
    {
        var source = Source(type);
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Units()]));
        using var db = Manager(connection);
        var row = (await TransactionFill.BuildAdditionalAsync(db, new FinancialTransaction(), source)).Single();
        Assert.Equal(expectedType, row.TypeId);
        Assert.Equal(0m, row.Amount);
        Assert.Equal(0m, row.AmountRub);
        Assert.Equal(183, row.CurrencyId);
        Assert.Equal(24m, row.Quantity);
        Assert.Equal(source.DocumentId, row.ProofDocumentId);
        Assert.Equal(type == 2338 ? -3 : 60, row.StoreAfterId);
        Assert.Equal(type == 2338 ? null : 40, row.ProjectAfterId);
        Assert.Equal(type == 2297 ? 70 : null, row.BasisDocumentId);
        Assert.Equal(type == 2237 ? 71 : null, row.ContractDocumentId);
    }

    [Fact]
    public async Task Claim_UsesRawQuantityAndSumWithoutVat()
    {
        var source = Source(2176) with
        {
            PersonBefore = 101,
            PersonAfter = 202,
            ProjectBefore = 301,
            ProjectAfter = 402,
            Contract = 70,
            Annex = 80,
            CurrencyId = (int)Валюты.Рубль
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>());
        using var db = Manager(connection);
        var row = (await TransactionFill.BuildAdditionalAsync(db, new FinancialTransaction(), source)).Single();
        Assert.Equal(42, row.TypeId);
        Assert.Equal(12m, row.Quantity);
        Assert.Equal(100m, row.Amount);
        Assert.Equal(100m, row.AmountRub);
        Assert.Equal(101, row.PersonBeforeId);
        Assert.Equal(202, row.PersonAfterId);
        Assert.Equal(70, row.ContractDocumentId);
        Assert.Equal(80, row.AnnexDocumentId);
        Assert.Empty(connection.CommandLog);
    }

    [Fact]
    public async Task AktSliva_IsNotAcceptedWithoutFactoryEntry()
    {
        await Assert.ThrowsAsync<FormatException>(() => TransactionFill.BuildAdditionalAsync(
            Manager(new ScriptedConnection(new Queue<ScriptEntry>())), new FinancialTransaction(), Source(2349)));
    }

    private static AdditionalOperationSource Source(int type) => new()
    {
        DocumentTypeId = type, DocumentId = 500, DocumentDate = new DateTime(2028, 1, 1), Description = "Doc",
        PersonBefore = 10, PersonAfter = 20, ProjectBefore = 30, ProjectAfter = 40,
        Basis = type == 2297 ? 70 : null, Contract = type == 2237 ? 71 : null,
        Positions =
        [
            new ServiceLineSource
            {
                Id = 1, ResourceId = 900, Quantity = 12, Total = 100, UnitId = 2,
                StoreBeforeId = 50, StoreAfterId = 60
            }
        ]
    };

    private static ScriptEntry Units() => Script.Rows(
        Script.Row(("Id", 900), ("UnitId", 1), ("ExtraId", DBNull.Value), ("ExtraUnitId", DBNull.Value), ("Coefficient", DBNull.Value)),
        Script.Row(("Id", 900), ("UnitId", 1), ("ExtraId", 20), ("ExtraUnitId", 2), ("Coefficient", 2d)));

    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
}
