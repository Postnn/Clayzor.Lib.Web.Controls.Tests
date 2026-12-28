using System.Collections.Immutable;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>От идеи команды до итогового состояния документа и его подписей.</summary>
public class DocumentCommandTests
{
    /// <summary>Принятие намерения, отмена, выбор пустой карточки и смена цели.</summary>
    [Theory]
    [InlineData(null,DocumentOutcome.Cancelled)]
    [InlineData(0,DocumentOutcome.Accepted)]
    [InlineData(32,DocumentOutcome.Accepted)]
    [InlineData(-1,DocumentOutcome.Refused)]
    [InlineData(-2,DocumentOutcome.Refused)]
    [InlineData(31,DocumentOutcome.Refused)]
    public async Task Similar(int? chosen,DocumentOutcome expected)
    {
        var f=new VacationFixture();
        f.Store.DuplicateTarget=32;
        var editor=await f.NewAsync();
        var result=await editor.Session.ExecuteAsync(DocumentIntent.Sign,new Answers{Choose=chosen});
        Assert.Equal(expected,result.Outcome);
        Assert.Equal(result.Succeeded?1:0,f.Store.SignWrites);
        Assert.Equal(result.Succeeded?1:0,f.Store.CoreWrites);
        Assert.Equal(chosen==0?1:0,f.Store.NumberCalls);
        Assert.Equal(chosen==32?32:chosen==0?1001:0,result.Id);
        if (result.Succeeded)
        {
            var again=await f.Editors.OpenAsync(result.Id,false,default);
            Assert.Equal(101,again.Session.Input.Body.EmployeeId);
            Assert.True(again.Session.Source.Signs.Signed);
        }
    }

    /// <summary>Одновременное изменение шапки или тела независимо от наличия подписей.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VersionConflictWithoutSignatures(bool header)
    {
        var f=new VacationFixture();
        var model=await f.Editors.OpenAsync(31,false,default);
        model.Description("Мой текст");
        f.Store.Mutate(31,x=>x with { Audit=header ? x.Audit with { HeaderUtc=x.Audit.HeaderUtc!.Value.AddSeconds(1) }
            : x.Audit with { BodyUtc=x.Audit.BodyUtc!.Value.AddSeconds(1) } });
        var result=await model.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.Equal(DocumentOutcome.Conflict,result.Outcome);
        Assert.True(model.Session.Conflict);
        Assert.Equal("Мой текст",model.Session.Input.Header.Description);
        Assert.Equal(0,f.Store.CoreWrites);
    }

    /// <summary>Полнота фактов, вид подписи и независимость прав.</summary>
    [Fact]
    public void SignatureMatrix()
    {
        var mapping=new Dictionary<short,SignAccess>
        {
            [-1]=SignAccess.None,[0]=SignAccess.Ordinary,[1]=SignAccess.Ordinary|SignAccess.Final
        };
        DocumentSignatures Signs(short? flags,DocumentSignature[] rows,SignFact[]? facts=null) =>
            new(31,flags,mapping,rows,facts??rows.Where(x=>x.Fact.Id>0).Select(x=>x.Fact).ToArray(),
                [new(101,"Автор")],true,true);
        foreach (short? code in new short?[]{-1,0,1,2,null,99})
        {
            var result=Signs(code,[]);
            Assert.Equal(code,result.Output);
            Assert.Equal(code is 0 or 1,result.Allows(SignatureKind.Ordinary));
            Assert.Equal(code is 1,result.Allows(SignatureKind.Final));
        }
        var fact=new SignFact(5,31,null,101,202,DateTime.UtcNow,SignatureKind.Final);
        var item=new DocumentSignature(fact,"Подпись","А","Б",true);
        var service=item with { Fact=fact with { Id=-1 } };
        Assert.False(Signs(1,[service]).Signed);
        Assert.Throws<DocumentRuleException>(()=>Signs(1,[service]).RequireRemoval(31,-1));
        Assert.False(Signs(1,[item]).Allows(SignatureKind.Ordinary));
        Assert.Throws<DocumentRuleException>(()=>Signs(1,[item,item]));
        Assert.Throws<DocumentRuleException>(()=>Signs(1,[item],[]));
        foreach(var changed in new[]{fact with{Actor=202},fact with{EmployeeFor=101},fact with{DocumentId=12},
                    fact with{ImageId=3},fact with{AtUtc=fact.AtUtc.AddSeconds(1)},fact with{Kind=SignatureKind.Ordinary}})
            Assert.Throws<DocumentRuleException>(()=>Signs(1,[item],[changed]));
        var other=item with { Fact=fact with { Id=6 } };
        var two=Signs(1,[item,other]);
        two.ConfirmChange(Signs(1,[other]),101,202,SignatureKind.Final,5);
        Assert.Throws<DocumentRuleException>(()=>two.ConfirmChange(Signs(1,[]),101,202,SignatureKind.Final,5));
        Assert.True(Signs(1,[other]).Finished);
    }

