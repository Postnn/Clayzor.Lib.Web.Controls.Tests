using System.Data.Common;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Сверяет объекты, полученные через Dapper, со всеми полями результата выборки Stores.</summary>
public sealed class StoreR3ProjectionTests(ITestOutputHelper trace)
{
    private sealed record Expected(int Id,string Name,string Iban,string Keeper,string Manager,
        string Display,string Full,string Reverse);

    // Порядок ответа транспорта. В независимой модели строки вставляются в другом порядке.
    private static readonly Expected[] Answer =
    [
        new(98,"Zulu","Z8","A","M1","Zulu/Z8","Zulu/Z8","Z8/Zulu"),
        new(99,"Zulu","Z9","A","M2","Zulu/Z9","Zulu/Z9","Z9/Zulu"),
        new(93,"","RY","B","M1","RY","RY","RY"),
        new(94,"","","B","M2","",new string('_',21),""),
        new(6501,"Alpha","A1","B","M2","Alpha/A1","Alpha/A1","A1/Alpha"),
        new(92,"Dock","RX","B","M1","Dock/RX","Dock/RX","RX/Dock"),
        new(95,"Rail","","B","M1","Rail","Rail","Rail")
    ];

    private static readonly string[] Columns=["Id","Name","Iban","TypeName","Resource","Keeper","Manager"];

    private static ScriptEntry Reply(DbCommand command)
    {
        var parameters=command.Parameters;
        Assert.Equal(21,parameters["Types1"].Value);
        Assert.Equal(97,parameters["Selected1"].Value);
        int? id=parameters["Id"].Value as int?;
        var rows=Answer.Where(row=>!id.HasValue || row.Id==id).Take((int)parameters["Take"].Value!)
            .Select(row=>Script.Row(("Id",row.Id),("Name",row.Name),("Iban",row.Iban),("TypeName","Depot"),
                ("Resource","Goods"),("Keeper",row.Keeper),("Manager",row.Manager))).ToArray();
        foreach(var row in rows) Assert.Equal(Columns,row.Keys);
        return Script.Rows(rows);
    }

    private void Verify(ScriptedConnection db,string tag,IEnumerable<StoreOption> returned,
        int[] expected,bool? more=null)
    {
        var rows=returned.ToArray();
        Assert.Equal(expected,rows.Select(x=>x.Id));
        foreach(var row in rows)
        {
            var reference=Answer.Single(x=>x.Id==row.Id);
            Assert.Equal((reference.Name,reference.Iban,"Depot","Goods",reference.Keeper,reference.Manager),
                (row.Name,row.Iban,row.TypeName,row.Resource,row.Keeper,row.Manager));
            Assert.Equal((reference.Display,reference.Full,reference.Reverse),
                (row.DisplayName,row.FullName,row.GetCaption()));
        }
        var packet=new
        {
            tag, columns=Columns,sql=db.CommandLog.Last(),args=db.ParameterLog.Last(),more,
            items=rows.Select(x=>new{x.Id,x.Name,x.Iban,x.TypeName,x.Resource,x.Keeper,x.Manager,
                x.DisplayName,x.FullName,Caption=x.GetCaption()})
        };
        trace.WriteLine("R3 "+JsonSerializer.Serialize(packet));
    }

    /// <summary>Первая страница обрывается на одинаковой подписи. Выбранный и недопустимый ID не возвращаются.</summary>
    [Fact]
    public async Task Projection()
    {
        using var remote=new ScriptedConnection(new(),false){ Respond=Reply };
        using var people=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        using var source=new StoreSelectDataSource(new(StoreCatalog.Store,[],[97],Types:[21]),people,null,new Employee{Id=54});
        var first=await source.SearchAsync(new(){Limit=1});
        Assert.True(first.HasMore);
        Verify(remote,"cut",first.Items,[98],first.HasMore);
        var quick=await source.SearchAsync(new(){Limit=6});
        Assert.True(quick.HasMore);
        Verify(remote,"quick",quick.Items,[98,99,93,94,6501,92],quick.HasMore);
        var expanded=await source.ExpandPageAsync("");
        Assert.False(expanded.HasMore);
        Verify(remote,"expanded",expanded.Items,[98,99,93,94,6501,92,95],expanded.HasMore);
        foreach(var id in new[]{92,93,94,95,98,99,6501})
        {
            var item=Assert.IsType<StoreOption>(await source.GetByIdAsync(id));
            Assert.Equal(expanded.Items.Single(x=>x.Id==id),item);
            Verify(remote,"resolve"+id,[item],[id]);
        }
        Assert.Null(await source.GetByIdAsync(96));
        Verify(remote,"forbidden",[],[]);
        var calls=remote.CommandLog.Count;
        Assert.Null(await source.GetByIdAsync(97));
        Assert.Equal(calls,remote.CommandLog.Count);
        Assert.Equal(11,calls);
    }
}
