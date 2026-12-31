using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionProjectGuardTests
{
    [Fact]
    public async Task NonProjectFilter_DoesNotReadRoleOrProjectTables()
    {
        using var documents = Connection(out var documentConnection);
        using var people = Connection(out var peopleConnection);
        using var users = Connection(out _);
        var root = new TransactionFilterNode.Leaf(new(TransactionFilterField.Amount,
            TransactionFilterOperator.GreaterThan, 0m));

        await TransactionProjectGuard.ValidateAsync(documents, people, users, new Employee { Id = 54 }, root);

        Assert.Empty(documentConnection.CommandLog);
        Assert.Empty(peopleConnection.CommandLog);
    }

    [Fact]
    public async Task ProjectLeaf_WithoutFinancialRoleIsRejectedBeforeDataRead()
    {
        using var documents = Connection(out var documentConnection, Grant());
        using var people = Connection(out var peopleConnection);
        using var users = Connection(out _);
        var root = new TransactionFilterNode.Leaf(new(TransactionFilterField.ProjectBeforeId,
            TransactionFilterOperator.Equals, 999999));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TransactionProjectGuard.ValidateAsync(
            documents, people, users, new Employee { Id = 54 }, root));

        Assert.Single(documentConnection.CommandLog);
        Assert.Empty(peopleConnection.CommandLog);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NegatedSubtree_RequiresCurrentlyAccessibleRoot(bool missing)
    {
        using var documents = Connection(out _, Grant());
        using var people = Connection(out var peopleConnection, Grant(), missing
            ? Script.Rows()
            : Script.Rows(Script.Row(("Id", 999999), ("Match", true))));
        using var users = Connection(out _);
        var employee = new Employee { Id = 54 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)Роли.Аудитор_реализации, PersonId = 0 }]);
        var root = new TransactionFilterNode.Special(new(TransactionSpecialKind.Project)
        {
            Project = new TransactionProjectSpec(999999, true, true)
        });

        if (missing)
            await Assert.ThrowsAsync<FormatException>(() => TransactionProjectGuard.ValidateAsync(
                documents, people, users, employee, root));
        else
            await TransactionProjectGuard.ValidateAsync(documents, people, users, employee, root);

        Assert.Equal(2, peopleConnection.CommandLog.Count);
    }

    [Fact]
    public async Task CrossProjects_RequiresBothCurrentlyAccessibleRoots()
    {
        using var documents = Connection(out _, Grant());
        using var people = Connection(out var peopleConnection, Grant(),
            Script.Rows(Script.Row(("Id", 10), ("Match", true))));
        using var users = Connection(out _);
        var employee = new Employee { Id = 54 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)Роли.Аудитор_реализации, PersonId = 0 }]);
        var root = new TransactionFilterNode.Special(new(TransactionSpecialKind.CrossProjects)
        {
            Project = new TransactionProjectSpec(10),
            OtherProject = new TransactionProjectSpec(999999, true, true)
        });

        await Assert.ThrowsAsync<FormatException>(() => TransactionProjectGuard.ValidateAsync(
            documents, people, users, employee, root));

        Assert.Equal(2, peopleConnection.CommandLog.Count);
    }

    [Fact]
    public void NegatedSubtree_InMemoryMissingRootFailsClosed()
    {
        var root = new TransactionFilterNode.Special(new(TransactionSpecialKind.Project)
        {
            Project = new TransactionProjectSpec(999999, true, true)
        });
        var rows = new[] { new TransactionSearchRow { Id = 1, ProjectBeforeId = 10 } };

        Assert.Throws<FormatException>(() => TransactionFilter.Apply(rows, root, new TransactionFilterContext()));
    }

    private static ScriptEntry Grant() => Script.Rows(Script.Row(("CanBrowse", true), ("CanSelect", true),
        ("CanInsert", true), ("CanUpdate", true), ("CanDelete", true)));

    private static DbManager Connection(out ScriptedConnection connection, params ScriptEntry[] entries)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(entries), false);
        var factory = connection;
        return new DbManager("Server=synthetic", new FakeSqlErrorHandler(), () => factory);
    }
}
