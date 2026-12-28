using System.Reflection;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки вычисления позиции reorder в обоих направлениях.</summary>
public sealed class ClayTreeReorderTests
{
    /// <summary>Позиция after учитывает перенос сверху и снизу, before сохраняет исходные правила.</summary>
    [Theory]
    [InlineData(0, 1, "after", 3)]
    [InlineData(3, 0, "after", 3)]
    [InlineData(3, 2, "after", 7)]
    [InlineData(2, 0, "before", 1)]
    [InlineData(2, 1, "before", 3)]
    [InlineData(0, 2, "before", 3)]
    public void ComputeNewLeft_UsesDropDirection(int draggedIndex, int targetIndex, string zone, long expected)
    {
        var siblings = new[]
        {
            Node("a", 1), Node("b", 3), Node("c", 5), Node("d", 7),
        };
        var method = typeof(ClayTreeView).GetMethod("ComputeNewLeft", BindingFlags.Static | BindingFlags.NonPublic)!;

        var actual = (long)method.Invoke(null, [siblings, siblings[draggedIndex], siblings[targetIndex], zone])!;

        Assert.Equal(expected, actual);
    }

    /// <summary>Все направления, края, соседние позиции и широкая ветвь.</summary>
    [Fact]
    public void EveryInsertionSlot()
    {
        var siblings = new[] { Node("a",1), Node("wide",3), Node("c",11), Node("d",13) };
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var compute = typeof(ClayTreeView).GetMethod("ComputeNewLeft",flags)!;
        var noop = typeof(ClayTreeView).GetMethod("IsReorderNoOp",flags)!;
        foreach (var source in siblings)
        foreach (var target in siblings.Where(x => x != source))
        foreach (var zone in new[]{"before","after"})
        {
            var expected = siblings.Where(x => x != source).ToList();
            expected.Insert(expected.IndexOf(target) + (zone == "after" ? 1 : 0),source);
            object[] args = [siblings,source,target,zone];
            var unchanged = (bool)noop.Invoke(null,args)!;
            Assert.Equal(expected.SequenceEqual(siblings),unchanged);
            if (unchanged) continue;
            var left = (long)compute.Invoke(null,args)!;
            var index = Array.FindIndex(siblings,x=>x.Left==left);
            var actual = siblings.Where(x=>x!=source).ToList();
            actual.Insert(index,source);
            Assert.Equal(expected,actual);
        }
    }

    private static ClayTreeNode Node(string id, long left) => new()
    {
        Id = id, Left = left, Right = left == 3 && id == "wide" ? 10 : left + 1,
    };
}
