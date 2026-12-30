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
    private bool passport;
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
                bases:passport?[new(100,63,44,2304,31,1,1,Stamp,101),new(101,676,59,2166,31,2,1,Stamp,101)]
                    :[new(100,63,44,2304,31,1,1,Stamp,101)]);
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
        if(sql==SQLQueries.SzPassports)
        {
            Assert.Equal(44,command.Value("Manager"));
            Assert.Equal(59,command.Value("Id"));
            var result=Row(("Id",59),("Kind",2166));
            if(failure=="revoked-passport")result.Clear();
            return Sets(result);
        }
        if(sql==SQLQueries.SzBudget)
        {
            var result=Row(("Id",command.Value("Id")));
            if(failure=="budget-root")result.Clear();
            return Sets(result);
        }
        if(sql.StartsWith("SELECT TOP (60) p.КодЛица",StringComparison.Ordinal) || sql.Contains("КодВалюты Id"))
        {
            var id=(int)command.Value("Id")!;
            if(failure=="outside-government" && id==2 && Equals(command.Value("Government"),true))
            {
                var empty=Row(("Id",id),("Verified",true));
                empty.Clear();
                return Sets(empty);
            }
            return Sets(Row(("Id",id),("Verified",failure!=$"unverified-{id}")));
        }
        if(sql.Contains("s.КодСклада Id"))return Sets(Row(("Id",3),("Currency",183),("Country",188),("Manager",2),("Bank",12)));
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
                if(key=="budget" && failure=="partial")throw new TimeoutException("Недоступен бюджет.");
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

    /// <summary>Утрата права или неполный набор на границе записи не допускают даже изменения шапки.</summary>
    [Theory]
    [InlineData("unverified-1")]
    [InlineData("unverified-2")]
    [InlineData("revoked-passport")]
    [InlineData("budget-root")]
    [InlineData("partial")]
    public async Task RecheckSaved(string fault)
    {
        passport=fault=="revoked-passport";
        body=definition.Map.Resolve(meta.Fields).Write(AccessTests.Body,DocumentValues.Empty);
        var wire=new ScriptedConnection([],false){Respond=Reply,TransactionFactory=(db,level)=>new Tx(db,level,this)};
        using var docs=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        using var directory=new DbManager("Server=fixture",new FakeSqlErrorHandler(),
            ()=>new ScriptedConnection([],false){Respond=_=>Sets(Row(("Id",101),("Name","Автор")))});
        var store=SzStore.Create(new(docs,directory,directory,directory,new Vacation.VacationFixture()),definition);
        var before=await store.ReadAsync(31,default);
        var session=new DocumentSession<Domestic>(definition,store,before,31,101);
        session.Change(session.Input with {Body=session.Input.Body with {Purpose="Изменённый текст"}});
        failure=fault;
        var result=await session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.False(result.Succeeded);
        Assert.Empty(writes);
        Assert.Equal(0,commits);
        Assert.Equal("Изменённый текст",session.Input.Body.Purpose);
        failure=null;
        Assert.True(before.SameVersion(await store.ReadAsync(31,default)));
    }

    /// <summary>Архивный номер сохраняется без роли. Изменение и очистка требуют действующего допуска.</summary>
    [Fact]
    public async Task RequestWriteAccess()
    {
        var input=new Domestic {Payer=1,Recipient=2,Account=3,Amount=120,Currency=183,Request=21,Due=new(2026,1,2)};
        var snapshot=SzTests.Store(definition).Seed(31,input);
        using var wire=new ScriptedConnection([],false){Respond=Reply,TransactionFactory=(db,level)=>new Tx(db,level,this)};
        wire.Open();
        using var tx=wire.BeginTransaction(IsolationLevel.Serializable);
        Task Verify(int? request)=>SzStore.VerifyAsync(wire,tx,snapshot,
            snapshot.Content with {Body=input with {Request=request,Purpose="Правка текста"}},default);
        await Verify(21);
        await Assert.ThrowsAsync<DocumentRuleException>(()=>Verify(null));
        await Assert.ThrowsAsync<DocumentRuleException>(()=>Verify(22));
        await Assert.ThrowsAsync<DocumentRuleException>(()=>Verify(0));
        Assert.Empty(writes);
    }

    /// <summary>Совпадение распорядителя и валюты не разрешает незаметно заменить банк ЕНП.</summary>
    [Fact]
    public async Task SinglePaymentBank()
    {
        var single=new SinglePayment(2020,2,3,"999 0 00 00000 00 0000 010","Тест"){RecipientBankId=12};
        var d=SzDefinitions.TaxPaymentForm(single);
        var input=new TaxPayment {TaxKind=1,Recipient=2,Account=3,Payer=1,Currency=183,Amount=120,Due=new(2026,1,2),
            Kbk=single.Kbk,Purpose=single.Purpose,Oktmo="00000001"};
        var snapshot=SzTests.Store(d).Seed(31,input);
        var data=snapshot.Content with {Body=input with {TaxKind=100,Oktmo=""}};
        using var wire=new ScriptedConnection([],false){Respond=Reply,TransactionFactory=(db,level)=>new Tx(db,level,this)};
        wire.Open();
        using var tx=wire.BeginTransaction(IsolationLevel.Serializable);
        failure="outside-government";
        await Assert.ThrowsAsync<DocumentRuleException>(()=>SzStore.VerifyAsync(wire,tx,snapshot,snapshot.Content,default,single:single));
        await SzStore.VerifyAsync(wire,tx,snapshot,data,default,single:single);
        await Assert.ThrowsAsync<DocumentRuleException>(()=>
            SzStore.VerifyAsync(wire,tx,snapshot,data,default,single:single with {RecipientBankId=14}));
        Assert.Empty(writes);
    }

    /// <summary>Поиск должен доходить до источника до ограничения видимых строк списка.</summary>
    [Theory]
    [InlineData("currency","USD","КодКлассификатораБукв")]
    [InlineData("vat","20","СтавкаНДС")]
    public async Task DirectoryText(string source,string term,string column)
    {
        var wire=new ScriptedConnection([],false)
        {
            Respond=command=>
            {
                Assert.Contains(column+" LIKE @Search",command.CommandText);
                Assert.Equal("%"+term+"%",command.Value("Search"));
                return Sets(Row(("Id",184),("Title",term)));
            }
        };
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        var directory=new SzDirectory(new(db,db,db,db,new Vacation.VacationFixture()));
        var found=await directory.Find(new(source,new(2026,1,1))," "+term+" ",null,default);
        Assert.Equal(term,Assert.Single(found).Title);
        Assert.Single(wire.CommandLog);
    }

    /// <summary>Стороны и распорядители двух счетов независимо перепроверяются на сервере перед записью.</summary>
    [Theory]
    [InlineData("matched")]
    [InlineData("wrong-recipient")]
    [InlineData("wrong-bank")]
    [InlineData("wrong-currency")]
    [InlineData("foreign-correspondent")]
    [InlineData("expired")]
    [InlineData("no-owner")]
    public async Task Chain(string situation)
    {
        var d=SzDefinitions.CorrespondentForm();
        var input=new Correspondent {Payer=1,Recipient=2,Account=3,CorrespondentAccount=4,
            Amount=120,Currency=183,Purpose="Проверка цепочки",Due=new(2026,1,2)};
        var snapshot=SzTests.Store(d).Seed(31,input);
        var visited=new List<int>();
        ScriptEntry Answer(DbCommand command)
        {
            var id=(int)command.Value("Id")!;
            if(!command.CommandText.Contains("s.КодСклада Id"))
                return Sets(Row(("Id",id),("Verified",true),("Inn","101")));
            visited.Add(id);
            Assert.Equal(183,command.Value("Currency"));
            Assert.Equal(new DateTime(2026,1,2),command.Value("Date"));
            if(id==3)
            {
                Assert.Equal(2,command.Value("Manager"));
                Assert.Equal(-1,command.Value("BankArea"));
                return Sets(Row(("Id",3),("Currency",183),("Country",185),("Bank",situation=="no-owner"?0:12),
                    ("Manager",situation=="wrong-recipient"?8:2)));
            }
            Assert.Equal(4,id);
            Assert.Equal(1,command.Value("BankArea"));
            Assert.True((bool)command.Value("Intermediary")!);
            var result=Row(("Id",4),("Currency",situation=="wrong-currency"?184:183),
                ("Country",situation=="foreign-correspondent"?185:188),("Bank",13),
                ("Manager",situation=="wrong-bank"?8:12),("Bic","009"),("Inn","103"));
            if(situation=="expired")result.Clear();
            if(situation!="no-owner")Assert.Equal(12,command.Value("Manager"));
            return Sets(result);
        }
        using var wire=new ScriptedConnection([],false){Respond=Answer,AllowTransactions=true};
        wire.Open();
        using var tx=wire.BeginTransaction(IsolationLevel.Serializable);
        Task Verify()=>SzStore.VerifyAsync(wire,tx,snapshot,snapshot.Content,default);
        if(situation=="matched")await Verify();
        else await Assert.ThrowsAsync<DocumentRuleException>(Verify);
        Assert.Equal(situation is "wrong-recipient" or "no-owner"?new[]{3}:new[]{3,4},visited);
        Assert.Equal(0,wire.CommittedTransactions);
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
