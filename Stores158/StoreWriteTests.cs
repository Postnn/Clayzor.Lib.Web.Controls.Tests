using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;

namespace Clayzor.Lib.Web.Controls.Tests;

internal sealed class FixtureAccess : IStoreWriteAccess
{
    internal bool Deny;
    public Task<int> ValidateCardAsync(DbTransaction tx,Employee actor,StoreCard card,CancellationToken token)
    {
        Assert.Equal(IsolationLevel.Serializable,tx.IsolationLevel);
        if(Deny || actor.Id!=54 || card.Manager!=7 || card.Keeper!=8 || card.Resource!=4) throw new UnauthorizedAccessException();
        return Task.FromResult(4);
    }
    public Task RequireCompleteReportAsync(DbTransaction tx,Employee actor,int report,CancellationToken token)
    {
        if(Deny || actor.Id!=54 || report!=1) throw new UnauthorizedAccessException();
        return Task.CompletedTask;
    }
}

/// <summary>Транзакция карточки через DbManager на изолированном соединении.</summary>
public sealed class StoreWriteTests
{
    internal static readonly StoreCard Card=new(){Id=42,Name="Dock",Type=21,Manager=7,Keeper=8,Resource=4,Storage=3};
    internal static ScriptEntry Row(int id=42)=>Script.Rows(Script.Row(("Id",id),("Name","Dock"),("Type",21),("Manager",7),
        ("Keeper",8),("Resource",4),("Storage",3)));
    internal static ScriptEntry Result(int id)=>new(){SetNonQueryOutputs=args=>
    {
        Assert.Equal(ParameterDirection.ReturnValue,args["RETURN_VALUE"].Direction);
        args["RETURN_VALUE"].Value=id;
    }};

    /// <summary>Отказ и потеря подтверждения не дают частичного успеха.</summary>
    [Theory,InlineData("success"),InlineData("role"),InlineData("conflict"),InlineData("missing"),
        InlineData("sp"),InlineData("delete"),InlineData("add"),InlineData("read"),InlineData("mismatch"),InlineData("commit")]
    public async Task Transaction(string phase)
    {
        var fail=Script.Error(new InvalidOperationException("fixture"));
        var reports=Script.Rows(Script.Row(("Id",1),("Name","A"),("Included",true)),Script.Row(("Id",3),("Name","C"),("Included",false)));
        using var remote=new ScriptedConnection(new([Script.Rows(Script.Row(("Root",4))),phase=="conflict"?Row(99):Row(),phase=="missing"?Script.Rows():reports,
            Result(phase=="sp"?0:42),phase=="delete"?fail:Script.NonQuery(),phase=="add"?fail:Script.NonQuery(),phase=="read"?fail:phase=="mismatch"?Script.Rows(Script.Row(("Id",42),("Name","Other"))):Row()]),false)
            {AllowTransactions=true,CommitFailure=phase=="commit"?new InvalidOperationException():null};
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        Task<StoreCard> Run()=>StoreWrite.SaveAsync(db,new FixtureAccess{Deny=phase=="role"},new(){Id=54},Card,Card,
            [new(1,"A",true),new(3,"C",false)],[3],default);
        if(phase=="success")
        {
            Assert.Equal(Card,await Run());
            Assert.Equal(1,remote.CommittedTransactions);
            Assert.Equal(1,remote.ParameterLog[4]["Report"]);
            Assert.Equal(3,remote.ParameterLog[5]["Report"]);
            Assert.Contains("MAX(Порядок)",remote.CommandLog[5]);
            Assert.Contains("КодДоговора",remote.ParameterLog[3].Keys);
            Assert.Equal(DBNull.Value,remote.ParameterLog[3]["По"]);
        }
        else
        {
            var error=await Record.ExceptionAsync(Run);
            Assert.NotNull(error);
            Assert.Equal(phase switch{"role"=>0,"conflict"=>2,"missing"=>3,"sp"=>4,"delete"=>5,"add"=>6,_=>7},remote.CommandLog.Count);
            Assert.Equal(phase=="commit",error is StoreCommitUnknownException);
            Assert.Equal(0,remote.CommittedTransactions);
            Assert.Equal(phase=="commit"?0:1,remote.RolledBackTransactions);
        }
    }
}
