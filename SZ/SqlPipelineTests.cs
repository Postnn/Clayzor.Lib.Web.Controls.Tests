using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using static Clayzor.Lib.Web.Controls.Tests.DocumentTables;
using Xunit;

namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Рабочий SqlDocumentStore и его адаптеры на изолированном транспорте без подключения к SQL Server.</summary>
public class SqlPipelineTests
{
    private sealed record Item(int Code,decimal Amount,decimal? Tax,DateTime Stamp);
    private sealed class Tx(DbConnection db,IsolationLevel isolation,SqlPipelineTests host):DbTransaction
    {
        internal readonly Dictionary<string,Item> Values=new(host.committed);
        internal DocumentValues Body=host.body;
        private bool done;
        protected override DbConnection DbConnection=>db;
        public override IsolationLevel IsolationLevel=>isolation;
        public override void Commit()
        {
            if(isolation!=IsolationLevel.Serializable)return;
            host.committed=Values;
            host.body=Body;
            done=true;
            host.commits++;
            if(host.failure=="lost")throw new TimeoutException();
        }
        public override void Rollback()
        {
            if(done)throw new InvalidOperationException();
            host.rollbacks++;
        }
    }

    private readonly DocumentDefinition<Domestic> definition=SzDefinitions.DomesticForm();
    private readonly DocumentTypeInfo meta=SzTests.Meta(2294);
    private static readonly DateTime Stamp=new(2026,1,1);
    private Dictionary<string,Item> committed=new()
    {
        ["vat"]=new(1,120,20,Stamp),["budget"]=new(3,120,null,Stamp)
    };
    private DocumentValues body=DocumentValues.Empty;
    private readonly List<string> writes=[];
    private string? failure;
    private int commits,rollbacks;
    private Tx? owner;

