using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Совместимость по решению #153 после исключения выбранной строки.</summary>
public sealed class StoreExpandCompatibilityTests
{
    /// <summary>Оба API получают один порядок, контрольная строка нужна только новому API.</summary>
    [Theory, InlineData(0), InlineData(499), InlineData(500), InlineData(501)]
    public async Task Prefix(int count)
    {
        var scope=new StoreScope(StoreCatalog.Storage,[],[3]);
        int[] ids=[3,..Enumerable.Range(10,count).Reverse()];
        var expected=ids.Skip(1).Take(500).ToArray();
        using var remote=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            Assert.Contains("@Selected",cmd.CommandText);
            var excluded=(int)cmd.Parameters["Selected1"].Value!;
            var take=(int)cmd.Parameters["Take"].Value!;
            return Script.Rows(ids.Where(x=>x!=excluded).Take(take).Select(i=>Script.Row(("Id",i))).ToArray());
        }};
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        using var real=new StoreSelectDataSource(scope,db,null,new Employee{Id=54});
        using var fake=new StoreSelectDataSource(scope,(s,_,_,take,_)=>Task.FromResult(
            ids.Except(s.Selected).Take(take).Select(i=>new StoreOption{Id=i}).ToArray()));
        foreach(var source in new[]{fake,real})
        {
            Assert.Equal(expected,(await source.ExpandAsync("")).Select(i=>i.Id));
            var page=await source.ExpandPageAsync("");
            Assert.Equal(expected,page.Items.Select(i=>i.Id));
            Assert.Equal(count>500,page.HasMore);
        }
        Assert.Equal(new[]{500,501},remote.ParameterLog.Select(p=>(int)p["Take"]!));
    }

    /// <summary>Отмена и отказ транспорта доходят до вызывающего кода.</summary>
    [Fact]
    public async Task Errors()
    {
        using var source=new StoreSelectDataSource(new(StoreCatalog.Storage,[],[]),(_,_,_,_,token)=>
        {
            token.ThrowIfCancellationRequested();
            throw new UnauthorizedAccessException();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>source.ExpandAsync("",new(true)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>source.ExpandAsync(""));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>source.ExpandPageAsync("",new(true)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>source.ExpandPageAsync(""));
    }
}
