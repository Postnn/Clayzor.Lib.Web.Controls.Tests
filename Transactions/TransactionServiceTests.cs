using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionServiceTests
{
    [Fact]
    public async Task Services_UseTypePriorityAndIndependentRows()
    {
        var source = Source([Line(1, 900, 100, agent: 1), Line(2, 4232, 50), Line(3, 901, 25)]);
        using var db = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        var rows = await TransactionFill.BuildServicesAsync(db, new FinancialTransaction(), source);
        Assert.Equal([14, 15, 12], rows.Select(x => x.TypeId).ToArray());
        Assert.Equal([100m, 50m, 25m], rows.Select(x => x.Amount).ToArray());
        Assert.All(rows, x => Assert.Equal(source.DocumentId, x.ProofDocumentId));
        Assert.All(rows, x => Assert.Equal(source.PostingDate, x.Date));
        Assert.All(rows, x => Assert.Equal(source.PerformerId, x.PersonBeforeId));
        Assert.All(rows, x => Assert.Equal(source.CustomerId, x.PersonAfterId));
    }

    [Fact]
    public async Task Correction_UsesFirstMatchAndZeroForAbsent()
    {
        var current = Line(1, 900, 80);
        var originals = new[]
        {
            Line(10, 900, 100),
            Line(11, 900, 50)
        };
        Assert.Equal(-20m, TransactionFill.CorrectionDifference(current, originals));
        Assert.Equal(80m, TransactionFill.CorrectionDifference(current, [Line(12, 902, 100)]));
        using var db = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        var rows = await TransactionFill.BuildServicesAsync(db, new FinancialTransaction(), Source([current]) with
        {
            Correcting = true,
            OriginalLines = [originals[0]]
        });
        Assert.Equal(-20m, rows.Single().Amount);
        Assert.Equal(-20m, rows.Single().AmountRub);
    }

    [Fact]
    public async Task Services_UeUsesRateAndContractConversionWithoutHiddenZero()
    {
        var source = Source([Line(1, 900, 80)]) with
        {
            CurrencyId = 0,
            Rate = 1.2m,
            ContractAvailable = true,
            ContractUsesUe = true,
            ContractCurrencyId = 900
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Value", 120m)))
        ]));
        using var db = Manager(connection);
        var rows = await TransactionFill.BuildServicesAsync(db, new FinancialTransaction(), source);
        Assert.Equal(120m, rows.Single().AmountRub);
        Assert.Equal(900, connection.ParameterLog.Single()["Source"]);
        Assert.Equal(96m, connection.ParameterLog.Single()["Amount"]);
    }

    [Fact]
    public void CorrectionComposition_RejectsAmbiguousOrZeroChanges()
    {
        var current = Line(1, 900, 80);
        var original = Line(2, 900, 100);
        TransactionFill.ValidateCorrectionComposition([current], [original]);
        Assert.Throws<FormatException>(() => TransactionFill.ValidateCorrectionComposition([current, current], [original]));
        Assert.Throws<FormatException>(() => TransactionFill.ValidateCorrectionComposition([current], [original, original]));
        Assert.Throws<FormatException>(() => TransactionFill.ValidateCorrectionComposition([current], []));
        Assert.Throws<FormatException>(() => TransactionFill.ValidateCorrectionComposition([], [original]));
        Assert.Throws<FormatException>(() => TransactionFill.ValidateCorrectionComposition([current], [original with { Total = 80 }]));
    }

    private static ServiceDocumentSource Source(ServiceLineSource[] lines) => new()
    {
        DocumentId = 500, DocumentDate = new DateTime(2028, 2, 1), PostingDate = new DateTime(2028, 2, 2),
        CurrencyId = (int)Валюты.Рубль, PerformerId = 10, CustomerId = 20,
        ProjectBefore = 30, ProjectAfter = 40, Contract = 50, Annex = 60, Description = "Акт", Lines = lines
    };

    private static ServiceLineSource Line(int id, int resource, decimal total, int agent = 0) => new()
    {
        Id = id, ResourceId = resource, Total = total, Agent1 = agent, Quantity = 1, UnitId = 1, VatRateId = 2
    };

    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
}
