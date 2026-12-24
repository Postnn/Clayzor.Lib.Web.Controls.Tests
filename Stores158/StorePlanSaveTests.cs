using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.DALC;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Транзакционные границы плана.</summary>
public sealed class StorePlanSaveTests
{
    /// <summary>При конфликте или подмене изменений нет. Сбой второй команды откатывает первую.</summary>
    [Theory,InlineData("save"),InlineData("rollback"),InlineData("conflict"),InlineData("duplicate"),
        InlineData("foreign"),InlineData("omitted"),InlineData("report"),InlineData("last"),InlineData("large")]
    public async Task Changes(string mode)
    {
        int count=mode=="last"?1:mode=="large"?701:3;
        var rows=Enumerable.Range(1,count).Select(i=>new StorePosition(i,i*2,"D"+i)).ToArray();
        var plan=new StorePlan(mode=="report"?2:1,rows,[1]);
        plan.Exclude();
        plan.Rows.Reverse();
        if(mode=="duplicate")plan.Rows.Add(plan.Rows[0]);
        if(mode=="foreign")plan.Rows[0]=new(88,3,"X");
        if(mode=="omitted")plan.Rows.RemoveAt(0);
        using var remote=new ScriptedConnection(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            Assert.Equal(1,cmd.Parameters["Report"].Value);
            Assert.InRange(cmd.Parameters.Count,1,4);
            if(cmd.CommandText.StartsWith("SELECT"))
                return Script.Rows((mode=="conflict"?rows.Append(new(99,99,"B")):rows).Select(x=>Script.Row(
                    ("Id",x.Id),("Position",x.Position),("Name",x.Name))).ToArray());
            if(mode=="rollback" && cmd.CommandText.StartsWith("UPDATE"))return Script.Error(new InvalidOperationException("test"));
            return Script.NonQuery();
        }};
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        Task<StorePlan> Run()=>StorePlanData.SaveAsync(db,new FixtureAccess(),new(){Id=54},plan,default);
        if(mode is "save" or "last" or "large")
        {
            var result=await Run();
            Assert.Equal(1,remote.CommittedTransactions);
            Assert.Equal(Enumerable.Range(1,count-1),result.Rows.Select(x=>x.Position));
            Assert.False(result.Dirty);
            Assert.Equal(1,remote.ParameterLog[1]["Id"]);
        }
        else
        {
            Assert.NotNull(await Record.ExceptionAsync(Run));
            Assert.Equal(0,remote.CommittedTransactions);
            if(mode=="rollback"){Assert.Equal(3,remote.CommandLog.Count);Assert.Equal(1,remote.RolledBackTransactions);}
            else Assert.DoesNotContain(remote.CommandLog,x=>!x.StartsWith("SELECT"));
        }
    }
}
