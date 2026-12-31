using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionConversionTests
{
    private static readonly DateTime Day = new(2028, 4, 15);

    [Fact]
    public async Task EmptyInputsAndRub_DoNotCallSql()
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>());
        using var db = Manager(connection);
        Assert.Null(await TransactionConversion.ToRubAsync(db, 2, null, 4, 10, Day));
        Assert.Null(await TransactionConversion.ToRubAsync(db, 2, 900, 4, null, Day));
        Assert.Null(await TransactionConversion.ToRubAsync(db, 2, 900, 4, 10, null));
        Assert.Equal(10, await TransactionConversion.ToRubAsync(db, 2, (int)Валюты.Рубль, 4, 10, Day));
        Assert.Empty(connection.CommandLog);
    }

    [Theory]
    [InlineData(1, 900, 700, 700)]
    [InlineData(2, 900, 700, 900)]
    public async Task SourceFollowsGroupAndUsesParameters(int group, int currency, int resource, int expectedSource)
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Value", 12.34m)))
        ]));
        using var db = Manager(connection);
        var result = await TransactionConversion.ToRubAsync(db, group, currency, resource, 10, Day);
        Assert.Equal(12.34m, result);
        var parameters = connection.ParameterLog.Single();
        Assert.Equal(expectedSource, parameters["Source"]);
        Assert.Equal((int)Валюты.Рубль, parameters["Destination"]);
        Assert.Equal(10m, parameters["Amount"]);
        Assert.Equal(Day, parameters["Date"]);
    }

    [Theory]
    [InlineData("", 0, false)]
    [InlineData("643", null, false)]
    [InlineData(null, null, false)]
    [InlineData("643", null, true)]
    public async Task MissingRate_UsesOnlyProvenZeroBranch(string? code, int? expected, bool future)
    {
        var currencyRows = code is null ? Script.Rows() : Script.Rows(Script.Row(("Value", code)));
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Value", -1m))), currencyRows
        ]));
        using var db = Manager(connection);
        var date = future ? DateTime.Today.AddDays(1) : Day;
        if (expected.HasValue)
            Assert.Equal(expected.Value, (await TransactionConversion.ToRubAsync(db, 2, 900, null, 10, date))!.Value);
        else
        {
            var error = await Assert.ThrowsAsync<TransactionRateUnavailableException>(() =>
                TransactionConversion.ToRubAsync(db, 2, 900, null, 10, date));
            Assert.Equal(date, error.Date);
        }
    }

    [Fact]
    public async Task PaymentDirectConversion_DoesNotUseEmptyCbZero()
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Value", -1m)))
        ]));
        using var db = Manager(connection);
        await Assert.ThrowsAsync<TransactionRateUnavailableException>(() =>
            TransactionConversion.ToRubAsync(db, 2, 900, null, 10, Day, default, allowEmptyCentralBankCode: false));
        Assert.Single(connection.CommandLog);
    }

    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
}
