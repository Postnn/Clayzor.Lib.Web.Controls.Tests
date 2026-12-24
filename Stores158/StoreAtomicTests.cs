using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Отдельные снимки зафиксированных и незавершённых данных двух отчётов и карточки.</summary>
public sealed class StoreAtomicTests
{
    private sealed class Model : DbConnection
    {
        internal Dictionary<(int Report,int Store),int> Links=new(){[(1,42)]=4,[(1,43)]=6,[(2,42)]=9,[(3,43)]=17};
        internal string? Failure;
        internal string Name="Dock";
        internal int? Agreement=30;
        private ConnectionState _state;
        private Change? _active;
        private sealed class Change(Model owner) : DbTransaction
        {
            internal Dictionary<(int Report,int Store),int> Links=new(owner.Links);
            internal string Name=owner.Name;
            internal int? Agreement=owner.Agreement;
            public override IsolationLevel IsolationLevel=>IsolationLevel.Serializable;
            protected override DbConnection DbConnection=>owner;
            public override void Commit()
            {
                if(owner.Failure=="commit") throw new InvalidOperationException("commit");
                owner.Name=Name;
                owner.Links=Links;
                owner.Agreement=Agreement;
                owner._active=null;
            }
            public override void Rollback()=>owner._active=null;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel level)
        {
            Assert.Equal(IsolationLevel.Serializable,level);
            Assert.Null(_active);
            return _active=new(this);
        }
        protected override DbCommand CreateDbCommand()=>new ScriptedCommand(new(new(),false){Respond=Execute},[]);
        private ScriptEntry Execute(DbCommand cmd)
        {
            var tx=Assert.IsType<Change>(cmd.Transaction);
            Assert.Same(_active,tx);
            var sql=cmd.CommandText;
            int Number(string name)=>(int)cmd.Parameters[name].Value!;
            if(sql==SQLQueries.StoreReferencesAllowed)return Script.Rows(Script.Row(("Root",4)));
            if(sql==SQLQueries.StoreCardRead)
                return Script.Rows(Script.Row(("Id",42),("Name",tx.Name),("Type",21),("Manager",7),("Keeper",8),
                    ("Resource",4),("Storage",3),("Agreement",tx.Agreement??(object)DBNull.Value)));
            if(sql==SQLQueries.StoreReportList)
                return Script.Rows(new[]{1,3}.Select(id=>Script.Row(("Id",id),("Name","R"+id),("Included",tx.Links.ContainsKey((id,42))))).ToArray());
            if(sql==SQLQueries.StoreWrite)
            {
                tx.Name=(string)cmd.Parameters["Склад"].Value!;
                if(cmd.Parameters.Contains("КодДоговора")) tx.Agreement=cmd.Parameters["КодДоговора"].Value as int?;
                return StoreWriteTests.Result(42);
            }
            int report=Number("Report");
            if(sql==SQLQueries.StorePlanRows)
                return Script.Rows(tx.Links.Where(x=>x.Key.Report==report).OrderBy(x=>x.Value).Select(x=>Script.Row(
                    ("Id",x.Key.Store),("Name","S"+x.Key.Store),("Position",x.Value))).ToArray());
            var key=(report,Number("Id"));
            if(sql==SQLQueries.StoreReportRemove)
            {
                Assert.True(tx.Links.Remove(key));
                if(Failure=="remove")throw new InvalidOperationException("remove");
            }
            else if(sql==SQLQueries.StoreReportAppend)
            {
                tx.Links.Add(key,tx.Links.Where(x=>x.Key.Report==report).Max(x=>x.Value)+1);
                if(Failure=="add")throw new InvalidOperationException("add");
            }
            else
            {
                Assert.Equal(SQLQueries.StorePlanMove,sql);
                Assert.Equal(Number("Previous"),tx.Links[key]);
                tx.Links[key]=Number("Position");
                if(Failure=="move")throw new InvalidOperationException("move");
            }
            return Script.NonQuery();
        }
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString {get;set;}="";
        public override string Database=>"fixture";
        public override string DataSource=>"fixture";
        public override string ServerVersion=>"1";
        public override ConnectionState State=>_state;
        public override void Open()=>_state=ConnectionState.Open;
        public override void Close()=>_state=ConnectionState.Closed;
        public override void ChangeDatabase(string name)=>throw new NotSupportedException();
    }

    /// <summary>Снятие договора и границы панели, скрытая связь, отказ между изменениями и конкурирующий редактор.</summary>
    [Theory,InlineData("replace"),InlineData("empty"),InlineData("absent"),InlineData("remove"),InlineData("add"),InlineData("commit")]
    public async Task Card(string mode)
    {
        var model=new Model{Failure=mode};
        var initial=model.Links.ToArray();
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>model);
        var original=StoreWriteTests.Card with{Agreement=30};
        Task<StoreCard> Run()=>StoreWrite.SaveAsync(db,new FixtureAccess(),new Employee{Id=54},original,
            StoreWriteTests.Card with{Name="Edit"},[new(1,"A",true),new(3,"C",false)],mode switch
            {
                "empty"=>[], "absent"=>null,_=>[3]
            },default);
        if(mode is "remove" or "add" or "commit")
        {
            var error=await Record.ExceptionAsync(Run);
            Assert.NotNull(error);
            Assert.Equal(mode=="commit",error is StoreCommitUnknownException);
            Assert.Equal("Dock",model.Name);
            Assert.Equal(30,model.Agreement);
            Assert.Equal(initial,model.Links.ToArray());
            return;
        }
        Assert.Equal("Edit",(await Run()).Name);
        Assert.Null(model.Agreement);
        Assert.Equal(9,model.Links[(2,42)]);
        Assert.Equal(mode=="absent",model.Links.ContainsKey((1,42)));
        if(mode=="replace")Assert.Equal(18,model.Links[(3,42)]);
        else Assert.False(model.Links.ContainsKey((3,42)));
        await Assert.ThrowsAsync<InvalidOperationException>(Run);
    }

    /// <summary>Исключение и перенумерация не касаются второго отчёта. Отказ откатывает обе операции.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task Plan(bool fail)
    {
        var model=new Model{Failure=fail?"move":null};
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>model);
        var plan=new StorePlan(1,[new(42,4,"S42"),new(43,6,"S43")],[42]);
        plan.Exclude();
        Task<StorePlan> Run()=>StorePlanData.SaveAsync(db,new FixtureAccess(),new(){Id=54},plan,default);
        if(fail)await Assert.ThrowsAsync<InvalidOperationException>(Run);
        else await Run();
        Assert.Equal(fail,model.Links.ContainsKey((1,42)));
        Assert.Equal(fail?6:1,model.Links[(1,43)]);
        Assert.Equal(9,model.Links[(2,42)]);
        Assert.Equal("Dock",model.Name);
    }
}
