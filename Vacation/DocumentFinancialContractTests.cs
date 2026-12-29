using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using static Clayzor.Lib.Web.Controls.Tests.DocumentTables;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Одинаковый контрпример для двух ревизий SQL-адаптера без дополнительного договора видимости.</summary>
public sealed class DocumentFinancialContractTests
{
    /// <summary>Защищённое снятие недоступно, если выборка из фильтруемого представления просто вернула ноль строк.</summary>
    [Fact]
    public async Task EmptyViewIsNotEvidence()
    {
        var f=new VacationFixture();
        var wire=new ScriptedConnection([],false)
        {
            AllowTransactions=true,
            Respond=cmd=>
            {
                var query=cmd.CommandText;
                if (query==SQLQueries.TableAccess) return Grants();
                if (query==SQLQueries.DocumentMetadata) return Metadata(VacationFixture.Contract);
                if (query==SQLQueries.DocumentRead(false)) return Read(31,2353,new(new(2027,2,1),"","А-31","Тест",NumberChoice.Text),
                    VacationFixture.Definition.Map.Resolve(VacationFixture.Contract.Fields).Write(VacationFixture.Example,DocumentValues.Empty),
                    [new(9,31,null,101,101,new DateTime(2027,2,1),SignatureKind.Final)]);
                if (query==SQLQueries.SP_DocumentSigns) return History(
                    [new(new(9,31,null,101,101,new DateTime(2027,2,1),SignatureKind.Final),"Завершено","Автор","Автор",true)],1);
                if (query==SQLQueries.DocumentFinances)
                {
                    var table=new DataTable();
                    table.Columns.Add("Id",typeof(int));
                    return Sets(table);
                }
                throw new InvalidOperationException("Не предусмотрено.");
            }
        };
        using var users=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>new ScriptedConnection([],false)
            { Respond=_=>Sets(Row(("Id",101),("Name","Проверенный сотрудник"))) });
        using var docs=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        var adapter=new SqlDocumentStore<VacationBody>(new(docs,users,users,users,f),VacationFixture.Definition);
        var source=await adapter.ReadAsync(31,default);
        Assert.True(source.Signs.Finished);
        var effect=await adapter.ReadEffectAsync(source,default);
        Assert.Empty(effect.Transactions);
        Assert.False(effect.Complete);
        Assert.False(effect.Safe);
        Assert.DoesNotContain(SQLQueries.DocumentRevoke,wire.CommandLog);
    }
}