    /// <summary>Обычная, повторная, завершающая и снятие по одному ключу.</summary>
    [Fact]
    public async Task IndependentSignaturesAndDescription()
    {
        var f=new VacationFixture();
        var editor=await f.Editors.OpenAsync(31,false,default);
        var session=editor.Session;
        var questions=new Answers { Representative=202 };
        var first=await session.ExecuteAsync(DocumentIntent.Sign,questions);
        Assert.True(first.Succeeded);
        var sign=Assert.Single(session.Source.Signs.History);
        Assert.Equal(202,sign.Fact.EmployeeFor);
        Assert.Equal(101,sign.Fact.Actor);
        Assert.False(session.Editable);
        session.EditDescription("Черновое");
        session.EditDescription(null);
        Assert.False(session.Modified);
        session.EditDescription("Описание");
        f.Store.RejectNext=true;
        Assert.False((await session.ExecuteAsync(DocumentIntent.Description,questions)).Succeeded);
        Assert.Equal("Описание",session.DescriptionEdit);
        Assert.NotEqual(session.DescriptionEdit,session.Source.Content.Header.Description);
        Assert.True((await session.ExecuteAsync(DocumentIntent.Description,questions)).Succeeded);
        Assert.Equal(1,f.Store.DescriptionWrites);
        Assert.Equal(sign,Assert.Single(session.Source.Signs.History));
        questions.Representative=101;
        Assert.True((await session.ExecuteAsync(DocumentIntent.Sign,questions)).Succeeded);
        questions.Yes=false;
        Assert.False((await session.ExecuteAsync(DocumentIntent.Finish,questions)).Succeeded);
        questions.Yes=true;
        Assert.True((await session.ExecuteAsync(DocumentIntent.Finish,questions)).Succeeded);
        Assert.True(session.Source.Signs.Finished);
        Assert.False((await session.ExecuteAsync(DocumentIntent.Sign,questions)).Succeeded);
        var final=session.Source.Signs.History.Last();
        f.Store.Effect=new(true,[1],false);
        Assert.False((await session.ExecuteAsync(DocumentIntent.Revoke,questions,signatureId:final.Fact.Id)).Succeeded);
        f.Store.Effect=FinancialEffect.None;
        foreach(var row in session.Source.Signs.History.Reverse())
        {
            Assert.True((await session.ExecuteAsync(DocumentIntent.Revoke,questions,signatureId:row.Fact.Id)).Succeeded);
            Assert.Equal(!session.Source.Signs.Signed,session.Editable);
        }
        Assert.Equal(0,f.Store.CoreWrites);
        Assert.Equal(6,f.Store.SignWrites);
        Assert.True(session.Editable);
    }

    /// <summary>Снятие за меня и третьего лица, запрет и дополнительное согласие.</summary>
    [Theory]
    [InlineData(101,202,true,false)]
    [InlineData(202,101,true,false)]
    [InlineData(202,222,true,true)]
    [InlineData(101,101,false,false)]
    [InlineData(202,101,false,false)]
    [InlineData(202,222,false,false)]
    public async Task RemoveOnlyAllowed(int actor,int represented,bool removable,bool prompt)
    {
        var f=new VacationFixture();
        f.Store.PermitRevoke=removable;
        var item=new DocumentSignature(new(17,31,null,actor,represented,DateTime.UtcNow,SignatureKind.Ordinary),"Подписал","А","Б",true);
        f.Store.Mutate(31,x=>x with { Signs=new(31,1,new Dictionary<short,SignAccess>(),[item],[item.Fact],[],false,removable) });
        var editor=await f.Editors.OpenAsync(31,false,default);
        var answers=new Answers{ Yes=false };
        var result=await editor.Session.ExecuteAsync(DocumentIntent.Revoke,answers,signatureId:17);
        Assert.Equal(prompt?1:0,answers.Prompts);
        Assert.Equal(removable && !prompt,result.Succeeded);
        Assert.Equal(result.Succeeded?1:0,f.Store.SignWrites);
    }

