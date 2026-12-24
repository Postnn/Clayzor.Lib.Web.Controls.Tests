using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Один непустой транспорт на весь путь от DBSelect до потребителя для каждой фикстуры.</summary>
public sealed class StoreR2LookupTests(ITestOutputHelper output)
{
    private static readonly Employee Actor = new(){Id=41};
    private static int? Id(DbCommand cmd) => cmd.Parameters["Id"].Value as int?;
    private static int Take(DbCommand cmd) => (int)cmd.Parameters["Take"].Value!;
    private static DbManager Database(ScriptedConnection transport) => new("Server=synthetic",new FakeSqlErrorHandler(),()=>transport);

    /// <summary>Проверяет все подписи непосредственно у получателя, включая пустые части и недопустимый ID.</summary>
    [Fact]
    public async Task Captions()
    {
        (int Key,string Name,string Iban)[] stores=[(92,"Dock","RX"),(93,"","RY"),(94,"",""),(95,"Rail",""),(96,"Other","OUT"),(97,"Selected","XX")];
        using var remote=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>
            {
                Assert.Equal(21,cmd.Parameters["Types1"].Value);
                Assert.Equal(97,cmd.Parameters["Selected1"].Value);
                var rows=stores.Where(x=>x.Key is not (96 or 97) && (Id(cmd)==null || x.Key==Id(cmd)))
                    .OrderBy(x=>x.Name,StringComparer.Ordinal).ThenBy(x=>x.Key).Take(Take(cmd));
                return Script.Rows(rows.Select(x=>Script.Row(("Id",x.Key),("Name",x.Name),("Iban",x.Iban),
                    ("TypeName","Depot"),("Resource","Goods"),("Keeper","Keeper"),("Manager","Owner"))).ToArray());
            }
        };
        using var db=Database(remote);
        using var source=new StoreSelectDataSource(new(StoreCatalog.Store,[],[97],Types:[21]),db,null,Actor);
        var quick=await source.SearchAsync(new(){Limit=3});
        var expanded=await source.ExpandPageAsync("");
        Assert.True(quick.HasMore);
        Assert.False(expanded.HasMore);
        Assert.Equal([93,94,92],quick.Items.Select(x=>x.Id));
        Assert.Equal([93,94,92,95],expanded.Items.Select(x=>x.Id));
        Assert.Equal(quick.Items,expanded.Items.Take(3));
        foreach (var (id,display,full,caption) in new[]{(92,"Dock/RX","Dock/RX","RX/Dock"),
                     (93,"RY","RY","RY"),(94,"",new string('_',21),""),(95,"Rail","Rail","Rail")})
        {
            var item=Assert.IsType<StoreOption>(await source.GetByIdAsync(id));
            Assert.Equal(expanded.Items.Single(x=>x.Id==id),item);
            Assert.Equal((display,full,caption),(item.DisplayName,item.FullName,item.GetCaption()));
            Assert.Equal(("Depot","Goods","Keeper","Owner"),(item.TypeName,item.Resource,item.Keeper,item.Manager));
        }
        Assert.Null(await source.GetByIdAsync(96));
        var before=remote.CommandLog.Count;
        Assert.Null(await source.GetByIdAsync(97));
        Assert.Equal(before,remote.CommandLog.Count);
        StoreR2Commands.Emit(output,"captions",remote);
    }

    /// <summary>Строка контроля остаётся доступной по ID. Следующая страница принадлежит каталогу.</summary>
    [Theory,InlineData(499),InlineData(500),InlineData(501),InlineData(503)]
    public async Task Boundary(int count)
    {
        var ids=Enumerable.Range(6001,count).ToArray();
        using var remote=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>
            {
                if(cmd.Parameters.Contains("Start"))
                {
                    var lo=Convert.ToInt32(cmd.Parameters["Start"].Value);
                    var hi=Convert.ToInt32(cmd.Parameters["Finish"].Value);
                    return Script.Rows(ids.Skip(lo-1).Take(hi-lo+1).Select(x=>Script.Row(("Id",x),("Name",$"S{x}"),("Total",count))).ToArray());
                }
                var rows=ids.Where(x=>Id(cmd)==null || x==Id(cmd)).Take(Take(cmd));
                return Script.Rows(rows.Select(x=>Script.Row(("Id",x),("Name",$"S{x}"),("Iban",$"I{x}"))).ToArray());
            }
        };
        using var db=Database(remote);
        using var source=new StoreSelectDataSource(new(StoreCatalog.Store,[],[]),db,null,Actor);
        var quick=await source.SearchAsync(new(){Limit=500});
        var expanded=await source.ExpandPageAsync("");
        Assert.Equal(count>500,quick.HasMore);
        Assert.Equal(count>500,expanded.HasMore);
        Assert.Equal(ids.Take(500),quick.Items.Select(x=>x.Id));
        Assert.Equal(quick.Items,expanded.Items);
        var last=quick.Items.Last();
        Assert.Equal(count<500?6499:6500,last.Id);
        Assert.Equal(last,await source.GetByIdAsync(last.Id));
        var control=await source.GetByIdAsync(6501);
        Assert.Equal(count>500?6501:null,control?.Id);
        if(control!=null)
            Assert.Equal(("S6501/I6501","S6501/I6501","I6501/S6501"),(control.DisplayName,control.FullName,control.GetCaption()));
        if(count==503)
        {
            var tail=await StoreDirectoryRow.ReadAsync(db,Actor,"",2,500,[],null,[],default,new(Sort:"КодСклада ASC"));
            Assert.Equal([6501,6502,6503],tail.Select(x=>x.Id));
            Assert.All(tail,x=>Assert.Equal(503,x.Total));
        }
        StoreR2Commands.Emit(output,"limit"+count,remote);
    }

    /// <summary>Только DS_doc, без повторного подсчёта одинаковых сторон и без расширения при ошибке.</summary>
    [Fact]
    public async Task Agreements()
    {
        using var persons=new ScriptedConnection(new(),false);
        using var docs=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>
            {
                var required=(int)cmd.Parameters["Required"].Value!;
                var parties=cmd.Parameters.Cast<DbParameter>().Where(x=>x.ParameterName.StartsWith("Ids")).Select(x=>(int)x.Value!).ToArray();
                var candidates=new Dictionary<int,int[]>{[41]=[7],[42]=[8],[43]=[7,8],[44]=[7,7],[45]=[9]};
                var rows=candidates.Where(x=>x.Value.Intersect(parties).Count()>=required && (Id(cmd)==null || x.Key==Id(cmd)));
                return Script.Rows(rows.Take(Take(cmd)).Select(x=>Script.Row(("Id",x.Key),("Name","D"+x.Key))).ToArray());
            }
        };
        using var people=Database(persons);
        using var documents=Database(docs);
        using var source=new StoreSelectDataSource(new(StoreCatalog.Agreement,[],[]),people,documents,Actor);
        await Assert.ThrowsAsync<FormatException>(()=>source.SearchAsync(new(){Limit=20}));
        await Assert.ThrowsAsync<FormatException>(()=>source.ExpandPageAsync(""));
        await Assert.ThrowsAsync<FormatException>(()=>source.GetByIdAsync(41));
        using var absent=new StoreSelectDataSource(new(StoreCatalog.Agreement,[7],[]),people,null,Actor);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>absent.GetByIdAsync(41));
        Assert.Empty(docs.CommandLog);
        foreach (var (parties,card,expected) in new (int[],int?,int[])[]{
            ([7,8],null,[41,42,43,44]),([7,8],12,[43]),([7,7],12,[41,43,44]),([8],null,[42,43])})
        {
            source.Change(new(StoreCatalog.Agreement,parties,[],CardType:card));
            var quick=await source.SearchAsync(new(){Limit=20});
            var expanded=await source.ExpandPageAsync("");
            Assert.Equal(expected,quick.Items.Select(x=>x.Id));
            Assert.Equal(quick.Items,expanded.Items);
            Assert.False(quick.HasMore || expanded.HasMore);
            foreach (var id in Enumerable.Range(41,6))
            {
                var item=await source.GetByIdAsync(id);
                Assert.Equal(expected.Contains(id)?"D"+id:null,item?.Name);
            }
        }
        Assert.Empty(persons.CommandLog);
        Assert.All(docs.CommandLog,sql=>Assert.Contains("vwДокументы",sql));
        StoreR2Commands.Emit(output,"docs",docs);
    }

    /// <summary>Обычная строка с T00: остаётся текстом даже при переносе в модель.</summary>
    [Fact]
    public async Task TimestampLikeText()
    {
        using var remote=new ScriptedConnection(new([Script.Rows(Script.Row(("Id",80),("Name","ABCT00:19")))]),false);
        using var db=Database(remote);
        using var source=new StoreSelectDataSource(new(StoreCatalog.Storage,[],[]),db,null,Actor);
        Assert.Equal(80,Assert.Single((await source.ExpandPageAsync("ABCT00:19")).Items).Id);
        Assert.Equal("%ABCT00:19%",remote.ParameterLog.Single()["Search"]);
        StoreR2Commands.Emit(output,"string",remote);
    }
}
