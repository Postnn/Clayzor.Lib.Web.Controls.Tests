using Clayzor.Lib.Entities.Transactions;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Dapper;
using Kesco.App.Web.Transactions.Services;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionGridQueryTests
{
    [Fact]
    public void UnknownColumnOperatorAndMissingParameterAreRejected()
    {
        Assert.Throws<FormatException>(() => TransactionGridQuery.ToDomain(new()
        {
            Nodes = [new ColumnFilter { Column = "Unknown", Operator = ColumnFilterOperator.Equals, Value = 1 }]
        }));
        Assert.Throws<FormatException>(() => TransactionGridQuery.ToDomain(new()
        {
            Nodes = [new ColumnFilter { Column = "Id", Operator = (ColumnFilterOperator)999, Value = 1 }]
        }));
        Assert.Throws<FormatException>(() => TransactionGridQuery.ToDomain(new()
        {
            Nodes = [new ClayNamedCondition("TxParam", 1)]
        }));
    }

    [Fact]
    public void EmptyNestedGroups_ArePrunedWithoutDroppingKnownConditions()
    {
        var root = TransactionGridQuery.ToDomain(new()
        {
            Nodes =
            [
                new ClayFilterGroupNode { Logic = LogicalOperator.Or },
                new ColumnFilter { Column = "Id", Operator = ColumnFilterOperator.Equals, Value = 103 }
            ]
        });
        var parameters = new DynamicParameters();
        var sql = TransactionFilter.BuildSql(root, parameters);

        Assert.Contains("_src.Id", sql);
        Assert.Equal(103, parameters.Get<int>("tx0"));
        Assert.Null(TransactionGridQuery.ToDomain(new()));
    }

    [Fact]
    public void UserTextIsAlwaysAParameter()
    {
        var root = TransactionGridQuery.ToDomain(new()
        {
            Nodes = [new ColumnFilter
            {
                Column = "Description", Operator = ColumnFilterOperator.Contains, Value = "x%' OR 1=1--"
            }]
        });
        var parameters = new DynamicParameters();
        var sql = TransactionFilter.BuildSql(root, parameters);
        Assert.Contains("LIKE", sql);
        Assert.DoesNotContain("OR 1=1", sql);
        Assert.Equal("%x\\%' OR 1=1--%", parameters.Get<string>("tx0"));
    }

    [Fact]
    public void DateOperators_UseWholeCalendarDayAndParseRuBeforeInvariant()
    {
        var equals = ToDateNode(ColumnFilterOperator.Equals);
        var equalGroup = Assert.IsType<TransactionFilterNode.Group>(equals);
        Assert.Equal(TransactionFilterLogic.And, equalGroup.Logic);
        var from = Assert.IsType<TransactionFilterNode.Leaf>(equalGroup.Nodes[0]);
        var to = Assert.IsType<TransactionFilterNode.Leaf>(equalGroup.Nodes[1]);
        Assert.Equal(new DateTime(2026, 2, 1), from.Condition.Value);
        Assert.Equal(new DateTime(2026, 2, 2), to.Condition.Value);
        Assert.Equal(TransactionFilterOperator.GreaterThanOrEqual, from.Condition.Operator);
        Assert.Equal(TransactionFilterOperator.LessThan, to.Condition.Operator);

        var notEqualGroup = Assert.IsType<TransactionFilterNode.Group>(ToDateNode(ColumnFilterOperator.NotEquals));
        Assert.Equal(TransactionFilterLogic.Or, notEqualGroup.Logic);
        Assert.Equal(TransactionFilterOperator.LessThan,
            Assert.IsType<TransactionFilterNode.Leaf>(notEqualGroup.Nodes[0]).Condition.Operator);
        Assert.Equal(TransactionFilterOperator.GreaterThanOrEqual,
            Assert.IsType<TransactionFilterNode.Leaf>(notEqualGroup.Nodes[1]).Condition.Operator);

        var through = Assert.IsType<TransactionFilterNode.Leaf>(ToDateNode(ColumnFilterOperator.LessThanOrEqual));
        Assert.Equal(TransactionFilterOperator.LessThan, through.Condition.Operator);
        Assert.Equal(new DateTime(2026, 2, 2), through.Condition.Value);
    }

    private static TransactionFilterNode ToDateNode(ColumnFilterOperator operation)
    {
        var root = Assert.IsType<TransactionFilterNode.Group>(TransactionGridQuery.ToDomain(new()
        {
            Nodes = [new ColumnFilter { Column = "Date", Operator = operation, Value = "01.02.2026" }]
        }));
        return root.Nodes.Single();
    }

    [Fact]
    public void SwapSidesTwiceRestoresFieldsAndGroups()
    {
        var root = new ClayFilterGroupNode
        {
            Logic = LogicalOperator.Or,
            Nodes =
            [
                new ColumnFilter { Column = "PersonBeforeId", Operator = ColumnFilterOperator.Equals, Value = 1 },
                new ClayFilterGroupNode
                {
                    Logic = LogicalOperator.And,
                    Nodes =
                    [
                        new ColumnFilter { Column = "StoreAfterId", Operator = ColumnFilterOperator.Equals, Value = 2 },
                        new ColumnFilter { Column = "BankBefore", Operator = ColumnFilterOperator.Equals, Value = true },
                        new ColumnFilter { Column = "ResidentBefore", Operator = ColumnFilterOperator.Equals, Value = true }
                    ]
                }
            ]
        };
        var twice = TransactionGridQuery.SwapSides(TransactionGridQuery.SwapSides(root));
        Assert.Equal(Signature(root), Signature(twice));
        Assert.Equal([1, 2, 3], TransactionGridQuery.Conditions.Select(condition => condition.Id));
    }

    private static string Signature(IClayFilterNode node) => node switch
    {
        ClayFilterGroupNode group => $"{group.Logic}[{string.Join(',', group.Nodes.Select(Signature))}]",
        ColumnFilter leaf => $"{leaf.Column}:{leaf.Operator}:{leaf.Value}",
        ClayNamedCondition named => $"{named.Kind}:{named.Id}",
        ValueFilter values => $"{values.Column}:{values.Negate}:{string.Join(',', values.Values)}",
        _ => node.GetType().Name
    };
}