    /// <summary>Смена полномочий после выбора, единственный чужой, неизвестное подтверждение и защита от повтора.</summary>
    [Fact]
    public async Task RevokedOrUncertain()
    {
        var f=new VacationFixture();
        f.Store.Signers=[new(202,"Сотрудник")];
        var editor=await f.Editors.OpenAsync(31,false,default);
        var q=new Answers { Representative=202, BeforeAnswer=()=>f.Store.Signers=[] };
        Assert.False((await editor.Session.ExecuteAsync(DocumentIntent.Sign,q)).Succeeded);
        Assert.Equal(0,f.Store.SignWrites);
        f.Store.Signers=[new(202,"Сотрудник")];
        editor=await f.Editors.OpenAsync(31,false,default);
        Assert.False((await editor.Session.ExecuteAsync(DocumentIntent.Sign,new Answers{Representative=101})).Succeeded);
        f.Store.Uncertain=true;
        q.BeforeAnswer=null;
        Assert.Equal(DocumentOutcome.Unknown,(await editor.Session.ExecuteAsync(DocumentIntent.Sign,q)).Outcome);
        Assert.Equal(DocumentOutcome.Unknown,(await editor.Session.ExecuteAsync(DocumentIntent.Sign,q)).Outcome);
        Assert.Equal(1,f.Store.SignWrites);
        Assert.False(editor.Session.Editable);
    }

