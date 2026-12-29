using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Проверяет настоящий Dapper-адаптер с несколькими наборами, служебными событиями и выходным параметром.</summary>
public sealed class DocumentReadTests
{
    private static DataTable Table(params (string Name,object? Value)[] row)
    {
        DataTable table=new();
        foreach (var column in row) table.Columns.Add(column.Name,column.Value?.GetType()??typeof(int));
        table.Rows.Add(row.Select(x=>x.Value??DBNull.Value).ToArray());
        return table;
    }

    private static ScriptEntry Sets(params DataTable[] tables) => new() { ReaderFactory=()=>new DataTableReader(tables) };

    private static ScriptEntry Metadata()
    {
        var table=Table(("Code",2353),("Title","Заявление"),("NumberMode",2),("NumberAlgorithm",20),
            ("AutoDate",true),("CanWrite",true),("CanNumber",false),("CanCompare",true),
            ("Today",new DateTime(2027,2,1)));
        var fields=new DataTable();
        fields.Columns.Add("Id",typeof(int));
        fields.Columns.Add("DocumentType",typeof(int));
        fields.Columns.Add("Column",typeof(string));
        fields.Columns.Add("Kind",typeof(int));
        fields.Columns.Add("Scale",typeof(int));
        fields.Columns.Add("Required",typeof(bool));
        foreach (var f in VacationFixture.Contract.Fields) fields.Rows.Add(f.Id,2353,f.Column,f.Kind,-1,f.Required);
        return Sets(table,fields);
    }

    private static ScriptEntry Snapshot(bool data,bool complete,int header,int body)
    {
        var head=Table(("Id",31),("Type",2353),("ChangedBy",101),("ChangedAt",new DateTime(2027,1,1).AddMinutes(header)),
            ("Date",new DateTime(2027,1,1)),("Description","Сохранено"),("Number","0001"),("Name",""));
        var values=VacationFixture.Definition.Map.Resolve(VacationFixture.Contract.Fields).Write(
            VacationFixture.Example,DocumentValues.Empty);
        var cols=DocumentValues.Names.Select(x=>(x,values[x])).ToList();
        cols.Add(("BodyVersion",new DateTime(2027,1,1).AddMinutes(body)));
        var payload=Table(cols.ToArray());
        if (!data) payload.Clear();
        var empty=Table(("Id",1));
        empty.Clear();
        var links=Table(("Id",1),("FieldId",1),("BasisId",7),("BasisType",10),("ChildId",31),
            ("BasisOrder",2),("ChildOrder",3),("ChangedAt",new DateTime(2027,1,1)),("ChangedBy",101));
        links.Clear();
        var facts=Table(("Id",1),("DocumentId",31),("ImageId",null),("Actor",101),("EmployeeFor",101),
            ("AtUtc",new DateTime(2027,1,1)),("Kind",(byte)1));
        facts.Clear();
        return complete ? Sets(head,payload,empty,links,empty.Copy(),facts) : Sets(head);
    }

    private static ScriptEntry Signatures(short? output,bool error) => new()
    {
        Exception=error?new TimeoutException("Чтение подписей прервано."):null,
        ReaderFactory=()=>
        {
            var empty=Table(("КодПодписиДокумента",0));
            empty.Clear();
            return empty.CreateDataReader();
        },
        SetReaderOutputs=p=>p.Cast<DbParameter>().Single(x=>x.ParameterName=="МожноПодписать").Value=(object?)output??DBNull.Value
    };

    /// <summary>Проверка последовательных открытий настоящим SqlDocumentStore без записей в рабочий архив.</summary>
    [Fact]
    public async Task RequiredSetsNoLeakAndReadBudget()
    {
        var source=new VacationFixture();
        var user=new ScriptedConnection([],false)
        {
            Respond=_=>Sets(Table(("Id",101),("Name","Сотрудник")))
        };
        var take=0;
        var wire=new ScriptedConnection([],false)
        {
            AllowTransactions=true,
            Respond=cmd=>
            {
                if (cmd.CommandText==SQLQueries.TableAccess)
                    return Sets(Table(("CanSelect",true),("CanInsert",true),("CanDelete",true),("CanBrowse",true)));
                if (cmd.CommandText==SQLQueries.DocumentMetadata) return Metadata();
                if (cmd.CommandText==SQLQueries.DocumentRead(false))
                {
                    take++;
                    return Snapshot(take!=4,take!=5,take==2?1:0,take==3?1:0);
                }
                if (cmd.CommandText==SQLQueries.SP_DocumentSimilar)
                    return Sets(Table(("КодДокумента",31),("КодТипаДокумента",2353),("Права",1),("ЕстьДанные",0)));
                if (cmd.CommandText.StartsWith(SQLQueries.DocumentSimilarVisible.Split("@Ids")[0],StringComparison.Ordinal))
                    return Sets(Table(("Id",31),("Date",new DateTime(2027,1,1)),("ChangedAt",new DateTime(2027,1,1)),("CanAttach",true)));
                if (cmd.CommandText==SQLQueries.SP_DocumentSigns) return Signatures(1,take==6);
                throw new InvalidOperationException("Неожиданный запрос.");
            }
        };
        using var users=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>user);
        using var docs=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        var adapter=new SqlDocumentStore<VacationBody>(new(docs,users,users,users,source),VacationFixture.Definition);
        var first=await adapter.ReadAsync(31,default);
        Assert.True(first.HasForm);
        Assert.Equal(VacationFixture.Example,first.Content.Body);
        Assert.Equal((short)1,first.Signs.Output);
        Assert.Empty(first.Signs.History);
        Assert.True(first.Signs.Allows(SignatureKind.Final));
        Assert.False(first.SameVersion(await adapter.ReadAsync(31,default)));
        Assert.False(first.SameVersion(await adapter.ReadAsync(31,default)));
        var noForm=await adapter.ReadAsync(31,default);
        Assert.False(noForm.HasForm);
        Assert.True(noForm.CanAttach);
        Assert.Equal(new VacationBody(),noForm.Content.Body);
        Assert.Equal(4,wire.CommittedTransactions);
        Assert.Equal(18,wire.CommandLog.Count);
        Assert.Single(wire.CommandLog,x=>x==SQLQueries.SP_DocumentSimilar);
        Assert.Equal(4,user.CommandLog.Count);
        Assert.Equal(4,wire.CommandLog.Count(x=>x==SQLQueries.SP_DocumentSigns));
        await Assert.ThrowsAnyAsync<Exception>(()=>adapter.ReadAsync(31,default));
        await Assert.ThrowsAnyAsync<Exception>(()=>adapter.ReadAsync(31,default));
        Assert.Equal(6,take);
        Assert.Equal(4,wire.CommittedTransactions);
        Assert.DoesNotContain(SQLQueries.SP_DocumentSave,wire.CommandLog);
    }
}
