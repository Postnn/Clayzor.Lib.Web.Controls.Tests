using System.Data;
using Bunit;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Clayzor.Lib.Web.DBSelect.Documents;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using static Clayzor.Lib.Web.Controls.Tests.DocumentTables;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>ЭФ-03, 08 и 09. Независимые наборы истории и фактов под настоящим Dapper-адаптером.</summary>
public sealed class DocumentSignatureSqlTests
{
    private static readonly DateTime Moment=new(2027,1,1,22,30,0,DateTimeKind.Unspecified);
    private static readonly SignFact First=new(17,31,null,202,222,Moment,SignatureKind.Final);
    private static readonly SignFact Last=new(18,31,null,101,101,Moment.AddSeconds(1),SignatureKind.Final);

    private sealed class Wire : IDisposable,ISqlFinancialVisibility
    {
        private readonly DbManager _db,_users;
        internal readonly SqlDocumentStore<VacationBody> Store;
        internal readonly ScriptedConnection Connection;
        internal List<DocumentSignature> HistoryRows=[new(First,"Завершено","А","Б",true),new(Last,"Завершено","В","В",true)];
        internal List<SignFact> Facts=[new(17,31,null,202,222,Moment,SignatureKind.Final),
            new(18,31,null,101,101,Moment.AddSeconds(1),SignatureKind.Final)];
        internal short? Grant=1;
        internal bool CanDelete=true,Complete,FailEffect,ChangeComposition,ShiftVersion,Body=true;
        internal int? BodyFlag;
        internal int CardAccess=1,CardType=2353;
        internal int[] Transactions=[];
        internal int Reads,Deletes,Proofs;
        internal int? DeletedKey;
        internal Wire(bool evidence=true)
        {
            var actor=new VacationFixture();
            var users=new ScriptedConnection([],false){Respond=_=>Sets(Row(("Id",101),("Name","Проверенный сотрудник")))};
            Connection=new([],false){ AllowTransactions=true,Respond=Reply };
            _users=new("Server=fixture",new FakeSqlErrorHandler(),()=>users);
            _db=new("Server=fixture",new FakeSqlErrorHandler(),()=>Connection);
            Store=new(new(_db,_users,_users,_users,actor),VacationFixture.Definition,[],evidence?this:null);
        }

        /// <inheritdoc/>
        public Task<bool> IsCompleteAsync(DbConnection db,DbTransaction? tx,int type,int id,int actor,CancellationToken ct)
        {
            Assert.Same(Connection,db);
            Assert.Equal((2353,31,101),(type,id,actor));
            Proofs++;
            return Task.FromResult(Complete);
        }

        private ScriptEntry Reply(DbCommand command)
        {
            var sql=command.CommandText;
            if (sql==SQLQueries.TableAccess) return Grants(delete:CanDelete);
            if (sql==SQLQueries.DocumentMetadata) return Metadata(VacationFixture.Contract);
            if (sql==SQLQueries.DocumentRead(true) || sql==SQLQueries.DocumentRead(false))
            {
                var values=VacationFixture.Definition.Map.Resolve(VacationFixture.Contract.Fields)
                    .Write(VacationFixture.Example,DocumentValues.Empty);
                return Read(31,2353,new(new(2027,2,1),"","А-31","Описание",NumberChoice.Text),Body ? values : null,Facts,
                    ShiftVersion && command.Transaction?.IsolationLevel==IsolationLevel.Serializable ? 2 : 1);
            }
            if (sql==SQLQueries.SP_DocumentSigns) return History(HistoryRows,Grant);
            if (sql==SQLQueries.DocumentFinances)
            {
                if (FailEffect) throw new TimeoutException();
                Reads++;
                var result=Row(("Id",1));
                result.Clear();
                foreach(var id in Transactions) result.Rows.Add(id);
                if (ChangeComposition && command.Transaction!=null) result.Rows.Add(42);
                return Sets(result);
            }
            if (sql==SQLQueries.DocumentRevoke)
            {
                Assert.Equal(IsolationLevel.Serializable,command.Transaction?.IsolationLevel);
                var sign=(int)command.Value("Sign")!;
                DeletedKey=sign;
                Deletes++;
                var row=Facts.Single(x=>x.Id==sign);
                Assert.Equal(row.DocumentId,command.Value("Id"));
                Assert.Equal(row.Actor,command.Value("Signer"));
                Assert.Equal(row.EmployeeFor,command.Value("Represented"));
                Assert.Equal((byte)row.Kind,command.Value("Kind"));
                Assert.Equal(row.AtUtc,command.Value("Stamp"));
                Facts.Remove(row);
                HistoryRows.RemoveAll(x=>x.Fact.Id==sign);
                return new() { AffectedRows=-1 };
            }
            if (sql==SQLQueries.SP_DocumentSimilar)
                return Sets(Row(("КодДокумента",31),("КодТипаДокумента",CardType),("Права",CardAccess),("ЕстьДанные",BodyFlag)));
            if (sql.StartsWith(SQLQueries.DocumentSimilarVisible.Split("@Ids")[0],StringComparison.Ordinal))
                return Sets(Row(("Id",31),("ChangedAt",new DateTime(2027,2,1,0,1,0)),("Date",new DateTime(2027,2,1)),("CanAttach",!Body)));
            throw new InvalidOperationException("Неожиданная команда транспорта.");
        }