    /// <summary>Вторая команда при ожидании, новая правка после отправки, запрет устаревшей подписи.</summary>
    [Fact]
    public async Task LateInputKeepsNewKey()
    {
        var f=new VacationFixture();
        var editor=await f.NewAsync();
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Store.BeforeWrite=()=>gate.Task;
        var first=editor.Session.ExecuteAsync(DocumentIntent.Sign,new Answers());
        Assert.True(editor.Session.Busy);
        Assert.False((await editor.Session.ExecuteAsync(DocumentIntent.Ok,new Answers())).Succeeded);
        editor.Description("Позднее значение");
        gate.SetResult();
        var result=await first;
        Assert.Equal(DocumentOutcome.Partial,result.Outcome);
        Assert.True(result.Id>0);
        Assert.Equal(1,f.Store.CoreWrites);
        Assert.Equal(0,f.Store.SignWrites);
        Assert.True(editor.Session.Modified);
        Assert.Equal("Позднее значение",editor.Session.Input.Header.Description);
        Assert.True((await editor.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal(2,f.Store.CoreWrites);
        Assert.Equal(1,f.Store.NumberCalls);
        Assert.Equal("Позднее значение",(await f.Store.ReadAsync(result.Id,default)).Content.Header.Description);
    }

    /// <summary>Конфликт согласия по составу изображений или подтверждённая неопределённость создания.</summary>
    [Fact]
    public async Task NoUnverifiedDeletionOrRetry()
    {
        var f=new VacationFixture();
        var m=await f.Editors.OpenAsync(31,false,default);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.DeleteForm,new Answers())).Succeeded);
        f.Store.Mutate(31,x=>x with { Archive=new(false,false,false,true,[1],[],"Сохранится карточка с одним изображением.") });
        m=await f.Editors.OpenAsync(31,false,default);
        var answer=new Answers { BeforeAnswer=()=>f.Store.Mutate(31,x=>x with { Archive=ArchiveState.New }) };
        Assert.Equal(DocumentOutcome.Conflict,(await m.Session.ExecuteAsync(DocumentIntent.DeleteForm,answer)).Outcome);
        Assert.Equal(0,f.Store.Deletes);
        var create=await f.NewAsync();
        f.Store.Uncertain=true;
        var reads=f.Store.Reads;
        Assert.Equal(DocumentOutcome.Unknown,(await create.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        Assert.Equal(DocumentOutcome.Unknown,(await create.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        Assert.Equal(1,f.Store.CoreWrites);
        Assert.Equal(reads,f.Store.Reads);
        Assert.Equal(0,create.Session.Source.Id);
    }

    /// <summary>При недоказанном договоре даже разрешённое снятие не начинает финансовую фазу.</summary>
    [Fact]
    public async Task FinanceRequiresContractAndExactAgreement()
    {
        var f=new VacationFixture();
        var m=await f.Editors.OpenAsync(31,false,default);
        Assert.True((await m.Session.ExecuteAsync(DocumentIntent.Finish,new Answers())).Succeeded);
        var key=Assert.Single(m.Session.Source.Signs.History).Fact.Id;
        Task<DocumentResult> Undo(Answers answers) => m.Session.ExecuteAsync(DocumentIntent.Revoke,answers,signatureId:key);
        f.Store.Effect=new(true,[11,12],false);
        Assert.Equal(DocumentOutcome.Refused,(await Undo(new())).Outcome);
        Assert.Equal(0,f.Store.FinanceStarted);
        f.Store.Effect=new(true,[11,12],true);
        Assert.Equal(DocumentOutcome.Cancelled,(await Undo(new() { Yes=false })).Outcome);
        Assert.Equal(0,f.Store.FinanceStarted);
        Assert.Equal(DocumentOutcome.Conflict,(await Undo(new()
            { BeforeAnswer=()=>f.Store.Effect=new(true,[11,13],true) })).Outcome);
        Assert.Equal(0,f.Store.FinanceStarted);
        m=await f.Editors.OpenAsync(31,false,default);
        f.Store.FailAfterFinance=true;
        var error=await Undo(new());
        Assert.False(error.Succeeded);
        Assert.False(m.Session.Unknown);
        Assert.Equal(1,f.Store.FinanceStarted);
        Assert.Equal(0,f.Store.FinanceCommitted);
        Assert.Equal(1,f.Store.SignWrites);
        Assert.True(m.Session.Source.Signs.Finished);
        f.Store.FailAfterFinance=false;
        f.Store.Uncertain=true;
        Assert.Equal(DocumentOutcome.Unknown,(await Undo(new())).Outcome);
        Assert.Equal(DocumentOutcome.Unknown,(await Undo(new())).Outcome);
        Assert.Equal(1,f.Store.FinanceCommitted);
        Assert.Equal(2,f.Store.SignWrites);
    }

    /// <summary>Процедура создания не публикует промежуточный ID или пустой OUTPUT.</summary>
    [Theory]
    [InlineData("commit")]
    [InlineData("rollback")]
    [InlineData("null")]
    [InlineData("zero")]
    [InlineData("negative")]
    [InlineData("success")]
    public async Task OutputAndCommit(string scenario)
    {
        var db=new ScriptedConnection(new([new ScriptEntry
        {
            AffectedRows=-1,
            SetNonQueryOutputs=args=>args.Cast<System.Data.Common.DbParameter>()
                .Single(x=>x.ParameterName=="КодДокумента").Value=scenario switch { "null"=>DBNull.Value,"zero"=>0,"negative"=>-5,_=>57 }
        }]),false)
        {
            AllowTransactions=true, CommitFailure=scenario=="commit"?new TimeoutException():null,
            RollbackFailure=scenario=="rollback"?new InvalidOperationException():null
        };
        using var manager=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>db);
        Task<int> Save() => DocumentDb.TransactionAsync(manager,"ЭФ",new{},async (connection,tx)=>
        {
            var id=await SqlDocumentStore<VacationBody>.SaveHeaderAsync(connection,tx,0,VacationDefinition.Code,
                new(new(2027,1,1),"","","",NumberChoice.Generate),DocumentValues.Empty,default);
            if (scenario=="rollback") throw new DocumentRuleException("Отказ второй команды");
            return id;
        },default);
        if (scenario=="success") Assert.Equal(57,await Save());
        else if (scenario is "null" or "zero" or "negative") await Assert.ThrowsAsync<DocumentRuleException>(Save);
        else Assert.True((await Assert.ThrowsAsync<DocumentWriteException>(Save)).Uncertain);
        Assert.Equal(scenario=="success"?1:0,db.CommittedTransactions);
        Assert.Single(db.CommandLog);
        Assert.DoesNotContain("ДобавитьВРаботу",db.ParameterLog.Single().Keys);
    }
}