    private ScriptEntry Reply(DbCommand command)
    {
        var sql=command.CommandText;
        if(sql==SQLQueries.TableAccess)
            return Sets(Row(("CanSelect",true),("CanBrowse",true),("CanUpdate",true),("CanInsert",true),("CanDelete",true)));
        var tx=Assert.IsType<Tx>(command.Transaction);
        Assert.Same(tx.Connection,command.Connection);
        if(tx.IsolationLevel==IsolationLevel.Serializable)Assert.Same(owner??=tx,tx);
        if(sql==SQLQueries.DocumentMetadata)return Metadata(meta);
        if(sql==SQLQueries.SP_DocumentSigns)return History([],1);
        if(sql==SQLQueries.DocumentRead(true) || sql==SQLQueries.DocumentRead(false))
        {
            Assert.Equal(31,command.Value("Id"));
            return Read(31,2294,new(new(2026,1,1),"","0001","",NumberChoice.Text),tx.Body,[],
                bases:[new(100,63,44,2304,31,1,1,Stamp,101)]);
        }
        if(sql==SQLQueries.SzBasis)
        {
            var id=(int)command.Value("Id")!;
            var kind=id switch {41=>2070,51=>2078,52=>2145,_=>2304};
            var amount=id==51?60m:id==52 && failure=="gross"?130m:id==52?120m:180m;
            return Sets(Row(("Id",id),("Kind",kind),("Manager",2),("Other",1),("Currency",183),("Amount",amount)));
        }
        if(sql==SQLQueries.SzInvoice)
        {
            var sources=Row(("Id",51),("Kind",2078));
            if(failure!="source")sources.Rows.Add(52,2145);
            return Sets(sources);
        }
        if(sql==SQLQueries.SzBreakdown)
        {
            var first=(int)command.Value("Manager")! ==51;
            return Sets(Row(("Id",7),("Amount",first?60m:failure=="gross"?130m:120m),
                ("Fraction",first?10m:failure=="tax"?19m:20m)));
        }
        if(sql==SQLQueries.SzBudget)return Sets(Row(("Id",command.Value("Id"))));
        if(sql.StartsWith("SELECT TOP (60) p.КодЛица",StringComparison.Ordinal) || sql.Contains("КодВалюты Id"))
            return Sets(Row(("Id",command.Value("Id")),("Verified",true)));
        if(sql.Contains("s.КодСклада Id"))return Sets(Row(("Id",3),("Currency",183),("Country",188),("Manager",2)));
        if(sql.Contains("КодСтавкиНДС Id"))return Sets(Row(("Id",command.Value("Id")),("Fraction",.2m)));
        if(sql==SQLQueries.SP_DocumentSave)
        {
            writes.Add("body");
            Assert.Equal(31,command.Value("КодДокумента"));
            tx.Body=DocumentValues.Read(DocumentValues.Names.Select(k=>new KeyValuePair<string,object?>(k,command.Value(k))));
            return new(){AffectedRows=-1};
        }
        foreach(var key in new[]{"vat","budget"})
        {
            bool vat=key=="vat";
            if(sql==SQLQueries.SzRows(vat,"read"))
            {
                Assert.Equal(31,command.Value("owner"));
                var data=Row(("Id",7),("Stamp",Stamp),("Item",1),("Amount",120m),("Tax",20m));
                data.Clear();
                if(tx.Values.TryGetValue(key,out var item))data.Rows.Add(7,item.Stamp,item.Code,item.Amount,item.Tax);
                return Sets(data);
            }
            if(sql==SQLQueries.SzRows(vat,"last"))return new(){Scalar=10};
            if(sql==SQLQueries.SzRows(vat,"insert"))
            {
                Assert.Equal(31,command.Value("Owner"));
                Assert.Equal(11,command.Value("Position"));
                Assert.Equal(IsolationLevel.Serializable,tx.IsolationLevel);
                writes.Add(key);
                tx.Values.Add(key,new((int)command.Value("Item")!,120,vat?20:null,Stamp.AddMinutes(1)));
                return new(){Scalar=7};
            }
            if(sql!=SQLQueries.SzRows(vat,"delete") && sql!=SQLQueries.SzRows(vat,"update"))continue;
            Assert.Equal(IsolationLevel.Serializable,tx.IsolationLevel);
            Assert.Equal(31,command.Value("Owner"));
            Assert.Equal(7,command.Value("Id"));
            Assert.Equal(Stamp,command.Value("Stamp"));
            writes.Add(key);
            if(!vat && failure=="budget")return new(){Scalar=0};
            if(sql.StartsWith("DELETE"))tx.Values.Remove(key);
            else tx.Values[key]=new((int)command.Value("Item")!,120,vat?20:null,Stamp.AddSeconds(1));
            return new(){Scalar=1};
        }
        throw new InvalidOperationException(sql[..Math.Min(40,sql.Length)]);
    }

    /// <summary>Изменения после составления СЗ требуют новой сверки до первой записи.</summary>
    [Theory]
    [InlineData("source")]
    [InlineData("gross")]
    [InlineData("tax")]
    public async Task ChangedInvoice(string change)
    {
        body=definition.Map.Resolve(meta.Fields).Write(AccessTests.Body,DocumentValues.Empty);
        var wire=new ScriptedConnection([],false){Respond=Reply,TransactionFactory=(db,level)=>new Tx(db,level,this)};
        using var docs=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        using var directory=new DbManager("Server=fixture",new FakeSqlErrorHandler(),
            ()=>new ScriptedConnection([],false){Respond=_=>Sets(Row(("Id",101),("Name","Автор")))});
        var store=SzStore.Create(new(docs,directory,directory,directory,new Vacation.VacationFixture()),definition);
        var before=await store.ReadAsync(31,default);
        var session=new DocumentSession<Domestic>(definition,store,before,31,101);
        var data=await BasisImport.AddAsync(before.Content,2294,74,new(){Id=41,Kind=2070},new InvoiceTests.Directory(),default);
        session.Change(data);
        failure=change;
        var result=await session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.False(result.Succeeded);
        Assert.Empty(writes);
        Assert.Equal((0,1),(commits,rollbacks));
        Assert.False(session.Unknown);
        Assert.True(before.SameVersion(await store.ReadAsync(31,default)));
    }

