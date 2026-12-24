using System.Runtime.CompilerServices;
using System.Text.Json;
using Clayzor.Lib.Entities.Stores;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Те же операции, что и у формы, на исходных массивах V4.</summary>
public sealed class StorePlanTests
{
    private static StorePlan Plan(int[] rows,int[] selected)=>new(1,rows.Select((i,n)=>new StorePosition(i,n+1,i.ToString())),selected);
    private static string Source([CallerFilePath]string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"StoreOrder.json");

    /// <summary>Семь различий и двадцать четыре вставки.</summary>
    [Fact]
    public void Vectors()
    {
        using var data=JsonDocument.Parse(File.ReadAllText(Source()));
        int count=0;
        foreach(var x in data.RootElement.GetProperty("differences").EnumerateArray())
        {
            Assert.Equal(x.GetProperty("expectedDiff").Deserialize<int[]>(),
                StorePlan.Differences(x.GetProperty("before").Deserialize<int[]>()!,x.GetProperty("after").Deserialize<int[]>()!));
            count++;
        }
        foreach(var x in data.RootElement.GetProperty("insertions").EnumerateArray())
        {
            var plan=Plan(x.GetProperty("before").Deserialize<int[]>()!,x.GetProperty("selection").Deserialize<int[]>()!);
            plan.InsertPage(x.GetProperty("page").GetInt32(),x.GetProperty("size").GetInt32(),x.GetProperty("bottom").GetBoolean());
            Assert.Equal(x.GetProperty("expected").Deserialize<int[]>(),plan.Rows.Select(i=>i.Id));
            Assert.Equal(plan.Original.Select(i=>i.Id).Order(),plan.Rows.Select(i=>i.Id).Order());
            count++;
        }
        Assert.Equal(31,count);
    }

    /// <summary>Разрывное выделение, неизвестная цель и собственная группа.</summary>
    [Fact]
    public void Step()
    {
        var p=Plan([1,2,3,4,5],[2,4,999]);
        Assert.False(p.Dirty);
        Assert.Equal(2,p.Selected.Count);
        p.Step(false);
        Assert.Equal([2,1,4,3,5],p.Rows.Select(i=>i.Id));
        p.Step(true);p.Step(true);
        Assert.Equal([1,3,2,5,4],p.Rows.Select(i=>i.Id));
        Assert.False(p.Drop(4));
        Assert.False(p.After("нет"));
        Assert.True(p.After("\"5\""));
        Assert.Equal([1,3,5,2,4],p.Rows.Select(i=>i.Id));
        Assert.True(p.After("0"));
        Assert.Equal([2,4,1,3,5],p.Rows.Select(i=>i.Id));
        p.Exclude();
        Assert.Equal([1,3,5],p.Rows.Select(i=>i.Id));
        Assert.Empty(Plan([],[2]).Selected);
    }
}
