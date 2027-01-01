using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionFillTests
{
    [Fact]
    public void Sz1_FillsOnlyEmptyFieldsAndSetsPayment()
    {
        var current = new FinancialTransaction
        {
            PersonBeforeId = 99, StoreAfterId = 88, CurrencyId = 900, Amount = 7,
            ContractDocumentId = 77, AnnexDocumentId = 66, Description = "keep"
        };
        var result = TransactionFill.ApplySz1(current, new Sz1Source
        {
            Payer = 10, Recipient = 20, RecipientStore = 30, Amount = 100, Contract = 40, Annex = 50
        });
        Assert.Equal(1, result.TypeId);
        Assert.Equal(1, result.GroupId);
        Assert.Equal(99, result.PersonBeforeId);
        Assert.Equal(20, result.PersonAfterId);
        Assert.Equal(88, result.StoreAfterId);
        Assert.Equal(900, result.CurrencyId);
        Assert.Equal(7m, result.Amount);
        Assert.Equal(77, result.ContractDocumentId);
        Assert.Equal(66, result.AnnexDocumentId);
        Assert.Equal("keep", result.Description);
        Assert.Null(current.TypeId);
    }

    [Theory]
    [InlineData(null, null, 20, 10)]
    [InlineData(1, null, 20, 10)]
    [InlineData(null, 2, 20, 10)]
    [InlineData(1, 2, 1, 2)]
    public void Contract_UsesBothSidesRule(int? before, int? after, int? expectedBefore, int? expectedAfter)
    {
        var current = new FinancialTransaction { PersonBeforeId = before, PersonAfterId = after };
        var result = TransactionFill.ApplyContract(current, new ContractSource { Person1 = 10, Person2 = 20 });
        Assert.Equal(expectedBefore, result.PersonBeforeId);
        Assert.Equal(expectedAfter, result.PersonAfterId);
    }

    [Fact]
    public void Payment_UsesBaseFieldsAndMOrderActualParties()
    {
        var source = new PaymentSource
        {
            DocumentId = 1, DocumentTypeId = (int)ТипыДокументов.Платёжное_поручение,
            DocumentDate = new DateTime(2028, 1, 2), PaymentDate = new DateTime(2028, 1, 3),
            CurrencyId = 900, Amount = 100, PayerBy = 10, RecipientBy = 20, StoreBefore = 30, StoreAfter = 40,
            Contract = 50, Annex = 60, Purpose = "Назначение", DocumentDescription = "Описание", BasisIds = [70]
        };
        var result = TransactionFill.ApplyPayment(new FinancialTransaction(), source);
        Assert.Equal(1, result.TypeId);
        Assert.Equal(source.PaymentDate, result.Date);
        Assert.Equal(900, result.ResourceId);
        Assert.Equal(100m, result.Quantity);
        Assert.Equal(100m, result.Amount);
        Assert.Equal(900, result.CurrencyId);
        Assert.Equal(10, result.PersonBeforeId);
        Assert.Equal(20, result.PersonAfterId);
        Assert.Equal(70, result.BasisDocumentId);
        Assert.Equal(1, result.ProofDocumentId);
        Assert.Equal("Назначение\nОписание", result.Description);
        var order = TransactionFill.ApplyPayment(new FinancialTransaction(), source with
        {
            DocumentTypeId = (int)ТипыДокументов.Мемориальный_ордер,
            ActualPayer = 11, ActualRecipient = 21
        });
        Assert.Equal(11, order.PersonBeforeId);
        Assert.Equal(21, order.PersonAfterId);
    }

    [Fact]
    public void Payment_RateUsesUeAndRejectsZeroOrMultipleSz()
    {
        var source = new PaymentSource
        {
            DocumentId = 1, DocumentTypeId = 2066, CurrencyId = 900, Amount = 100, Rate = 2,
            PayerBy = 10, RecipientBy = 20, CurrencyScale = 2, BasisIds = [70]
        };
        var result = TransactionFill.ApplyPayment(new FinancialTransaction(), source);
        Assert.Equal(0, result.CurrencyId);
        Assert.Equal(50m, result.Amount);
        Assert.Equal(900, result.ResourceId);
        Assert.Equal(100m, result.Quantity);
        Assert.Throws<FormatException>(() => TransactionFill.ApplyPayment(new FinancialTransaction(), source with { Rate = 0 }));
        Assert.Throws<FormatException>(() => TransactionFill.ApplyPayment(new FinancialTransaction(), source with { BasisIds = [70, 71] }));
    }

    [Fact]
    public async Task PaymentPlan_RubRateTwoPreservesDocumentRubResourceAndQuantityForWrite()
    {
        var source = new PaymentSource
        {
            DocumentId = 1, DocumentTypeId = (int)ТипыДокументов.Платёжное_поручение,
            DocumentDate = new DateTime(2028, 1, 2), CurrencyId = (int)Валюты.Рубль,
            Amount = 100, Rate = 2, CurrencyScale = 2, PayerBy = 10, RecipientBy = 20
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>());
        using var db = new DbManager("Server=synthetic", new FakeSqlErrorHandler(), () => connection);

        var row = (await TransactionFill.BuildPaymentPlanAsync(db, new FinancialTransaction(), source)).Main;
        TransactionWriteCoordinator.NormalizeForSave(row, preserveDocumentCalculation: true);

        Assert.Equal(0, row.CurrencyId);
        Assert.Equal(50m, row.Amount);
        Assert.Equal(100m, row.AmountRub);
        Assert.Equal((int)Валюты.Рубль, row.ResourceId);
        Assert.Equal(100m, row.Quantity);
        Assert.Empty(connection.CommandLog);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2)]
    public async Task PaymentPlan_CommissionHasPriorityAndCompleteFields(int? payer)
    {
        var source = Payment(100, 97, payer);
        var connection = new ScriptedConnection(new Queue<ScriptEntry>());
        using var db = new DbManager("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
        var plan = await TransactionFill.BuildPaymentPlanAsync(db, new FinancialTransaction(), source);
        Assert.Equal(2, plan.Operations.Count);
        Assert.Equal(97m, plan.Main.Amount);
        Assert.Equal(97m, plan.Main.Quantity);
        Assert.Equal(97m, plan.Main.AmountRub);
        Assert.Equal(source.StoreAfter, plan.Main.StoreAfterId);
        var extra = plan.Additional.Single();
        Assert.Equal(3m, extra.Amount);
        Assert.Equal(3m, extra.Quantity);
        Assert.Equal(3m, extra.AmountRub);
        Assert.Equal(-3, extra.StoreAfterId);
        Assert.Equal(source.ReceivedDate, extra.Date);
        Assert.Equal(source.DocumentId, extra.ProofDocumentId);
        if (payer == 2)
        {
            Assert.Equal(source.RecipientBy, extra.PersonAfterId);
            Assert.Equal(source.ProjectAfter, extra.ProjectBeforeId);
            Assert.Equal(source.Contract, extra.ContractDocumentId);
        }
        else
        {
            Assert.Equal(source.PayerBy, extra.PersonBeforeId);
            Assert.Equal(source.PayerBy, extra.PersonAfterId);
            Assert.Equal(source.ProjectBefore, extra.ProjectBeforeId);
            Assert.Null(extra.ContractDocumentId);
        }
        Assert.Empty(connection.CommandLog);
    }

    [Fact]
    public async Task PaymentPlan_InTransitUsesTwoSidesAndSkipsWhenDateMatches()
    {
        var source = Payment(100, 100, null);
        var connection = new ScriptedConnection(new Queue<ScriptEntry>());
        using var db = new DbManager("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
        var plan = await TransactionFill.BuildPaymentPlanAsync(db, new FinancialTransaction(), source);
        Assert.Equal(2, plan.Operations.Count);
        Assert.Equal(-1, plan.Main.StoreAfterId);
        Assert.Equal(source.PayerBy, plan.Main.PersonAfterId);
        Assert.Equal(source.ProjectBefore, plan.Main.ProjectAfterId);
        var extra = plan.Additional.Single();
        Assert.Equal(-1, extra.StoreBeforeId);
        Assert.Equal(source.StoreAfter, extra.StoreAfterId);
        Assert.Equal(source.RecipientBy, extra.PersonAfterId);
        Assert.Equal(source.ProjectAfter, extra.ProjectAfterId);
        Assert.Equal(source.ProjectBefore, extra.ProjectBeforeId);
        Assert.Equal(100m, extra.AmountRub);
        var sameDay = await TransactionFill.BuildPaymentPlanAsync(db, new FinancialTransaction(), source with
            { ReceivedDate = source.PaymentDate });
        Assert.Single(sameDay.Operations);
        Assert.Empty(connection.CommandLog);
    }

    private static PaymentSource Payment(decimal sent, decimal received, int? payer) => new()
    {
        DocumentId = 901, DocumentTypeId = 2259, DocumentDate = new DateTime(2028, 1, 1),
        PaymentDate = new DateTime(2028, 1, 2), ReceivedDate = new DateTime(2028, 1, 3),
        CurrencyId = (int)Валюты.Рубль, Amount = sent, ReceivedAmount = received, TransactionPayer = payer,
        PayerBy = 10, RecipientBy = 20, ProjectBefore = 30, ProjectAfter = 40,
        StoreBefore = 50, StoreAfter = 60, Contract = 70, Annex = 80, BasisIds = [90]
    };

    [Fact]
    public void Annex_AddsImmediateParentEvenWhenPartiesRemain()
    {
        var current = new FinancialTransaction { PersonBeforeId = 1, PersonAfterId = 2 };
        var result = TransactionFill.ApplyAnnex(current, new ContractSource { Person1 = 10, Person2 = 20, ParentContract = 30 });
        Assert.Equal(1, result.PersonBeforeId);
        Assert.Equal(2, result.PersonAfterId);
        Assert.Equal(30, result.ContractDocumentId);
        Assert.Null(current.ContractDocumentId);
    }
}
