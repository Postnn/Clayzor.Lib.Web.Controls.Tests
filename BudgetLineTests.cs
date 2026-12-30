using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.BudgetLines;
using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Clayzor.Lib.Web.DBSelect.BudgetLines;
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
        Assert.Equal("1,11", Entry("BLineTreeTemplate=1,11").TreeTemplate);
        Assert.Equal("1,11", Entry("_BLineTreeTemplate=1,11").TreeTemplate);
        Assert.Null(Entry("clid=1&_BLineTreeTemplate=1,11").TreeTemplate);
        Assert.Equal("1,11", Entry("clid=1&BLineTreeTemplate=1,11").TreeTemplate);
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

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public async Task GrantsAreSeparate(bool insert, bool update, bool delete)
    {
        var connection = new ScriptedConnection(new([Script.Rows(Script.Row(("CanSelect", true), ("CanBrowse", true),
            ("CanInsert", insert), ("CanUpdate", update), ("CanDelete", delete)))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var rights = await new BudgetLineDirectory(db, db).Rights(17, default);
        Assert.Equal(insert, rights.Create);
        Assert.Equal(update, rights.Edit);
        Assert.Equal(delete, rights.Delete);
        Assert.Equal("dbo.vwСтатьиБюджета", Assert.Single(connection.ParameterLog)["TableName"]);
    }

    [Fact]
    public async Task RevocationDoesNotIssueDml()
    {
        ScriptEntry Permissions(bool update) => Script.Rows(Script.Row(("CanBrowse", true), ("CanSelect", true),
            ("CanUpdate", update), ("CanDelete", true), ("CanInsert", true)));
        var connection = new ScriptedConnection(new([Permissions(true), Permissions(false)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var data = new BudgetLineDirectory(db, db);
        Assert.True((await data.Rights(17, default)).Edit);
        var row = new BudgetLine { Id = 1, Name = "А", L = 1, R = 2 };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => data.Change(17, null,
            new(BudgetLineAction.Edit, row, null, "Б"), default));
        Assert.Equal(2, connection.CommandLog.Count);
        Assert.All(connection.CommandLog, x => Assert.Contains("HAS_PERMS_BY_NAME", x));
    }

    [Fact]
    public void SqlContractsUseViewIdentityXmlAndRollback()
    {
        var insert = SQLQueries.ChangeBudgetLine(BudgetLineAction.Create);
        Assert.Contains("INSERT dbo.vwСтатьиБюджета", insert);
        Assert.Contains("@@IDENTITY", insert);
        Assert.DoesNotContain("SCOPE_IDENTITY", insert);
        Assert.Contains("ROLLBACK TRANSACTION", insert);
        Assert.DoesNotContain("SET R=", insert);
        Assert.Contains("DECLARE @SnapshotXml xml=@Snapshot", SQLQueries.CopyBudgetLineDescendants);
        Assert.Contains("ROLLBACK TRANSACTION", SQLQueries.CopyBudgetLineDescendants);
        var sort = SQLQueries.SortBudgetLineChildren;
        Assert.Contains("@TabName=N'СтатьиБюджета'", sort);
        Assert.Contains("@SortColumn=N'СтатьяБюджета'", sort);
        Assert.Contains("@IDColumn=N'КодСтатьиБюджета'", sort);
        Assert.Contains("@SortingChildren=0", sort);
        Assert.Contains("@Value=@Id", sort);
    }

    [Fact]
    public void StateAcceptsLegacyCsvAndJson()
    {
        var state = BudgetLineTree.Parse("1, 11,1");
        Assert.Equal(["1", "11"], state.ExpandedIds.Order());
        Assert.Empty(state.SelectedIds);
        state.SelectedIds = ["11"];
        var roundTrip = BudgetLineTree.Parse(BudgetLineTree.Encode(state));
        Assert.Equal(state.ExpandedIds, roundTrip.ExpandedIds);
        Assert.Equal(state.SelectedIds, roundTrip.SelectedIds);
        var longState = new ClayTreeState();
        longState.ExpandedIds = Enumerable.Range(1, 500).Select(x => x.ToString()).ToHashSet();
        var encoded = BudgetLineTree.Encode(longState);
        Assert.True(encoded.Length <= 1000);
        Assert.NotEmpty(BudgetLineTree.Parse(encoded).ExpandedIds);
        Assert.Null(BudgetLineTree.Parse("{broken json").ExpandedIds);
    }

    [Fact]
    public async Task StateUsesExplicitSnapshotAndDoesNotEscalateSettingsFailure()
    {
        var connection = new ScriptedConnection(new([Script.Scalar(1)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var data = new BudgetLineDirectory(db, db);
        var tree = new BudgetLineTree(data, 7, Entry(""), new(), () => new HashSet<string>(), () => "",
            () => Task.CompletedTask, default, false);
        await tree.SaveAsync("tree", new ClayTreeState { ExpandedIds = ["7"], SelectedIds = ["8"] });
        Assert.Equal("7|8", Assert.Single(connection.ParameterLog)["Value"]);

        var failure = new ScriptedConnection(new([Script.Error(SqlExceptionFactory.Create(229))]), false);
        using var failingDb = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => failure);
        var failingTree = new BudgetLineTree(new BudgetLineDirectory(failingDb, failingDb), 7, Entry(""), new(),
            () => new HashSet<string>(), () => "", () => Task.CompletedTask, default, false);
        await failingTree.SaveAsync("tree", new ClayTreeState { ExpandedIds = ["7"], SelectedIds = ["8"] });
    }

    [Fact]
    public async Task ParentLookupZeroIsNotEntity()
    {
        Assert.Null(await new BudgetLineParentSource(null!, 1, null, 0).GetByIdAsync(0));
        Assert.Null(await new BudgetLineParentSource(null!, 1, null, 0).GetByIdAsync(null));
    }
}