        internal async Task<DocumentSession<VacationBody>> SessionAsync() =>
            new(VacationFixture.Definition,Store,await Store.ReadAsync(31,default),31,101);

        /// <inheritdoc/>
        public void Dispose()
        {
            _users.Dispose();
            _db.Dispose();
        }
    }

    /// <summary>Отсутствие видимой версии не даёт разрешения при скрытых данных, другом типе или неполном ответе.</summary>
    [Theory]
    [InlineData(true,1,2353,1,false)]
    [InlineData(false,1,2353,0,true)]
    [InlineData(false,1,2353,1,false)]
    [InlineData(false,1,2353,null,false)]
    [InlineData(false,0,2353,0,false)]
    [InlineData(false,1,481,0,false)]
    public async Task BodyVisibility(bool visible,int access,int type,int? flag,bool expected)
    {
        using var wire=new Wire { Body=visible,CardAccess=access,BodyFlag=flag,CardType=type,HistoryRows=[],Facts=[] };
        var current=await wire.Store.ReadAsync(31,default);
        Assert.Equal(expected,current.CanAttach);
        var similar=await wire.Store.FindSimilarAsync(new(2353,0,"А-31",new(2027,2,1),"",0),default);
        Assert.Equal(expected,similar.Any(x=>x.CanAttach));
        Assert.DoesNotContain(SQLQueries.SP_DocumentSave,wire.Connection.CommandLog);
    }

    /// <summary>У каждого изменённого атрибута отдельно остаётся неизменный второй источник.</summary>
    [Theory]
    [InlineData("actor")]
    [InlineData("for")]
    [InlineData("kind")]
    [InlineData("date")]
    [InlineData("id")]
    [InlineData("document")]
    [InlineData("image")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("identity")]
    public async Task RejectMismatchedFacts(string attribute)
    {
        using var wire=new Wire();
        Assert.Equal(2,(await wire.Store.ReadAsync(31,default)).Signs.History.Length);
        if(attribute=="missing") wire.Facts.RemoveAt(0);
        else if(attribute=="duplicate") wire.Facts.Add(First);
        else if(attribute=="identity")
        {
            wire.Facts[0]=First with {Actor=0};
            wire.HistoryRows[0]=wire.HistoryRows[0] with {Fact=wire.Facts[0]};
        }
        else wire.Facts[0]=attribute switch
        {
            "actor"=>First with {Actor=211},
            "for"=>First with {EmployeeFor=227},
            "kind"=>First with {Kind=SignatureKind.Ordinary},
            "date"=>First with {AtUtc=Moment.AddSeconds(1)},
            "id"=>First with {Id=8},
            "document"=>First with {DocumentId=93},
            "image"=>First with {ImageId=43},
            _=>throw new ArgumentException()
        };
        await Assert.ThrowsAsync<DocumentRuleException>(()=>wire.Store.ReadAsync(31,default));
        Assert.Equal(0,wire.Deletes);
    }

    /// <summary>Выход процедуры читается после пустой истории. Неизвестный код не разрешает подпись.</summary>
    [Fact]
    public async Task EmptyOutput()
    {
        using var wire=new Wire { HistoryRows=[],Facts=[] };
        foreach (short? code in new short?[]{1,0,-1,2,null,11})
        {
            wire.Grant=code;
            var current=await wire.Store.ReadAsync(31,default);
            Assert.Equal(code,current.Signs.Output);
            Assert.Equal(code is 0 or 1,current.Signs.Allows(SignatureKind.Ordinary));
            Assert.Equal(code is 1,current.Signs.Allows(SignatureKind.Final));
        }
    }

