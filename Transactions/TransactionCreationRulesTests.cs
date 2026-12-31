using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionCreationRulesTests
{
    [Theory]
    [InlineData(2313, 10, 20, true, true, new[] { 6, 3 })]
    [InlineData(2340, 10, 20, true, true, new[] { 6, 3 })]
    [InlineData(2307, 10, 20, true, true, new[] { 5, 4 })]
    [InlineData(null, null, null, false, false, new[] { 0 })]
    [InlineData(null, 10, 10, true, true, new[] { 0 })]
    [InlineData(null, 10, 20, true, true, new[] { 2, 7, 1, 3 })]
    [InlineData(null, 10, 20, false, true, new[] { 2, 1, 3 })]
    [InlineData(null, 10, 20, false, false, new[] { 1, 3 })]
    public void PaymentTypes_PreservePriority(int? contract, int? before, int? after,
        bool bankAfter, bool bankBefore, int[] expected)
    {
        var actual = TransactionCreationRules.PaymentTypes(new PaymentTypeContext
        {
            DocumentTypeId = (int)ТипыДокументов.Платёжное_поручение,
            ContractTypeId = contract, PersonBeforeId = before, PersonAfterId = after,
            BankAfter = bankAfter, BankBefore = bankBefore
        });
        Assert.Equal(expected, actual.Select(x => x.Id).ToArray());
    }

    [Theory]
    [InlineData(2066, true)]
    [InlineData(2259, true)]
    [InlineData(2339, true)]
    [InlineData(2098, false)]
    public void PaymentTypes_OnlyThreeInitialPaymentTypesOpenChoice(int type, bool expected)
    {
        var result = TransactionCreationRules.PaymentTypes(new PaymentTypeContext
            { DocumentTypeId = type, PersonBeforeId = 1, PersonAfterId = 2 });
        Assert.Equal(expected, result.Count > 0);
    }

    [Fact]
    public async Task Duplicates_ExcludeCurrentId()
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(Script.Row(("Value", 8)))]));
        using var db = new DbManager("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
        var ids = await TransactionCreationRules.DuplicatesAsync(db, 2066, 42);
        Assert.Equal(8, ids.Single());
        Assert.Equal(2066, connection.ParameterLog[0]["DocumentId"]);
        Assert.Equal(42, connection.ParameterLog[0]["ExcludeId"]);
        Assert.Contains("КодТранзакции<>@ExcludeId", connection.CommandLog.Single());
        Assert.Empty(await TransactionCreationRules.DuplicatesAsync(db, 0, 42));
        Assert.Single(connection.CommandLog);
    }
}
