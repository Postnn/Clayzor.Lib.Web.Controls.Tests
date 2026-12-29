using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Documents;
using static Clayzor.Lib.Web.Controls.Tests.DocumentTables;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>Управляемый DbConnection. Состояние изолировано транзакцией, обработчики не обращаются к SQL Server.</summary>
internal sealed class WorkOrderTransport : IDisposable
{
    internal sealed record Stored(int Owner,int Id,long Version,int Position,Dictionary<string,object> Values);

    internal sealed class Archive
    {
        internal int Id,Generation;
        internal DocumentHeader? Header;
        internal DocumentValues? Body;
        internal Dictionary<(string,int),Stored> Rows=[];
        internal Archive Copy() => new() { Id=Id,Generation=Generation,Header=Header,Body=Body,Rows=new(Rows) };
    }

    private sealed class Transaction(WorkOrderTransport source,DbConnection connection,IsolationLevel isolation) : DbTransaction
    {
        internal readonly Archive Working=source.Committed.Copy();
        private bool _finished;
        /// <inheritdoc/>
        protected override DbConnection DbConnection=>connection;
        /// <inheritdoc/>
        public override IsolationLevel IsolationLevel=>isolation;
        /// <inheritdoc/>
        public override void Commit()
        {
            if (_finished) throw new InvalidOperationException();
            _finished=true;
            if (isolation!=IsolationLevel.Serializable) return;
            source.Committed=Working;
            source.Commits++;
            if (source.Fault=="commit") throw new TimeoutException("Ответ после commit потерян.");
        }
        /// <inheritdoc/>
        public override void Rollback()
        {
            if (_finished) throw new InvalidOperationException("Результат уже изменился.");
            _finished=true;
            source.Rollbacks++;
            if (source.Fault=="rollback") throw new TimeoutException("Откат не подтверждён.");
        }
    }

    // У HTTP-печати свой DbConnection. Между запросами общим остаётся только принятый снимок.
    internal sealed class Storage
    {
        internal volatile Archive Value=new();
    }

    private readonly Storage _storage;
    internal Archive Committed { get=>_storage.Value; set=>_storage.Value=value; }
    internal readonly DocumentDefinition<WorkOrder> Definition=WorkOrderDefinition.Create();
    internal readonly IDocumentStore<WorkOrder> Store;
    internal readonly List<(string Name,DbConnection Db,DbTransaction Tx)> Trace=[];
    internal readonly List<string> Writes=[];
    internal int Commits,Rollbacks,Rechecks,PostReads;
    internal string? Fault;
    internal Action<int>? BeforeSecond;
    private readonly ScriptedConnection _wire;
    private readonly DbManager _archive,_directory;

    internal WorkOrderTransport(Storage? storage=null)
    {
        _storage=storage??new();
        _wire=new([],false)
        {
            TransactionFactory=(connection,isolation)=>new Transaction(this,connection,isolation),Respond=Respond
        };
        var user=new ScriptedConnection([],false)
        {
            Respond=_=>Sets(Row(("Id",101),("Name","Сотрудник")))
        };
        _directory=new("Server=fixture",new FakeSqlErrorHandler(),()=>user);
        _archive=new("Server=fixture",new FakeSqlErrorHandler(),()=>_wire);
        Store=WorkOrderSqlFactory.Create(new(_archive,_directory,_directory,_directory,new WorkOrderDefinition.ExampleEmployee()),Definition);
    }

    internal async Task<DocumentSession<WorkOrder>> OpenAsync(int id=0) =>
        new(Definition,Store,await Store.ReadAsync(id,default),id,101);

