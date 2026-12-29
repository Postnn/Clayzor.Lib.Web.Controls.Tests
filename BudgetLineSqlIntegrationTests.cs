using Clayzor.Lib.DALC;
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
}
