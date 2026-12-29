using System.Collections.Immutable;
using Bunit;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Kesco.App.Web.Docs.Vacation.Components.Pages;
using Kesco.App.Web.Docs.Vacation.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using static Clayzor.Lib.Web.Controls.Tests.Vacation.DocumentRecoveryTests;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Границы фаз отправки, прав на выбранную цель и ревизии активного редактора.</summary>
public sealed class DocumentInterruptionTests
{
    /// <summary>Ни старый autosave, ни копия другой вкладки не дают продолжить то же создание.</summary>
    [Fact]
    public async Task BeforeSendAndStaleAutosave()
    {
        var f=new VacationFixture();
        var owner=new ClayDocumentDraftOwner();
        var page=new VacationScreen(await f.NewAsync(),f,f.Store);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? during=null;
        page.AttachDraft(owner,ct=>
        {
            during=page.Draft;
            started.TrySetResult();
            return proceed.Task;
        });
        var before=page.Draft;
        f.Store.Uncertain=true;
        var sending=page.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        try
        {
            Assert.Equal(0,f.Store.CoreWrites);
            Assert.False((await page.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
            var active=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
            active.AttachDraft(owner,_=>Task.CompletedTask);
            await Assert.ThrowsAsync<DocumentConflictException>(()=>active.RestoreAsync(before,default));
            var other=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
            other.AttachDraft(new(),_=>Task.CompletedTask);
            await Assert.ThrowsAsync<DocumentConflictException>(()=>other.RestoreAsync(during!,default));
            await active.RestoreAsync(during!,default);
            Assert.True(active.View.Unknown);
            Assert.False((await active.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        }
        finally { proceed.TrySetResult(); }
        Assert.Equal(DocumentOutcome.Unknown,(await sending).Outcome);
        Assert.Equal((1,1,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
        f.Store.Uncertain=false;
        var independent=await f.NewAsync();
        independent.Session.ProtectInputAsync=_=>throw new IOException();
        Assert.Equal(DocumentOutcome.Refused,(await independent.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        Assert.False(independent.Session.Unknown);
        Assert.Equal(1,f.Store.CoreWrites);
        independent.Session.ProtectInputAsync=_=>Task.CompletedTask;
        f.Store.RejectNext=true;
        Assert.Equal(DocumentOutcome.Refused,(await independent.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        independent.Description("Исправление после отказа");
        Assert.True((await independent.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal((2,2),(f.Store.NumberCalls,f.Store.CoreWrites));
    }

    /// <summary>После сохранения отправленного А неизвестное подтверждение не уничтожает позднее Б.</summary>
    [Fact]
    public async Task ChangedVersionRetainsLateEdit()
    {
        var f=new VacationFixture();
        var editor=await f.Editors.OpenAsync(31,false,default);
        var page=new VacationScreen(editor,f,f.Store);
        var scope=new ClayDocumentDraftOwner();
        page.AttachDraft(scope,_=>Task.CompletedTask);
        editor.Description("A");
        f.Store.Uncertain=true;
        f.Store.BeforeWrite=()=>
        {
            editor.Description("Локальная версия Б");
            editor.Session.SetRaw("Days","abc");
            return Task.CompletedTask;
        };
        var result=await editor.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        var draft=page.Draft;
        f.Store.Uncertain=false;
        for(var i=0;i<2;i++)
        {
            var next=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
            next.AttachDraft(scope,_=>Task.CompletedTask);
            await next.RestoreAsync(draft,default);
            Assert.Equal("A",next.View.Header.Description);
            Assert.Contains(next.UnconfirmedInput,x=>x.Contains("Локальная версия Б"));
            Assert.Contains(next.UnconfirmedInput,x=>x.Contains("abc"));
            Assert.True(next.View.Unknown);
            Assert.False((await next.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
            draft=next.Draft;
            Assert.Contains("abc",draft);
            Assert.Contains("Локальная версия Б",System.Text.Json.JsonDocument.Parse(draft).RootElement.GetProperty("Header").GetProperty("Description").GetString());
        }
        Assert.Equal(1,f.Store.CoreWrites);
    }

    /// <summary>Старая строка на сервере и новые даты для сверки остаются раздельными после обрыва UPDATE.</summary>
    [Fact]
    public async Task KeepProposedDatesAfterLostUpdate()
    {
        var f=new VacationFixture { LostBeforeApply=2 };
        var editor=await f.Editors.OpenAsync(31,false,default);
        var page=new VacationScreen(editor,f,f.Store);
        var candidate=VacationReplacement.New(editor.Session.Input.Body,new VacationOption { Id=201,Name="Тест" },"Отпуск",editor.Today);
        await editor.Roster.ChangeAsync(editor.Session,editor.Today,null,candidate,default);
        var saved=editor.Roster.Rows.Single();
        var proposed=saved with {Last=new(2027,3,6)};
        await Assert.ThrowsAsync<DocumentWriteException>(()=>editor.Roster.ChangeAsync(editor.Session,editor.Today,saved,proposed,default));
        var target=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        await target.RestoreAsync(page.Draft,default);
        Assert.True(target.View.Unknown);
        Assert.Equal(saved.Last,target.Editor.Roster.Rows.Single().Last);
        Assert.Contains(target.UnconfirmedInput,x=>x.Contains("06.03.2027"));
        Assert.Equal(2,f.Attempts);
        Assert.Contains("2027-03-06",target.Draft);
    }

    /// <summary>Отсутствие результата контрольного чтения до commit и подтверждённый rollback позволяют исправление.</summary>
    [Fact]
    public async Task EmptyReadbackRollsBackBeforeCommit()
    {
        var f=new VacationFixture();
        var owner=await f.Store.ReadAsync(31,default);
        var row=VacationReplacement.New(owner.Content.Body,new VacationOption{Id=201,Name="Тест"},"Отпуск",f.Today);
        var wire=new ScriptedConnection([],false)
        {
            AllowTransactions=true,
            Respond=cmd=>
            {
                if(cmd.CommandText==Clayzor.Lib.Entities.SQLQueries.TableAccess) return DocumentTables.Grants();
                if(cmd.CommandText==Clayzor.Lib.Entities.SQLQueries.VacationReplacementScope)
                    return DocumentTables.Sets(DocumentTables.Row(("CanChange",true),("Today",new DateTime(2027,2,1))));
                if(cmd.CommandText==Clayzor.Lib.Entities.SQLQueries.VacationReplacementAllowed) return new() { Scalar=1 };
                if(cmd.CommandText==Clayzor.Lib.Entities.SQLQueries.VacationReplacementInsert) return new() { AffectedRows=-1 };
                if(cmd.CommandText==Clayzor.Lib.Entities.SQLQueries.VacationReplacementRows)
                {
                    var empty=DocumentTables.Row(("Id",1));
                    empty.Clear();
                    return DocumentTables.Sets(empty);
                }
                throw new InvalidOperationException();
            }
        };
        using var users=new Clayzor.Lib.DALC.DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>wire);
        var adapter=new SqlVacationReplacements(new(users,users,users,users,f),f.Store);
        var error=await Assert.ThrowsAsync<DocumentWriteException>(()=>adapter.ApplyAsync(owner,null,row,default));
        Assert.Single(wire.CommandLog,x=>x==Clayzor.Lib.Entities.SQLQueries.VacationReplacementInsert);
        Assert.Equal((0,1),(wire.CommittedTransactions,wire.RolledBackTransactions));
        Assert.False(error.Uncertain);
    }

    /// <summary>Потерянный результат немедленной строки не зависит от того, локальная ли она в текущей модели.</summary>
    [Fact]
    public async Task IndependentRowBeforeAndAfterLoss()
    {
        var f=new VacationFixture { Lose=1 };
        var editor=await f.Editors.OpenAsync(31,false,default);
        var screen=new VacationScreen(editor,f,f.Store);
        var candidate=VacationReplacement.New(editor.Session.Input.Body,new VacationOption { Id=201,Name="Тест" },"Отпуск",editor.Today);
        string? protectedInput=null;
        editor.Session.ProtectInputAsync=_=>{protectedInput=screen.Draft;return Task.CompletedTask;};
        await Assert.ThrowsAsync<DocumentWriteException>(()=>editor.Roster.ChangeAsync(editor.Session,editor.Today,null,candidate,default));
        foreach (var text in new[]{protectedInput!,screen.Draft})
        {
            var next=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
            await next.RestoreAsync(text,default);
            Assert.True(next.Session.Unknown);
            Assert.Equal(candidate.LocalId,next.Session.PendingWrite?.LocalRow);
            Assert.False((await next.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
            await Assert.ThrowsAsync<DocumentRuleException>(()=>next.Editor.Roster.ChangeAsync(next.Session,next.Editor.Today,null,candidate,default));
        }
        Assert.Equal((1,1,0),(f.Attempts,f.ReplacementWrites,f.Store.SignWrites));
    }

    /// <summary>Неизвестный ответ подписи не превращается в отрицательный результат или право повтора.</summary>
    [Fact]
    public async Task UnknownSignatureAfterCommit()
    {
        var f=new VacationFixture();
        var editor=await f.Editors.OpenAsync(31,false,default);
        var page=new VacationScreen(editor,f,f.Store);
        editor.Description("До подписи");
        var q=new Answers { BeforeAnswer=()=>f.Store.Uncertain=f.Store.CoreWrites>0 };
        var result=await editor.Session.ExecuteAsync(DocumentIntent.Sign,q);
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        Assert.True(result.CoreSaved);
        Assert.Contains("подписи неизвестен",result.Message);
        Assert.DoesNotContain("не добавлена",result.Message);
        f.Store.Uncertain=false;
        var next=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        await next.RestoreAsync(page.Draft,default);
        Assert.True(next.View.Unknown);
        Assert.Equal(DocumentPhase.Signing,next.Session.PendingWrite?.Phase);
        Assert.False((await next.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal((1,1),(f.Store.CoreWrites,f.Store.SignWrites));
    }

    /// <summary>Временная ошибка источника не отменяет доступ и не стирает правки.</summary>
    [Fact]
    public async Task TemporaryReadErrorKeepsInput()
    {
        var f=new VacationFixture();
        await using var b=Host(f);
        var page=b.Render<Holiday>();
        await page.WaitForElementAsync("[data-document-ready=yes] h1",TimeSpan.FromSeconds(5));
        await page.Find("textarea").InputAsync("Сохранить текст");
        f.Store.FailAccessProbe=true;
        await page.FindAll(".clay-form-toolbar button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        Assert.False(f.Store.FailAccessProbe);
        Assert.Contains("Т-31",page.Find("h1").TextContent);
        Assert.Contains("Сохранить текст",page.Markup);
        Assert.Equal(0,f.Store.CoreWrites);
    }

    /// <summary>При отдельном решении перенести ввод проверяются запрет, отмена и повторная версия карточки.</summary>
    [Theory]
    [InlineData(true,true,false)]
    [InlineData(true,false,false)]
    [InlineData(false,true,false)]
    [InlineData(false,false,false)]
    [InlineData(true,true,true)]
    public async Task ExplicitDescriptionChoice(bool permit,bool useInput,bool concurrent)
    {
        var f=new VacationFixture();
        f.Store.DuplicateTarget=32;
        f.Store.Seed(32,description:"Архив-Б");
        f.Store.PermitDescription=permit;
        var m=await f.NewAsync();
        m.Description("Ввод-А");
        var q=new HeaderAnswers { Use=useInput,OnChoose=allowed=>
        {
            Assert.Equal(permit,allowed);
            if(concurrent) f.Store.Mutate(32,s=>s with {Audit=s.Audit with {HeaderUtc=s.Audit.HeaderUtc?.AddHours(1)}});
        }};
        var result=await m.Session.ExecuteAsync(DocumentIntent.Apply,q);
        var success=!concurrent && (!useInput || permit);
        Assert.Equal(success,result.Succeeded);
        Assert.Equal(success?1:0,f.Store.CoreWrites);
        Assert.Equal(useInput && success?"Ввод-А":"Архив-Б",(await f.Store.ReadAsync(32,default)).Content.Header.Description);
        Assert.Equal(0,f.Store.NumberCalls);
        if(!success) Assert.Equal("Ввод-А",m.Session.Input.Header.Description);
    }

    private sealed class HeaderAnswers : IDocumentQuestions
    {
        internal bool Use;
        internal Action<bool>? OnChoose;
        /// <inheritdoc/>
        public Task<bool> ConfirmAsync(string title,string text,CancellationToken ct)=>Task.FromResult(true);
        /// <inheritdoc/>
        public Task<int?> ChooseRepresentativeAsync(ImmutableArray<SigningPerson> candidates,CancellationToken ct)=>Task.FromResult<int?>(101);
        /// <inheritdoc/>
        public Task<int?> ChooseSimilarAsync(ImmutableArray<SimilarCard> candidates,CancellationToken ct)=>Task.FromResult<int?>(32);
        /// <inheritdoc/>
        public Task<bool?> ChooseValueAsync(int id,string field,string entered,string archived,bool mayTransfer,CancellationToken ct)
        {
            OnChoose?.Invoke(mayTransfer);
            return Task.FromResult<bool?>(Use);
        }
    }

    /// <summary>Два согласия на одну пустую цель дают только одну подтверждённую запись.</summary>
    [Fact]
    public async Task OnlyOneAttachment()
    {
        var f=new VacationFixture();
        var a=await f.NewAsync();
        var b=await f.NewAsync();
        f.Store.DuplicateTarget=32;
        var both=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int counter=0;
        f.Store.BeforeWrite=()=>
        {
            if(Interlocked.Increment(ref counter)==2) both.TrySetResult();
            return both.Task.WaitAsync(TimeSpan.FromSeconds(4));
        };
        var results=await Task.WhenAll(a.Session.ExecuteAsync(DocumentIntent.Apply,new Answers{Choose=32}),
            b.Session.ExecuteAsync(DocumentIntent.Apply,new Answers{Choose=32}));
        Assert.Single(results,x=>x.Outcome==DocumentOutcome.Accepted);
        Assert.Single(results,x=>x.Outcome==DocumentOutcome.Conflict);
        Assert.Equal(1,f.Store.CoreWrites);
        Assert.Equal(0,f.Store.NumberCalls);
    }

    /// <summary>Отзыв видимости цели после выбора не удаляет ввод в исходном новом заявлении.</summary>
    [Fact]
    public async Task DeniedCandidateKeepsSource()
    {
        var f=new VacationFixture();
        f.Store.DuplicateTarget=32;
        var editor=await f.NewAsync();
        editor.Description("Мой новый документ");
        var result=await editor.Session.ExecuteAsync(DocumentIntent.Apply,
            new Answers { Choose=32,BeforeAnswer=()=>f.Store.HiddenId=32 });
        Assert.False(result.Succeeded);
        Assert.True(editor.Session.Editable);
        Assert.Equal("Мой новый документ",editor.Session.Input.Header.Description);
        Assert.Equal(0,f.Store.CoreWrites);
        f.Store.DuplicateTarget=null;
        Assert.True((await editor.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal(1,f.Store.CoreWrites);
    }

}
