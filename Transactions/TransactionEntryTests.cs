using Clayzor.Lib.Entities.Transactions;
using Kesco.App.Web.Transactions.Services;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionEntryTests
{
    [Theory]
    [InlineData(null, 0, true)]
    [InlineData("0", 0, true)]
    [InlineData("17", 17, false)]
    public void FinOpId_DistinguishesNewAndExisting(string? id, int expected, bool isNew)
    {
        var entry = FinOpEntry.Parse(new Uri(id is null ? "http://localhost/finop.aspx" : $"http://localhost/finop.aspx?id={id}"));
        Assert.Equal(expected, entry.Id);
        Assert.Equal(isNew, entry.IsNew);
        Assert.Null(entry.SourceDocumentId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("2147483648")]
    public void FinOpId_InvalidInputIsRejected(string id)
    {
        Assert.Throws<FormatException>(() => FinOpEntry.Parse(new Uri($"http://localhost/finop.aspx?id={id}")));
    }

    [Theory]
    [InlineData("?docID=2066", 2066)]
    [InlineData("?sourceDocID=2259", 2259)]
    [InlineData("?DOCID=2339", 2339)]
    [InlineData("?docID=0&sourceDocID=2259", null)]
    [InlineData("?sourceDocID=0", null)]
    [InlineData("?docID=2066&sourceDocID=2259", 2066)]
    [InlineData("?DOCID=2066&sourcedocid=2259", 2066)]
    public void FinOpSource_NormalizesDocumentName(string query, int? expected)
    {
        var entry = FinOpEntry.Parse(new Uri("http://localhost/finop.aspx" + query));
        Assert.Equal(expected, entry.SourceDocumentId);
    }

    [Fact]
    public void FinOpSource_DoesNotOverwriteExistingOrAcceptDuplicateKeys()
    {
        Assert.Throws<FormatException>(() => FinOpEntry.Parse(new Uri("http://localhost/finop.aspx?id=17&docID=2066")));
        Assert.Throws<FormatException>(() => FinOpEntry.Parse(new Uri("http://localhost/finop.aspx?id=17&id=18")));
        Assert.Throws<FormatException>(() => FinOpEntry.Parse(new Uri("http://localhost/finop.aspx?docID=2066&docID=2259")));
    }

    [Fact]
    public void FinOpContext_UsesOnlyDeclaredKeysAndNeverWritesDuringParse()
    {
        var entry = FinOpEntry.Parse(new Uri("http://localhost/finop.aspx?docview=yes&unrelated=x"));
        Assert.True(entry.DocView);
        Assert.True(entry.HideMenu);
        Assert.Equal(0, entry.Id);
        var entity = new FinancialTransaction();
        Assert.Equal(0, entity.Id);
    }

    [Theory]
    [InlineData("?toolBar=0", true)]
    [InlineData("?docView=yes", true)]
    [InlineData("?TOOLBAR=0&DOCVIEW=YES", true)]
    [InlineData("?unrelated=x", false)]
    public void SearchEntry_WindowModeControlsOnlyDeclaredMenuParameters(string query, bool expected)
    {
        var entry = TransactionSearchEntry.Parse(new Uri("http://localhost/search.aspx" + query), null);
        Assert.Equal(expected, entry.HideMenu);
        Assert.False(entry.TypeActive);
    }

    [Fact]
    public void SearchEntry_FixedTypeOverridesStoredValueAndIsActive()
    {
        var entry = TransactionSearchEntry.Parse(new Uri("http://localhost/search.aspx?TransactionType=1&clid=22"), 12);
        Assert.Equal(1, entry.TransactionType);
        Assert.True(entry.TypeActive);
        Assert.True(entry.TypeFixed);
        Assert.Equal(22, entry.Clid);
    }

    [Fact]
    public void SearchEntry_StoredValuePrecedesEditableWithoutActivation()
    {
        var entry = TransactionSearchEntry.Parse(new Uri("http://localhost/search.aspx?_TransactionType=1"), 12);
        Assert.Equal(12, entry.TransactionType);
        Assert.False(entry.TypeActive);
        Assert.False(entry.TypeFixed);
    }

    [Fact]
    public void SearchEntry_EditableValueAloneIsNotActiveAndTwoClidsRemainDistinct()
    {
        var first = TransactionSearchEntry.Parse(new Uri("http://localhost/search.aspx?_TransactionType=1&clid=22"), null);
        var second = TransactionSearchEntry.Parse(new Uri("http://localhost/search.aspx?clid=23"), null);
        Assert.Equal(1, first.TransactionType);
        Assert.False(first.TypeActive);
        Assert.Equal(22, first.Clid);
        Assert.Equal(23, second.Clid);
        Assert.Null(second.TransactionType);
    }

    [Fact]
    public void SearchEntry_FixedRootParametersUseLegacySemantics()
    {
        var entry = TransactionSearchEntry.Parse(new Uri(
            "http://localhost/search.aspx?TRANSACTIONDOCUMENT=71&TransactionPersonB=201&TransactionValuta=183"), null);

        Assert.Equal("71", entry.FixedFilter["TransactionDocument"]);
        Assert.Equal("201", entry.FixedFilter["TransactionPersonB"]);
        var root = TransactionLegacyFilter.Parse(entry.FixedFilter);
        Assert.NotNull(root);
        var zero = TransactionSearchEntry.Parse(new Uri("http://localhost/search.aspx?TransactionValuta=0"), null);
        Assert.Equal("0", zero.FixedFilter["TransactionValuta"]);
        var empty = TransactionSearchEntry.Parse(new Uri("http://localhost/search.aspx?TransactionValuta=&TransactionType="), null);
        Assert.Null(empty.TransactionType);
        Assert.False(empty.TypeActive);
        Assert.True(empty.TypeFixed);
    }

    [Fact]
    public void SearchEntry_UnknownKeysIgnoredAndKnownDuplicatesRejected()
    {
        var entry = TransactionSearchEntry.Parse(new Uri(
            "http://localhost/search.aspx?foo=1&foo=2&FOO=&TransactionDocument=71"), null);
        Assert.Equal("71", entry.FixedFilter["TransactionDocument"]);
        Assert.Single(entry.FixedFilter);
        Assert.Throws<FormatException>(() => TransactionSearchEntry.Parse(new Uri(
            "http://localhost/search.aspx?TransactionDocument=71&transactiondocument=72"), null));
    }
}
