using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using static Clayzor.Lib.Web.Controls.Tests.DocumentTables;

namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Отказ до удаления и откат при неподтверждённом результате в общей транзакции ЭФ.</summary>
public class ArchiveTests
{
    /// <summary>Ни один отрицательный результат, в том числе запоздавший, не даёт разрешения на каскад.</summary>
    [Theory]
    [InlineData("off")]
    [InlineData("no-image")]
    [InlineData("protected")]
    [InlineData("no-grant")]
    [InlineData("no-raw")]
    [InlineData("hidden-finance")]
    [InlineData("schema")]
    [InlineData("dependent")]
    [InlineData("late")]
    [InlineData("lost-image")]
    [InlineData("lost-actor")]
    [InlineData("changed-header")]
    [InlineData("postcondition")]
    [InlineData("ok")]
    public async Task Removal(string fault)
    {
        var definition=SzDefinitions.TaxPaymentForm();
        var meta=SzTests.Meta(2328);
        var values=definition.Map.Resolve(meta.Fields).Write(new TaxPayment{TaxKind=1,Kbk="111",Payer=1,
            Recipient=2,Account=3,Purpose="Тест",Currency=183,Amount=100,Status=1,Due=new(2027,2,2)},DocumentValues.Empty);
        int deletes=0,proofs=0;
        ScriptEntry Answer(DbCommand command)
        {
            var sql=command.CommandText;
            if(sql==SQLQueries.TableAccess)
                return fault=="no-raw" && Equals(command.Value("TableName"),"dbo.Транзакции")
                    ? Sets(Row(("CanSelect",false))) : Grants();
            if(sql==SQLQueries.DocumentMetadata)return Metadata(meta,remove:fault!="no-grant");
            if(sql==SQLQueries.DocumentRead(true) || sql==SQLQueries.DocumentRead(false))
            {
                var name=deletes==1 && fault=="changed-header"?"Изменённая":"Тестовая";
                return Read(31,2328,new(new(2027,2,1),"","А-31",name,NumberChoice.Text),
                    deletes==0?values:null,[],images:fault=="no-image"?[]:
                        fault=="lost-image" && deletes==1?[2]:[1],isProtected:fault=="protected",
                    associations:deletes==0?[(11,0),(12,1),(12,2)]:fault=="lost-actor"?[(11,0)]:[(11,0),(12,0)]);
            }
            if(sql==SQLQueries.SP_DocumentSigns)return History([],1);
            if(sql==SQLQueries.SzNoTransactions)
            {
                Assert.Equal(31,command.Value("Id"));
                Assert.Equal(2328,command.Value("Type"));
                Assert.Equal(101,command.Value("Actor"));
                return Sets(Row(("Allowed",fault=="hidden-finance"?0:1)));
            }
            if(sql==SQLQueries.SzArchiveAccess)return Sets(Row(("Allowed",fault=="schema"?0:1)));
            if(sql.Contains("КодИзображенияДокумента NOT IN",StringComparison.Ordinal))
            {
                proofs++;
                Assert.Equal(1,command.Value("Images1"));
                Assert.Equal(deletes==0,command.Value("Stamp")!=null);
                var writing=command.Transaction!.IsolationLevel==IsolationLevel.Serializable;
                var denied=fault=="dependent" || fault=="late" && writing || fault=="postcondition" && deletes!=0;
                return Sets(Row(("Allowed",denied?0:1)));
            }
            if(sql==SQLQueries.DeleteElectronicForm)
            {
                Assert.Equal(IsolationLevel.Serializable,command.Transaction!.IsolationLevel);
                Assert.Equal(31,command.Value("Id"));
                Assert.Equal(2328,command.Value("Type"));
                Assert.True(proofs>=2);
                deletes++;
                return new(){AffectedRows=-1};
            }
            if(sql==SQLQueries.SP_DocumentSimilar)
            {
                var empty=Row(("КодДокумента",0));
                empty.Clear();
                return Sets(empty);
            }
            throw new InvalidOperationException(sql[..Math.Min(45,sql.Length)]);
        }
        var wire=new ScriptedConnection([],false){Respond=Answer,AllowTransactions=true};
        using var docs=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        using var users=new DbManager("Server=fixture",new FakeSqlErrorHandler(),
            ()=>new ScriptedConnection([],false){Respond=_=>Sets(Row(("Id",101),("Name","Автор")))});
        var store=SzStore.Create(new(docs,users,users,users,new Vacation.VacationFixture()),definition,fault!="off");
        var before=await store.ReadAsync(31,default);
        var session=new DocumentSession<TaxPayment>(definition,store,before,31,101);
        var offered=fault is "late" or "postcondition" or "lost-image" or "lost-actor" or "changed-header" or "ok";
        Assert.Equal(offered,session.CanDelete);
        int baseline=wire.CommittedTransactions;
        if(!offered)await Assert.ThrowsAnyAsync<DocumentRuleException>(()=>store.DeleteFormAsync(before,default));
        var result=await session.ExecuteAsync(DocumentIntent.DeleteForm,new Answers());
        Assert.Equal(fault=="ok",result.Succeeded);
        Assert.Equal(fault=="ok",session.Deleted);
        Assert.Equal(offered && fault!="late"?1:0,deletes);
        Assert.Equal(baseline+(fault=="ok"?1:0),wire.CommittedTransactions);
        Assert.False(session.Unknown);
        if(fault=="ok")Assert.Equal(3,proofs);
        if(fault=="no-raw")Assert.DoesNotContain(SQLQueries.SzNoTransactions,wire.CommandLog);
    }