    /// <summary>Одинаковые PK независимы даже при отказе после записи шапки и НДС.</summary>
    [Theory]
    [InlineData("vat")]
    [InlineData("budget")]
    [InlineData("both")]
    [InlineData("lost")]
    [InlineData("insert")]
    public async Task Transaction(string mode)
    {
        body=definition.Map.Resolve(meta.Fields).Write(AccessTests.Body,DocumentValues.Empty);
        var wire=new ScriptedConnection([],false){Respond=Reply,TransactionFactory=(db,level)=>new Tx(db,level,this)};
        using var docs=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        using var directory=new DbManager("Server=fixture",new FakeSqlErrorHandler(),
            ()=>new ScriptedConnection([],false){Respond=_=>Sets(Row(("Id",101),("Name","Автор")))});
        var store=SzStore.Create(new(docs,directory,directory,directory,new Vacation.VacationFixture()),definition);
        if(mode=="insert")committed.Clear();
        var before=await store.ReadAsync(31,default);
        var s=new DocumentSession<Domestic>(definition,store,before,31,101);
        var update=mode is "both" or "lost";
        failure=mode=="both"?"budget":mode=="lost"?"lost":null;
        var sets=s.Input.Sections;
        foreach(var key in new[]{"vat","budget"})
        {
            var set=sets.Get<Allocation>(key);
            if(mode=="insert")
            {
                sets=sets.With(set.Add(new(1,120,key=="vat"?20:null)));
                continue;
            }
            var row=Assert.Single(set.Rows);
            if(update)sets=sets.With(set.Update(row.LocalId,row.Data with {Item=4}));
            else if(mode==key)sets=sets.With(set.Remove(row.LocalId));
        }
        s.Change(s.Input with { Sections=sets,Body=update?s.Input.Body with {Purpose="Новая"}:s.Input.Body });
        var result=await s.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.True(writes.SequenceEqual(update?["body","vat","budget"]:mode=="insert"?["vat","budget"]:[mode]),$"{string.Join(',',writes)} {result.Message} {result.Failure}");
        var fresh=await store.ReadAsync(31,default);
        if(mode=="insert")
        {
            Assert.True(result.Succeeded,result.Message);
            Assert.Equal(1,commits);
            foreach(var k in definition.Sections)
            {
                var row=Assert.Single(fresh.Content.Sections.Get<Allocation>(k).Rows);
                Assert.Equal((31,k,7,Stamp.AddMinutes(1).Ticks),(row.DocumentId,row.Section,row.Id!.Value,row.Version));
                Assert.Equal(sets.Get<Allocation>(k).Rows[0].LocalId,s.Input.Sections.Get<Allocation>(k).Rows[0].LocalId);
            }
        }
        else if(mode=="both")
        {
            Assert.Equal((0,1),(commits,rollbacks));
            Assert.True(before.SameVersion(fresh));
            Assert.False(result.Succeeded);
        }
        else if(mode=="lost")
        {
            Assert.True(s.Unknown);
            Assert.Equal("Новая",fresh.Content.Body.Purpose);
            Assert.False((await s.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
            Assert.Equal((1,3),(commits,writes.Count));
        }
        else
        {
            Assert.True(result.Succeeded,result.Message);
            Assert.Equal(1,commits);
            Assert.Empty(fresh.Content.Sections.Get<Allocation>(mode).Rows);
            var other=mode=="vat"?"budget":"vat";
            Assert.True(before.Content.Sections.Get<Allocation>(other).Matches(fresh.Content.Sections.Get<Allocation>(other)));
        }
    }
}
