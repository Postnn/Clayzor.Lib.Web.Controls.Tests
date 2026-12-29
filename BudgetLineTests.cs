using Clayzor.Lib.Entities.BudgetLines;
using Clayzor.Lib.Entities.Tree;
using Kesco.App.Web.BudgetLines.Services;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Контракты адресов, команд и возврата статей бюджета.</summary>
public class BudgetLineTests
{
    private static BudgetLineEntry Entry(string query, bool card = false) => BudgetLineEntry.Parse(
        new Uri("http://localhost:5031/" + (card ? "budgetline.aspx" : "search.aspx") + "?" + query),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ClaySelect:RestrictReturnOrigins"] = "true",
            ["BudgetLines:ReturnOrigins:0"] = "http://localhost:5099"
        }).Build(), card);

    [Theory]
    [InlineData("return=4")]
    [InlineData("return=1&selectedid=1")]
    [InlineData("blineroot=0")]
    [InlineData("blineroot=-1")]
    [InlineData("blineroot=broken")]
    [InlineData("returnFormat=items")]
    [InlineData("return=1&requestId=broken&returnOrigin=http://localhost:5099")]
    [InlineData("return=1&requestId=12345678123456781234567812345678&returnOrigin=http://other")]
    [InlineData("return=1&mvc=2&control=c&callbackUrl=http://localhost/DialogResult.ashx")]
    [InlineData("return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost:5099&mvc=1&control=c&callbackUrl=http://localhost/DialogResult.ashx")]
    [InlineData("BLinesrchmode=unexpected")]
    [InlineData("selectedid=1&selectedid=2")]
    public void InvalidSearchAddress(string query) => Assert.Throws<FormatException>(() => Entry(query));

    [Theory]
    [InlineData("id=1&parentId=2")]
    [InlineData("parentId=0")]
    [InlineData("copyID=0")]
    [InlineData("copyID=1&return=1")]
    [InlineData("id=0&blineroot=2")]
    public void InvalidCardAddress(string query) => Assert.Throws<FormatException>(() => Entry(query, true));

    [Fact]
    public void ParsesSelectionScopeAndLegacyFlag()
    {
        var entry = Entry("return=3&selectedid=1,%2011,1&blineroot=7&BLinesrchmode=true&unknown=x&UNKNOWN=y");
        Assert.Equal(3, entry.Mode);
        Assert.Equal([1, 11], entry.Selected);
        Assert.Equal(7, entry.RootId);
        Assert.True(entry.SearchMode);
        Assert.False(entry.Items);
        Assert.Equal(BudgetLineAction.Create, Entry("", true).Action);
        Assert.Equal(BudgetLineAction.Create, Entry("parentId=7", true).Action);
        Assert.Equal(7, Entry("parentId=7", true).ParentId);
        Assert.Equal(BudgetLineAction.Copy, Entry("copyID=11", true).Action);
        Assert.Equal(11, Entry("copyID=11", true).Id);
    }

    [Fact]
    public void ParsesClayAndMvcWithoutMixingProtocols()
    {
        var clay = Entry("return=2&returnFormat=items&requestId=12345678123456781234567812345678&returnOrigin=http://localhost:5099&returnAck=1");
        Assert.True(clay.Items);
        Assert.Equal(2, clay.Mode);
        var mvc = Entry("return=3&mvc=4&control=budget&callbackUrl=http://localhost:5099/DialogResult.ashx&callbackKey=k");
        Assert.True(mvc.Mvc);
        Assert.Equal(3, mvc.Mode);
    }

    [Fact]
    public void LegacyAndItemsKeepExactShape()
    {
        BranchChoice[] rows = [new(11, "Связь", 1, 2), new(1, "Транспорт", 3, 4)];
        Assert.Equal("1\u001fТранспорт\u001e11\u001fСвязь", BudgetLineResult.Legacy(rows));
        Assert.Equal("-1\u001f", BudgetLineResult.Legacy([]));
        var items = BudgetLineResult.Items(rows);
        Assert.Equal([1, 11], items.Select(x => x.value));
        Assert.Equal(["Транспорт", "Связь"], items.Select(x => x.label));
        Assert.Throws<FormatException>(() => BudgetLineResult.Legacy([new BranchChoice(1, "bad\u001fname", 1, 2)]));
    }

    [Fact]
    public void ChangeValidationRejectsCyclesAndRevokedRights()
    {
        var rights = new BudgetLineRights { Browse = true, Inspect = true, Create = true, Edit = true, Delete = true };
        var root = new BudgetLine { Id = 1, Name = "Корень", L = 1, R = 6 };
        var child = new BudgetLine { Id = 2, Name = "Дочерняя", Parent = 1, L = 2, R = 3 };
        Assert.Throws<FormatException>(() => new BudgetLineChange(BudgetLineAction.Move, root, child, root.Name).Validate(rights, null));
        Assert.Throws<UnauthorizedAccessException>(() => new BudgetLineChange(BudgetLineAction.Edit, child, root, "Новое")
            .Validate(rights with { Edit = false }, null));
        Assert.Throws<FormatException>(() => new BudgetLineChange(BudgetLineAction.Create, null, null, "Вне области")
            .Validate(rights, 7));
    }
}