    /// <summary>Даже пустая выборка из представления требует проверки источника до операции и внутри транзакции.</summary>
    [Theory]
    [InlineData("off")]
    [InlineData("no-read")]
    [InlineData("hidden")]
    [InlineData("late")]
    [InlineData("ok")]
    public async Task RevokeFinal(string mode)
    {
        var definition=SzDefinitions.TaxPaymentForm();
        var meta=SzTests.Meta(2328);
        var values=definition.Map.Resolve(meta.Fields).Write(new TaxPayment{TaxKind=1,Kbk="111",Payer=1,
            Recipient=2,Account=3,Purpose="Тест",Currency=183,Amount=100,Status=1,Due=new(2027,2,2)},DocumentValues.Empty);
        var fact=new SignFact(77,31,null,101,101,new DateTime(2027,2,1,1,2,3,DateTimeKind.Utc),SignatureKind.Final);
        int deletes=0,proofs=0;
        ScriptEntry Answer(DbCommand command)
        {
            var sql=command.CommandText;
            if(sql==SQLQueries.TableAccess)
                return mode=="no-read" && Equals(command.Value("TableName"),"dbo.Транзакции")
                    ? Sets(Row(("CanSelect",false))) : Grants();
            if(sql==SQLQueries.DocumentMetadata)return Metadata(meta);
            if(sql==SQLQueries.DocumentRead(true) || sql==SQLQueries.DocumentRead(false))
                return Read(31,2328,new(new(2027,2,1),"","А-31","Тестовая",NumberChoice.Text),values,deletes==0?[fact]:[]);
            if(sql==SQLQueries.SP_DocumentSigns)
                return History(deletes==0?[new(fact,"Завершено","Автор","Автор",true)]:[],1);
            if(sql==SQLQueries.DocumentFinances)
            {
                var none=Row(("Id",1));
                none.Clear();
                return Sets(none);
            }
            if(sql==SQLQueries.SzNoTransactions)
            {
                proofs++;
                Assert.Equal(31,command.Value("Id"));
                Assert.Equal(2328,command.Value("Type"));
                Assert.Equal(101,command.Value("Actor"));
                var inTransaction=command.Transaction!=null;
                if(inTransaction)Assert.Equal(IsolationLevel.Serializable,command.Transaction!.IsolationLevel);
                return Sets(Row(("Allowed",mode=="hidden" || mode=="late" && inTransaction?0:1)));
            }
            if(sql==SQLQueries.DocumentRevoke)
            {
                Assert.Equal(IsolationLevel.Serializable,command.Transaction!.IsolationLevel);
                Assert.Equal(77,command.Value("Sign"));
                Assert.Equal(31,command.Value("Id"));
                deletes++;
                return new(){AffectedRows=-1};
            }
            throw new InvalidOperationException(sql[..Math.Min(45,sql.Length)]);
        }
        var wire=new ScriptedConnection([],false){Respond=Answer,AllowTransactions=true};
        using var docs=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        using var users=new DbManager("Server=fixture",new FakeSqlErrorHandler(),
            ()=>new ScriptedConnection([],false){Respond=_=>Sets(Row(("Id",101),("Name","Автор")))});
        var store=SzStore.Create(new(docs,users,users,users,new Vacation.VacationFixture()),definition,mode!="off");
        var before=await store.ReadAsync(31,default);
        var session=new DocumentSession<TaxPayment>(definition,store,before,31,101);
        Assert.True(before.Signs.Finished);
        var result=await session.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:77);
        Assert.Equal(mode=="ok",result.Succeeded);
        Assert.False(session.Unknown);
        Assert.Equal(mode is "ok" or "late"?2:mode=="hidden"?1:0,proofs);
        if(mode!="ok")
            await Assert.ThrowsAsync<DocumentConflictException>(()=>store.ChangeSignatureAsync(
                new(before,SignatureKind.Final,101,77,FinancialEffect.None),default));
        Assert.Equal(mode=="ok"?1:0,deletes);
        Assert.Equal(mode!="ok",(await store.ReadAsync(31,default)).Signs.Finished);
    }
}
