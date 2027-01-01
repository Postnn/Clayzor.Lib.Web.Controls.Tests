using Clayzor.Lib.Entities.Transactions;
using Dapper;
using Kesco.App.Web.Transactions.Services;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionConditionEditTests
{
    [Fact]
    public void CrossProjects_CaptionMatchesInvertedExecutableCondition()
    {
        var edit = new TransactionConditionEdit
        {
            Kind = TransactionSpecialKind.CrossProjects,
            Project = new TransactionProjectSpec(10),
            OtherProject = new TransactionProjectSpec(20),
            ProjectLabel = "A10",
            OtherProjectLabel = "B20"
        };

        Assert.Contains("ДО ← A «A10»: не равен 10", edit.Caption);
        Assert.Contains("ПОСЛЕ ← B «B20»: не равен 20", edit.Caption);
        var root = new TransactionFilterNode.Special(new(TransactionSpecialKind.CrossProjects)
        {
            Project = edit.Project,
            OtherProject = edit.OtherProject
        });
        var parameters = new DynamicParameters();
        var sql = TransactionFilter.BuildSql(root, parameters);

        Assert.Contains("ProjectBeforeId IS NOT NULL", sql);
        Assert.Contains("ProjectAfterId IS NOT NULL", sql);
        Assert.Equal(10, parameters.Get<int>("tx0"));
        Assert.Equal(20, parameters.Get<int>("tx1"));
    }

    [Theory]
    [InlineData(false, false, "равен 10")]
    [InlineData(true, false, "равен 10")]
    [InlineData(false, true, "вне поддерева 10")]
    [InlineData(true, true, "в поддереве 10")]
    public void CrossProjects_CaptionDescribesEffectiveInversion(bool negate, bool children, string expected)
    {
        var edit = new TransactionConditionEdit
        {
            Kind = TransactionSpecialKind.CrossProjects,
            Project = new TransactionProjectSpec(10, children, negate),
            OtherProject = new TransactionProjectSpec(20)
        };

        Assert.Contains(expected, edit.Caption);
    }

    [Fact]
    public void CrossProjects_EmptyInputDescribesNotNullAfterInversion()
    {
        var edit = new TransactionConditionEdit
        {
            Kind = TransactionSpecialKind.CrossProjects,
            Project = new TransactionProjectSpec(null),
            OtherProject = new TransactionProjectSpec(20)
        };

        Assert.Contains("ДО", edit.Caption);
        Assert.Contains("IS NOT NULL", edit.Caption);
    }
}
