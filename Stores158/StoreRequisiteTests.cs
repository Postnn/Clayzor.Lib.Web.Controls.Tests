using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.WebUtilities;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверка фактических команд и полученного URL без SSRS.</summary>
public sealed class StoreRequisiteTests
{
    private static ScriptEntry Accounts()=>Script.Rows(new[]{(1,183,7),(8,183,7),(2,90,7),(3,90,7),
        (4,90,7),(1,90,7),(8,91,7),(2,92,8),(2,93,7)}.Select((x,i)=>Script.Row(("Id",i+1),("Kind",x.Item1),
        ("Currency",x.Item2),("Manager",x.Item3),("Bank",i==8?0:3),("Ru","Банк"),("En","Bank"),("Bic","123"),("Swift","SW"))).ToArray());

    /// <summary>Нет лица — ни одного чтения реквизитов банка.</summary>
    [Fact]
    public async Task Denied()
    {
        using var remote=new ScriptedConnection(new([Script.Rows()]),false);
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>StoreRequisites.ReadAsync(db,new(){Id=54},7,new(2028,2,29),default));
        Assert.Single(remote.CommandLog);
    }

    /// <summary>Ровно один вид, язык сохраняет ID. Снятие доступа и пустой URI запрещают печать.</summary>
    [Theory,InlineData(0),InlineData(1),InlineData(8),InlineData(2)]
    public async Task Print(int kind)
    {
        using var remote=new ScriptedConnection(new([Script.Rows(Script.Row(("Id",7),("Ru","Лицо"),("En","Name"))),
            Accounts(),Script.Rows(Script.Row(("Id",51),("Name","Sign")))]),false);
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        var data=await StoreRequisites.ReadAsync(db,new(){Id=54},7,new(2028,2,29),default);
        Assert.Equal([1,2,3,4],data.Accounts.Select(x=>x.Id));
        Assert.Contains("fn_ДействующиеЛица",remote.CommandLog[1]);
        Assert.Contains("КодЛицаРодителя=@Person",remote.CommandLog[2]);
        Assert.Contains("COUNT(*)=1",remote.CommandLog[2]);
        Assert.Contains("l.До>@Day",remote.CommandLog[2]);
        var form=new StorePrint(data);
        const string root="https://reports.invalid/ReportServer";
        var now=new DateTime(2028,2,29,13,14,15);
        Assert.Throws<FormatException>(()=>form.Url(data,root,now));
        form.Toggle("isName",true);
        Assert.Single(form.Currencies);
        form.Choose(1);form.Choose(8);form.Choose(kind);
        if(kind==2)
        {
            Assert.Null(form.Account);
            Assert.Throws<FormatException>(()=>form.Url(data,root,now));
            form.Select(3);
            Assert.Equal(90,form.Currency);
            form.ChangeCurrency(null);
            Assert.Null(form.Account);
            Assert.Throws<FormatException>(()=>form.Url(data,root,now));
            form.Select(4);
        }
        var id=form.Account;
        form.English=true;
        Assert.Equal("Name",form.Text("isName"));
        Assert.Equal(id,form.Account);
        if(kind!=0)
        {
            var account=Assert.Single(form.Candidates,x=>x.Id==id);
            Assert.Contains("Банк",account.Preview(false));
            Assert.Contains("SW",account.Preview(true));
            Assert.DoesNotContain("123",account.Preview(true));
            Assert.Throws<FormatException>(()=>form.Url(data with{Accounts=[]},root,now));
        }
        var uri=new Uri(form.Url(data,root,now));
        Assert.StartsWith("?/Persons/PersonRequisites&",uri.Query);
        var args=QueryHelpers.ParseQuery(uri.Query);
        Assert.Equal("131415",args["DT"]);
        Assert.Equal("en",args["lang"]);
        Assert.Equal("1",args["isName"]);
        Assert.False(args.ContainsKey("sign1"));
        Assert.Equal(kind!=0,args.ContainsKey("isRS"));
        if(kind!=0)
        {
            Assert.Equal(kind==2?"0":"1",args["isRS"]);
            Assert.Equal(id.ToString(),args["storeVal"]);
        }
        form.Signature(true);
        Assert.Contains("&sign1=51",form.Url(data,root,now));
        Assert.Throws<FormatException>(()=>form.Url(data with{Signers=[]},root,now));
        Assert.Throws<FormatException>(()=>form.Url(data,null,now));
        form.Clear();
        Assert.Null(form.Account);
        Assert.Null(form.Signer);
        Assert.Null(form.Currency);
        Assert.Throws<FormatException>(()=>form.Url(data,root,now));
    }
}
