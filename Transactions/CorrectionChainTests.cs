using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class CorrectionChainTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Traverse_FromAnyPointReturnsSameChain(int start)
    {
        var nodes = new[]
        {
            new CorrectionNode { Id = 1, TypeId = 2078, Next = [2] },
            new CorrectionNode { Id = 2, TypeId = 2078, Previous = [1], Next = [3] },
            new CorrectionNode { Id = 3, TypeId = 2078, Previous = [2] }
        };
        var result = await CorrectionChain.TraverseAsync(start, 2078, (id, _) =>
            Task.FromResult(nodes.SingleOrDefault(x => x.Id == id)));
        Assert.Equal([1, 2, 3], result.Ids);
        Assert.True(result.RequiresCorrection);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Traverse_RootBranchFailsIdenticallyFromEveryNode(int start)
    {
        var nodes = new[]
        {
            new CorrectionNode { Id = 1, TypeId = 2078, Next = [2, 3] },
            new CorrectionNode { Id = 2, TypeId = 2078, Previous = [1] },
            new CorrectionNode { Id = 3, TypeId = 2078, Previous = [1] }
        };
        await Assert.ThrowsAsync<FormatException>(() => CorrectionChain.TraverseAsync(start, 2078,
            (id, _) => Task.FromResult(nodes.SingleOrDefault(x => x.Id == id))));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Traverse_MergedParentsFailIdenticallyFromEveryNode(int start)
    {
        var nodes = new[]
        {
            new CorrectionNode { Id = 1, TypeId = 2078, Next = [3] },
            new CorrectionNode { Id = 2, TypeId = 2078, Next = [3] },
            new CorrectionNode { Id = 3, TypeId = 2078, Previous = [1, 2] }
        };
        await Assert.ThrowsAsync<FormatException>(() => CorrectionChain.TraverseAsync(start, 2078,
            (id, _) => Task.FromResult(nodes.SingleOrDefault(x => x.Id == id))));
    }

    [Fact]
    public async Task Traverse_AsymmetricLinkFailsClosed()
    {
        var nodes = new[]
        {
            new CorrectionNode { Id = 1, TypeId = 2078, Next = [2] },
            new CorrectionNode { Id = 2, TypeId = 2078, Previous = [] }
        };
        await Assert.ThrowsAsync<FormatException>(() => CorrectionChain.TraverseAsync(1, 2078,
            (id, _) => Task.FromResult(nodes.SingleOrDefault(x => x.Id == id))));
    }

    [Fact]
    public async Task Traverse_RejectsCycleBranchMissingAndTypeChange()
    {
        var cycle = new[]
        {
            new CorrectionNode { Id = 1, TypeId = 2078, Previous = [2], Next = [2] },
            new CorrectionNode { Id = 2, TypeId = 2078, Previous = [1], Next = [1] }
        };
        await Assert.ThrowsAsync<FormatException>(() => CorrectionChain.TraverseAsync(1, 2078,
            (id, _) => Task.FromResult(cycle.SingleOrDefault(x => x.Id == id))));
        await Assert.ThrowsAsync<FormatException>(() => CorrectionChain.TraverseAsync(1, 2078,
            (id, _) => Task.FromResult<CorrectionNode?>(new() { Id = 1, TypeId = 2078, Previous = [2, 3] })));
        await Assert.ThrowsAsync<FormatException>(() => CorrectionChain.TraverseAsync(1, 2078,
            (id, _) => Task.FromResult<CorrectionNode?>(new() { Id = 1, TypeId = 2078, Next = [9] })));
        await Assert.ThrowsAsync<FormatException>(() => CorrectionChain.TraverseAsync(1, 2078,
            (id, _) => Task.FromResult<CorrectionNode?>(new() { Id = id, TypeId = id == 1 ? 2078 : 2145, Next = id == 1 ? [2] : [] })));
    }
}
