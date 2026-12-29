using Clayzor.Lib.DALC;
using Microsoft.Data.SqlClient;
using Clayzor.Lib.Entities.BudgetLines;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Опциональные проверки на изолированной локальной базе Документы.</summary>
public class BudgetLineSqlIntegrationTests
{
    private static DbManager Db() => new("Server=localhost;Database=Документы;Integrated Security=true;TrustServerCertificate=true",
        new FakeSqlErrorHandler());

    private static async Task Cleanup(BudgetLineDirectory data, int rootId)
    {
        var cleanup = await data.Read(4, null, BudgetLineRead.Branch, default, rootId);
        foreach (var id in cleanup.Select(x => x.Id).OrderByDescending(x => x))
        {
            var current = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [id])).Single();
            await data.Change(4, null, new(BudgetLineAction.Delete, current, null, current.Name), default);
        }
    }

    [Fact]
    public async Task CopyDescendantsOnLocalFixture()
    {
        if (Environment.GetEnvironmentVariable("CLAY_BUDGET_TEST") != "1") return;
        using var db = Db();
        var data = new BudgetLineDirectory(db, db);
        var old = (await data.Read(4, null, BudgetLineRead.Level, default)).Where(x => x.Name == "BL-SQL-COPY-TEST");
        foreach (var root in old) await Cleanup(data, root.Id);
        var targetId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-COPY-TEST"), default);
        try
        {
            var source = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [1])).Single();
            var target = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [targetId])).Single();
            var snapshot = await data.Read(4, null, BudgetLineRead.Branch, default, source.Id);
            await data.CopyDescendants(4, source, target, snapshot, default);
            var copied = await data.Read(4, null, BudgetLineRead.Branch, default, target.Id);
            Assert.Equal(snapshot.Length, copied.Length);
            Assert.Equal(snapshot.Skip(1).Select(x => x.Name), copied.Skip(1).Select(x => x.Name));
            Assert.All(copied.Where(x => x.Id != target.Id), x => Assert.True(x.Id > target.Id));
        }
        finally
        {
            await Cleanup(data, targetId);
        }
    }

    [Fact]
    public async Task CrudAndReorderOnLocalFixture()
    {
        if (Environment.GetEnvironmentVariable("CLAY_BUDGET_TEST") != "1") return;
        using var db = Db();
        var data = new BudgetLineDirectory(db, db);
        var old = (await data.Read(4, null, BudgetLineRead.Level, default)).Where(x => x.Name == "BL-SQL-DND-TEST");
        foreach (var root in old) await Cleanup(data, root.Id);
        var rootId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-DND-TEST"), default);
        var childId = 0;
        try
        {
            var root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            childId = await data.Change(4, null, new(BudgetLineAction.Create, null, root, "BL-Я"), default);
            root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            var secondId = await data.Change(4, null, new(BudgetLineAction.Create, null, root, "BL-Г"), default);
            var children = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            var first = children.Single(x => x.Id == childId);
            var second = children.Single(x => x.Id == secondId);
            await data.Change(4, null, new(BudgetLineAction.Reorder, second, first, second.Name)
            {
                DropTarget = first, Anchor = first, After = false
            }, default);
            var reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            Assert.Equal([secondId, childId], reordered.Select(x => x.Id));
            reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            await data.Change(4, null, new(BudgetLineAction.Reorder,
                reordered.Single(x => x.Id == secondId), reordered.Single(x => x.Id == childId), "BL-Г")
            {
                DropTarget = reordered.Single(x => x.Id == childId),
                Anchor = reordered.Single(x => x.Id == childId), After = true, AppendAfterEnd = true
            }, default);
            reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            Assert.Equal([childId, secondId], reordered.Select(x => x.Id));
            root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            var thirdId = await data.Change(4, null, new(BudgetLineAction.Create, null, root, "BL-Д"), default);
            reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            await data.Change(4, null, new(BudgetLineAction.Reorder,
                reordered.Single(x => x.Id == childId), reordered.Single(x => x.Id == secondId), "BL-Я")
            {
                DropTarget = reordered.Single(x => x.Id == secondId),
                Anchor = reordered.Single(x => x.Id == secondId), After = true, AppendAfterEnd = false,
                PositionL = reordered.Single(x => x.Id == thirdId).L
            }, default);
            reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            Assert.Equal([secondId, childId, thirdId], reordered.Select(x => x.Id));
            var destination = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [9])).Single();
            var moving = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [secondId])).Single();
            await data.Change(4, null, new(BudgetLineAction.Edit, moving, destination, "BL-Г-новое"), default);
            var moved = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [secondId])).Single();
            Assert.Equal(9, moved.Parent);
            Assert.Equal("BL-Г-новое", moved.Name);
            Assert.True(moved.R > moved.L);
            await Cleanup(data, secondId);
        }
        finally
        {
            await Cleanup(data, rootId);
        }
    }

    [Fact]
    public async Task MissingSortProcedureReturnsErrorWithoutChangingTree()
    {
        if (Environment.GetEnvironmentVariable("CLAY_BUDGET_TEST") != "1") return;
        using var db = Db();
        var data = new BudgetLineDirectory(db, db);
        var root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [1])).Single();
        await Assert.ThrowsAsync<SqlException>(() => data.SortChildren(4, root, default));
        var after = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [1])).Single();
        Assert.True(root.Same(after));
    }
}