    private ScriptEntry Respond(DbCommand command)
    {
        var name=command.CommandText;
        if (name==SQLQueries.TableAccess) return Grants();
        if (name==SQLQueries.DocumentPresence && (int)command.Value("Id")! ==Committed.Id &&
            (int)command.Value("Type")! ==WorkOrderDefinition.Code && (int)command.Value("Actor")! ==101)
            return Sets(Row(("Editable",1)));
        if (command.Connection!=_wire || command.Transaction is not Transaction tx || tx.Connection!=command.Connection)
            throw new InvalidOperationException("Команда вне выделенного подключения.");
        var state=tx.Working;
        if (tx.IsolationLevel==IsolationLevel.Serializable)
            Trace.Add((name,_wire,tx));
        if (name==SQLQueries.DocumentMetadata)
        {
            if (tx.IsolationLevel==IsolationLevel.Serializable && Writes.Count==0) Rechecks++;
            return Metadata(WorkOrderDefinition.Metadata);
        }
        if (name==SQLQueries.SP_DocumentSimilar)
        {
            var empty=Row(("КодДокумента",0));
            empty.Clear();
            return Sets(empty);
        }
        if (name==SQLQueries.SP_DocumentSigns) return History([],1);
        if (name==SQLQueries.DocumentRead(true) || name==SQLQueries.DocumentRead(false))
        {
            if ((int)command.Value("Id")! !=state.Id || state.Header==null) throw new DocumentConflictException();
            if (tx.IsolationLevel==IsolationLevel.Serializable && Writes.Count>0) PostReads++;
            return Read(state.Id,WorkOrderDefinition.Code,state.Header,state.Body,[],state.Generation);
        }

        if (name==SQLQueries.SP_DocumentSave)
        {
            if (tx.IsolationLevel!=IsolationLevel.Serializable || (int)command.Value("КодТипаДокумента")! !=WorkOrderDefinition.Code)
                throw new DocumentConflictException();
            Writes.Add("header");
            var key=command.Parameters.Cast<DbParameter>().Single(p=>p.ParameterName=="КодДокумента");
            if (state.Header!=null && (int)key.Value! !=state.Id) throw new DocumentConflictException();
            state.Id=31;
            state.Generation++;
            state.Header=new(DateOnly.FromDateTime((DateTime)command.Value("ДатаДокумента")!),
                (string)command.Value("НазваниеДокумента")!,"А-31",(string)command.Value("Описание")!,NumberChoice.Text);
            state.Body=DocumentValues.Read(DocumentValues.Names.Select(n=>new KeyValuePair<string,object?>(n,command.Value(n))));
            return new() { AffectedRows=-1,SetNonQueryOutputs=_=>key.Value=state.Id };
        }

        var parts=name.Split('.');
        if(parts.Length!=2 || parts[0] is not ("assignments" or "services"))
            throw new InvalidOperationException("Непредусмотренная команда тестового транспорта.");
        var section=parts[0];
        if (parts[1]=="Read")
        {
            var parent=(int)command.Value("id")!;
            if ((int)command.Value("actor")! !=101) throw new DocumentConflictException();
            var items=state.Rows.Where(x=>x.Key.Item1==section && x.Value.Owner==parent)
                .Select(x=>x.Value).OrderBy(x=>x.Position);
            var result=Row(("Owner",0),("Id",0),("Version",0L));
            if (section=="assignments")
            {
                result.Columns.Add("RoleId",typeof(int));
                result.Columns.Add("PersonId",typeof(int));
            }
            else
            {
                result.Columns.Add("ServiceId",typeof(int));
                foreach(var field in new[]{"Quantity","UnitPrice","Discount"}) result.Columns.Add(field,typeof(decimal));
            }
            result.Clear();
            foreach(var value in items)
            {
                var row=result.NewRow();
                row["Owner"]=value.Owner;
                row["Id"]=value.Id;
                row["Version"]=value.Version+(Fault=="stale" && section=="services"?1:0);
                foreach(var pair in value.Values) row[pair.Key]=pair.Value;
                result.Rows.Add(row);
            }
            return Sets(result);
        }

        if (tx.IsolationLevel!=IsolationLevel.Serializable || state.Id<=0 || (int)command.Value("Owner")! !=state.Id ||
            (int)command.Value("Actor")! !=101) throw new DocumentConflictException();
        Writes.Add(name);
        if (section=="services")
        {
            BeforeSecond?.Invoke(state.Rows.Count);
            if (Fault is "second" or "rollback") throw new InvalidOperationException("Отказ второй секции.");
        }
        var original=command.Value("Id") as int?;
        var pk=original??state.Rows.Keys.Where(k=>k.Item1==section).Select(k=>k.Item2).DefaultIfEmpty(6).Max()+1;
        var index=(section,pk);
        state.Rows.TryGetValue(index,out var before);
        if ((parts[1]=="Insert")!=(before==null) || before?.Version!=(command.Value("Version") as long?))
            throw new DocumentConflictException();
        var version=(before?.Version??9)+1;
        var delete=parts[1]=="Delete";
        if (delete)
        {
            if (Fault!="delete") state.Rows.Remove(index);
        }
        else
        {
            var data=command.Parameters.Cast<DbParameter>()
                .Where(x=>x.ParameterName is "RoleId" or "PersonId" or "ServiceId" or "Quantity" or "UnitPrice" or "Discount")
                .ToDictionary(x=>x.ParameterName,x=>x.Value!);
            state.Rows[index]=new(state.Id,pk,version,command.Value("Position") as int? ?? 0,data);
        }
        if (Fault=="missing") { var empty=Row(("Owner",0),("Id",0),("Version",0L),("Deleted",false)); empty.Clear(); return Sets(empty); }
        return Sets(Row(("Owner",Fault=="wrong-owner"?92:state.Id),("Id",Fault=="wrong-key"?17:pk),
            ("Version",version),("Deleted",delete)));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _archive.Dispose();
        _directory.Dispose();
    }
}
