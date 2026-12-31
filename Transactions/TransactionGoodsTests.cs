using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionGoodsTests
{
    [Fact]
    public async Task Goods_ConvertQuantityAndKeepStores()
    {
        var source = Source();
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Units()]));
        using var db = Manager(connection);
        var rows = await TransactionFill.BuildGoodsAsync(db, new FinancialTransaction(), source);
        var row = rows.Single();
        Assert.Equal(24m, row.Quantity);
        Assert.Equal(12, row.TypeId);
        Assert.Equal(100m, row.Amount);
        Assert.Equal(100m, row.AmountRub);
        Assert.Equal(50, row.StoreBeforeId);
        Assert.Equal(60, row.StoreAfterId);
        Assert.Equal(900, row.ResourceId);
    }

    [Fact]
    public async Task Invoice_ContainsGoodsAndEveryServiceOnce()
    {
        var source = Source() with
        {
            Lines =
            [
                new ServiceLineSource { Id = 2, ResourceId = 901, Quantity = 1, Total = 40, UnitId = 1, VatRateId = 2 },
                new ServiceLineSource { Id = 3, ResourceId = 902, Quantity = 1, Total = 50, UnitId = 1, VatRateId = 2 }
            ]
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Units()]));
        using var db = Manager(connection);
        var rows = await TransactionFill.BuildInvoiceAsync(db, new FinancialTransaction(), source);
        Assert.Equal(3, rows.Count);
        Assert.Equal([900, 901, 902], rows.Select(x => x.ResourceId).ToArray());
        Assert.Equal(1, rows.Count(x => x.ResourceId == 902 && x.Amount == 50));
        Assert.All(rows, x => Assert.Equal(source.DocumentId, x.ProofDocumentId));
    }

    [Fact]
    public async Task Goods_CorrectionKeepsCurrentQuantityAndSignedDifference()
    {
        var source = Source() with
        {
            Correcting = true,
            Goods = [sourceGood(100.25m)],
            OriginalGoods = [sourceGood(100m)]
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Units()]));
        using var db = Manager(connection);
        var rows = await TransactionFill.BuildGoodsAsync(db, new FinancialTransaction(), source);
        Assert.Equal(0.25m, rows.Single().Amount);
        Assert.Equal(24m, rows.Single().Quantity);
    }

    private static ServiceDocumentSource Source() => new()
    {
        DocumentId = 500, DocumentDate = new DateTime(2028, 1, 1), CurrencyId = (int)Валюты.Рубль,
        PerformerId = 10, CustomerId = 20, ProjectBefore = 30, ProjectAfter = 40,
        Contract = 50, Annex = 60, Description = "TTN", Goods = [sourceGood(100)]
    };

    private static ServiceLineSource sourceGood(decimal total) => new()
    {
        Id = 1, ResourceId = 900, Quantity = 12, Total = total, UnitId = 2, VatRateId = 2,
        StoreBeforeId = 50, StoreAfterId = 60
    };

    private static ScriptEntry Units() => Script.Rows(
        Script.Row(("Id", 900), ("UnitId", 1), ("Scale", 3), ("ExtraId", DBNull.Value),
            ("ExtraUnitId", DBNull.Value), ("Coefficient", DBNull.Value)),
        Script.Row(("Id", 900), ("UnitId", 1), ("Scale", 3), ("ExtraId", 20),
            ("ExtraUnitId", 2), ("Coefficient", 2d)));

    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
}