    /// <summary>R2-05. Отсутствие источника полноты известно до выбора. Неопределённый ответ проверяется позднее.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinancialDenialBeforeRemoval(bool contract)
    {
        using var wire=new Wire(contract);
        var session=await wire.SessionAsync();
        var page=new DocumentPage<VacationBody>(session,new VacationFixture(),wire.Store);
        await using var b=DocumentTestHost.Create("/Holiday.aspx?id=31",_=>{});
        var panel=b.Render<ClayDocumentSignatures>(p=>p.Add(x=>x.Panel,page.View.Signs));
        Assert.Equal(0,wire.Reads);
        foreach (var id in new[]{17,18})
        {
            var row=panel.Find($"[data-event='{id}']");
            Assert.Equal(contract,row.QuerySelector("[data-document-command=Revoke]")!=null);
            if(!contract) Assert.Contains("полноту сведений о финансовых последствиях",row.TextContent);
        }
        var result=await session.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:17);
        Assert.False(result.Succeeded);
        Assert.Equal((contract?1:0,0),(wire.Reads,wire.Deletes));
        Assert.DoesNotContain(SQLQueries.DocumentRevoke,wire.Connection.CommandLog);
        if (!contract)
        {
            var rejected=new SignatureWrite<VacationBody>(session.Source,First.Kind,First.EmployeeFor,17,FinancialEffect.None);
            await Assert.ThrowsAsync<DocumentConflictException>(()=>wire.Store.ChangeSignatureAsync(rejected,default));
            Assert.Equal(1,wire.Reads);
            Assert.Equal(0,wire.Deletes);
            Assert.DoesNotContain(SQLQueries.DocumentRevoke,wire.Connection.CommandLog);
        }
    }

    /// <summary>По одному пустому SELECT, при отзыве состава или доступа никакая команда до DELETE не доходит.</summary>
    [Theory]
    [InlineData("no-contract")]
    [InlineData("unknown")]
    [InlineData("nonempty")]
    [InlineData("changed")]
    [InlineData("error")]
    [InlineData("lost-grant")]
    [InlineData("changed-version")]
    public async Task UnprovedEffects(string reason)
    {
        using var wire=new Wire(reason!="no-contract")
        {
            Complete=reason!="unknown",Transactions=reason=="nonempty"?[7]:[],
            ChangeComposition=reason=="changed",FailEffect=reason=="error",ShiftVersion=reason=="changed-version"
        };
        var model=await wire.SessionAsync();
        var result=await model.ExecuteAsync(DocumentIntent.Revoke,new Answers {
            BeforeAnswer=()=>{ if (reason=="lost-grant") wire.CanDelete=false; }
        },signatureId:17);
        Assert.False(result.Succeeded);
        Assert.Equal(0,wire.Deletes);
        Assert.DoesNotContain(SQLQueries.DocumentRevoke,wire.Connection.CommandLog);
        if(reason=="changed") Assert.Equal(2,wire.Reads);
        if(reason=="unknown") Assert.Equal(1,wire.Reads);
        if(reason=="no-contract") Assert.Equal(0,wire.Reads);
    }

    /// <summary>Две завершающие строки. Полный ноль доказан в тесте для 2353, 31 и текущего 101.</summary>
    [Fact]
    public async Task OnlyLastFinalRestoresSigning()
    {
        using var wire=new Wire { Complete=true };
        var session=await wire.SessionAsync();
        var first=await session.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:17);
        Assert.True(first.Succeeded,first.Failure?.ToString()??first.Message);
        Assert.Equal(17,wire.DeletedKey);
        Assert.True(session.Source.Signs.Finished);
        Assert.False(session.Signature(SignatureKind.Ordinary).Allowed);
        Assert.Equal(18,Assert.Single(session.Source.Signs.History).Fact.Id);
        var last=await session.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:18);
        Assert.True(last.Succeeded,last.Failure?.ToString()??last.Message);
        Assert.True(session.Signature(SignatureKind.Ordinary).Allowed);
        Assert.True(session.Editable);
        Assert.Equal((2,4,4),(wire.Deletes,wire.Reads,wire.Proofs));
    }
}
