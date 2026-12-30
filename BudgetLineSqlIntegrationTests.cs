using Clayzor.Lib.DALC;
using Microsoft.Data.SqlClient;
using Clayzor.Lib.Entities.BudgetLines;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.BudgetLines;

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
        var old = (await data.Read(4, null, BudgetLineRead.Level, default)).Where(x => x.Name is "BL-SQL-COPY-TEST" or "BL-SQL-COPY-SOURCE");
        foreach (var root in old) await Cleanup(data, root.Id);
        var sourceId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-COPY-SOURCE"), default);
        var source = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [sourceId])).Single();
        await data.Change(4, null, new(BudgetLineAction.Create, null, source, "BL-SQL-COPY-CHILD"), default);
        var targetId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-COPY-TEST"), default);
        try
        {
            source = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [sourceId])).Single();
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
            await Cleanup(data, sourceId);
        }
    }

    [Fact]
    public async Task CrudAndReorderOnLocalFixture()
    {
        if (Environment.GetEnvironmentVariable("CLAY_BUDGET_TEST") != "1") return;
        using var db = Db();
        var data = new BudgetLineDirectory(db, db);
        var old = (await data.Read(4, null, BudgetLineRead.Level, default)).Where(x => x.Name is "BL-SQL-DND-TEST" or "BL-SQL-DND-DEST");
        foreach (var root in old) await Cleanup(data, root.Id);
        var rootId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-DND-TEST"), default);
        var childId = 0;
        var destinationId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-DND-DEST"), default);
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
                UseNextPosition = true, PositionL = reordered.Single(x => x.Id == thirdId).L
            }, default);
            reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            Assert.Equal([secondId, childId, thirdId], reordered.Select(x => x.Id));
            var destination = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [destinationId])).Single();
            var moving = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [secondId])).Single();
            await data.Change(4, null, new(BudgetLineAction.Edit, moving, destination, "BL-Г-новое"), default);
            var moved = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [secondId])).Single();
            Assert.Equal(destinationId, moved.Parent);
            Assert.Equal("BL-Г-новое", moved.Name);
            Assert.True(moved.R > moved.L);
            await data.Change(4, null, new(BudgetLineAction.Edit, moved, null, "BL-Г-корень"), default);
            moved = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [secondId])).Single();
            Assert.Null(moved.Parent);
            await Cleanup(data, secondId);
        }
        finally
        {
            await Cleanup(data, rootId);
            await Cleanup(data, destinationId);
        }
    }

    [Fact]
    public async Task ReorderNonemptyBranchAfterSibling()
    {
        if (Environment.GetEnvironmentVariable("CLAY_BUDGET_TEST") != "1") return;
        using var db = Db();
        var data = new BudgetLineDirectory(db, db);
        var rootId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-DND-BRANCH"), default);
        try
        {
            var root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            var firstId = await data.Change(4, null, new(BudgetLineAction.Create, null, root, "BL-A"), default);
            root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            var secondId = await data.Change(4, null, new(BudgetLineAction.Create, null, root, "BL-B"), default);
            root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            var thirdId = await data.Change(4, null, new(BudgetLineAction.Create, null, root, "BL-C"), default);
            var second = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [secondId])).Single();
            await data.Change(4, null, new(BudgetLineAction.Create, null, second, "BL-B-child"), default);
            var rows = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            await data.Change(4, null, new(BudgetLineAction.Reorder,
                rows.Single(x => x.Id == secondId), rows.Single(x => x.Id == firstId), "BL-B")
            {
                DropTarget = rows.Single(x => x.Id == firstId), Anchor = rows.Single(x => x.Id == firstId),
                After = true, AppendAfterEnd = false,
                PositionL = rows.Single(x => x.Id == firstId).L
            }, default);
            var reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            Assert.Equal([firstId, secondId, thirdId], reordered.Select(x => x.Id));
            var branch = await data.Read(4, null, BudgetLineRead.Branch, default, secondId);
            Assert.Equal(2, branch.Length);
            reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            await data.Change(4, null, new(BudgetLineAction.Reorder,
                reordered.Single(x => x.Id == thirdId), reordered.Single(x => x.Id == firstId), "BL-C")
            {
                DropTarget = reordered.Single(x => x.Id == firstId), Anchor = reordered.Single(x => x.Id == firstId),
                After = true, AppendAfterEnd = false, PositionL = reordered.Single(x => x.Id == firstId).L
            }, default);
            reordered = await data.Read(4, null, BudgetLineRead.Level, default, rootId);
            Assert.Equal([firstId, thirdId, secondId], reordered.Select(x => x.Id));
        }
        finally
        {
            await Cleanup(data, rootId);
        }
    }

    [Fact]
    public async Task ParentLookupFiltersBeforeLimitAndLoadsExactId()
    {
        if (Environment.GetEnvironmentVariable("CLAY_BUDGET_TEST") != "1") return;
        using var db = Db();
        var data = new BudgetLineDirectory(db, db);
        var rootId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-PARENT-LIMIT"), default);
        try
        {
            var lastId = 0;
            for (var index = 0; index < 51; index++)
            {
                var root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
                lastId = await data.Change(4, null, new(BudgetLineAction.Create, null, root,
                    index == 50 ? "BL-PARENT-LAST" : $"BL-PARENT-{index:00}"), default);
            }
            var source = new BudgetLineParentSource(data, 4, null, 0);
            var result = await source.SearchAsync(new() { SearchText = "BL-PARENT-LAST", Limit = 50 });
            Assert.Equal(lastId, Assert.Single(result.Items).Id);
            Assert.False(result.HasMore);
            result = await source.SearchAsync(new() { SearchText = " BL-PARENT-LAST ", Limit = 50 });
            Assert.Equal(lastId, Assert.Single(result.Items).Id);
            result = await source.SearchAsync(new() { SearchText = "BL-PARENT-", Limit = 50 });
            Assert.Equal(50, result.Items.Count);
            Assert.True(result.HasMore);
            Assert.Equal(lastId, (await source.GetByIdAsync(lastId))!.Id);
            Assert.Null(await new BudgetLineParentSource(data, 4, null, rootId).GetByIdAsync(lastId));
        }
        finally
        {
            await Cleanup(data, rootId);
        }
    }

    [Fact]
    public async Task RenameAreaRootAndCopyKeepTheirParents()
    {
        if (Environment.GetEnvironmentVariable("CLAY_BUDGET_TEST") != "1") return;
        using var db = Db();
        var data = new BudgetLineDirectory(db, db);
        var containerId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-AREA-CONTAINER"), default);
        try
        {
            var container = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [containerId])).Single();
            var areaId = await data.Change(4, null, new(BudgetLineAction.Create, null, container, "BL-SQL-AREA"), default);
            var area = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [areaId])).Single();
            var leafId = await data.Change(4, null, new(BudgetLineAction.Create, null, area, "BL-SQL-AREA-LEAF"), default);
            area = (await data.Read(4, areaId, BudgetLineRead.Selected, default, ids: [areaId])).Single();
            await data.Change(4, areaId, new(BudgetLineAction.Edit, area, null, "BL-SQL-AREA-RENAMED")
            { PreserveParent = true }, default);
            area = (await data.Read(4, areaId, BudgetLineRead.Selected, default, ids: [areaId])).Single();
            Assert.Equal(containerId, area.Parent);
            var leaf = (await data.Read(4, areaId, BudgetLineRead.Selected, default, ids: [leafId])).Single();
            var copyId = await data.Change(4, areaId, new(BudgetLineAction.Copy, leaf, area, "BL-SQL-AREA-COPY"), default);
            var copy = (await data.Read(4, areaId, BudgetLineRead.Selected, default, ids: [copyId])).Single();
            Assert.Equal(areaId, copy.Parent);
        }
        finally
        {
            await Cleanup(data, containerId);
        }
    }

    [Fact]
    public async Task MissingSortProcedureReturnsErrorWithoutChangingTree()
    {
        if (Environment.GetEnvironmentVariable("CLAY_BUDGET_TEST") != "1") return;
        using var db = Db();
        var data = new BudgetLineDirectory(db, db);
        var old = (await data.Read(4, null, BudgetLineRead.Level, default)).Where(x => x.Name == "BL-SQL-SORT-TEST");
        foreach (var item in old) await Cleanup(data, item.Id);
        var rootId = await data.Change(4, null, new(BudgetLineAction.Create, null, null, "BL-SQL-SORT-TEST"), default);
        try
        {
            var root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            await data.Change(4, null, new(BudgetLineAction.Create, null, root, "BL-SQL-SORT-CHILD"), default);
            root = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            await Assert.ThrowsAsync<SqlException>(() => data.SortChildren(4, root, default));
            var after = (await data.Read(4, null, BudgetLineRead.Selected, default, ids: [rootId])).Single();
            Assert.True(root.Same(after));
        }
        finally
        {
            await Cleanup(data, rootId);
        }
    }
}
