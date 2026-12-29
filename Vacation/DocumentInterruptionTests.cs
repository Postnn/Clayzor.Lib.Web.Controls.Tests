using System.Collections.Immutable;
using Bunit;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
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
    /// <summary>Повтор открытия до Bind не должен менять владельца незавершённой подписи.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RetryBeforeBind(int failures)
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        source.AttachDraft(scope,ct=>{ _=source.Draft; return Task.CompletedTask;});
        f.Store.Uncertain=true;
        Assert.Equal(DocumentOutcome.Unknown,(await source.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Outcome);
        await using var b=DocumentTestHost.Create("/Holiday.aspx?id=31",services=>
            services.AddSingleton(new ClayDraftSettings { Enabled=true }));
        b.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam",_=>true)
            .SetResult(new("retry",true,1,scope.ProtectedInput));
        b.JSInterop.Setup<ClayDraftEditorCloseState>("clayDraftStore.readEditorCloseState",_=>true)
            .SetResult(new(1,false,["main"]));
        int calls=0;
        VacationScreen? next=null;
        var page=b.Render<ClayDocumentEditor<VacationScreen>>(p=>p
            .AddCascadingValue(nameof(ClayDocumentDraftOwner),scope)
            .Add(x=>x.Options,new ClayDocumentEditorOptions { FormKey="test.retry",Title="Заявление" })
            .Add(x=>x.LoadAsync,async (entry,ct)=>
            {
                if (++calls<=failures) throw new InvalidOperationException();
                return next=new VacationScreen(await f.Editors.OpenAsync(31,false,ct),f,f.Store);
            })
            .Add(x=>x.Body,_=>builder=>builder.AddContent(0,"Заявление")));
        for(int i=0;i<failures;i++)
        {
            Assert.Empty(b.JSInterop.Invocations["clayDraftStore.registerRam"]);
            await page.FindAll("button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        }
        var registration=Assert.Single(b.JSInterop.Invocations["clayDraftStore.registerRam"]);
        Assert.True(scope.Instance.ToString()==(string?)registration.Arguments[5]);
        Assert.Contains("Номер — Т-31",page.Markup);
        Assert.False((await next!.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal((1,1),(f.Store.SignatureRequests,f.Store.SignWrites));
    }

    /// <summary>Поздний ввод не очищается, а устаревшая ревизия не допускается к форме.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    public async Task SignatureStorageRevision(int received)
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        string? text=null;
        source.AttachDraft(scope,ct=>
        {
            text=source.Draft;
            scope.ExpectStorage(scope.Revision,7);
            return Task.CompletedTask;
        });
        var delay=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Store.SignatureDelay=()=>{ started.SetResult(); return delay.Task; };
        var sending=source.Session.ExecuteAsync(DocumentIntent.Sign,new Answers());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var revision=scope.Revision;
        Assert.Equal(7L,scope.FinishedRevision(text));
        Assert.Null(scope.FinishedRevision(text+" "));
        await using var b=DocumentTestHost.Create("/Holiday.aspx?id=31",services=>
            services.AddSingleton(new ClayDraftSettings { Enabled=true }));
        b.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam",_=>true)
            .SetResult(new("late",true,received,text));
        b.JSInterop.Setup<ClayDraftEditorCloseState>("clayDraftStore.readEditorCloseState",_=>true)
            .SetResult(new(received,true,["main"]));
        var page=b.Render<ClayDocumentEditor<VacationScreen>>(p=>p
            .AddCascadingValue(nameof(ClayDocumentDraftOwner),scope)
            .Add(x=>x.Options,new ClayDocumentEditorOptions { FormKey="test.late",Title="Заявление" })
            .Add(x=>x.LoadAsync,async (entry,ct)=>new VacationScreen(await f.Editors.OpenAsync(31,false,ct),f,f.Store))
            .Add(x=>x.Body,_=>builder=>builder.AddContent(0,"Заявление")));
        Assert.Empty(b.JSInterop.Invocations["clayDraftStore.replaceEditorScope"]);
        Assert.Equal(received>7?1:0,b.JSInterop.Invocations["clayDraftStore.applyRaw"].Count);
        Assert.Equal(received<7,page.Markup.Contains("Повторить восстановление"));
        Assert.True(scope.TryAdvance(revision));
        scope.Issue(revision+1,"next");
        scope.Delivered(revision+1);
        delay.SetResult(null);
        await sending;
        scope.FinishSignature(revision);
        Assert.Equal("next",scope.ProtectedInput);
        Assert.Null(scope.FinishedRevision(text));
        Assert.Equal((1,1),(f.Store.SignatureRequests,f.Store.SignWrites));
        scope.Forget();
        Assert.False(scope.MatchesProtected(text!,revision));
    }

    /// <summary>R4. Новый снимок выдан, но живой браузер получил только предыдущий защищённый.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LostAutosaveAfterProtection(bool signing)
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        int id=signing?31:0;
        var source=new VacationScreen(signing?await f.Editors.OpenAsync(id,false,default):await f.NewAsync(),f,f.Store);
        string? during=null;
        source.AttachDraft(scope,_=>{during=source.Draft;return Task.CompletedTask;});
        var stale=source.Draft;
        f.Store.Uncertain=true;
        var result=await source.Session.ExecuteAsync(signing?DocumentIntent.Sign:DocumentIntent.Apply,new Answers());
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        _=source.Draft;
        var revision=scope.Revision;
        for(var i=0;i<2;i++)
        {
            var next=new VacationScreen(await f.Editors.OpenAsync(id,false,default),f,f.Store);
            next.AttachDraft(scope,_=>Task.CompletedTask);
            await Assert.ThrowsAsync<DocumentConflictException>(()=>next.RestoreAsync(stale,default));
            await Assert.ThrowsAsync<DocumentConflictException>(()=>next.RestoreAsync(during+" ",default));
            await next.RestoreAsync(during!,default);
            Assert.Equal(revision,scope.Revision);
            Assert.True(next.View is { Unknown:true,Blocked:true });
            Assert.Equal(signing?DocumentPhase.Signing:DocumentPhase.Document,next.Session.PendingWrite?.Phase);
            Assert.NotEmpty(next.UnconfirmedInput);
            foreach(var intent in new[]{DocumentIntent.Sign,DocumentIntent.Apply,DocumentIntent.Ok})
                Assert.False((await next.Session.ExecuteAsync(intent,new Answers())).Succeeded);
        }
        Assert.Equal(signing?(0,0,1):(1,1,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
    }

    /// <summary>Восстановление чистой подписанной формы через редактор без повторной команды.</summary>
    [Fact]
    public async Task LostAutosaveEditor()
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        string? during=null;
        source.AttachDraft(scope,_=>{during=source.Draft;return Task.CompletedTask;});
        f.Store.Uncertain=true;
        Assert.Equal(DocumentOutcome.Unknown,(await source.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Outcome);
        _=source.Draft;
        await using var b=Host(f);
        var page=b.Render<ClayDocumentEditor<VacationScreen>>(p=>p
            .Add(x=>x.Options,new ClayDocumentEditorOptions { FormKey="test.delivery",Title="Заявление" })
            .Add(x=>x.LoadAsync,async (entry,ct)=>
            {
                var next=new VacationScreen(await f.Editors.OpenAsync(31,false,ct),f,f.Store);
                next.AttachDraft(scope,_=>Task.CompletedTask);
                await next.RestoreAsync(during!,ct);
                return next;
            })
            .Add(x=>x.Body,_=>builder=>builder.AddContent(0,"Заявление")));
        await page.WaitForElementAsync(".clay-document-retained",TimeSpan.FromSeconds(4));
        Assert.Contains("Номер — Т-31",page.Markup);
        var reads=f.Store.Reads;
        await page.FindAll("button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        Assert.Single(page.FindAll(".clay-document-retained"));
        Assert.Equal((reads,0,1),(f.Store.Reads,f.Store.CoreWrites,f.Store.SignWrites));
    }

    /// <summary>Недостоверная квитанция после записи строки сохраняет защищённый снимок до сверки.</summary>
    [Fact]
    public async Task LostAutosaveAfterInvalidReceipt()
    {
        var f=new VacationFixture { MissingKey=1 };
        var source=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        var scope=new ClayDocumentDraftOwner();
        string? during=null;
        source.AttachDraft(scope,_=>{during=source.Draft;return Task.CompletedTask;});
        var row=VacationReplacement.New(source.Session.Input.Body,new VacationOption { Id=201,Name="Тест" },"Отпуск",f.Today);
        await Assert.ThrowsAsync<DocumentWriteException>(()=>source.Editor.Roster.ChangeAsync(source.Session,f.Today,null,row,default));
        Assert.True(source.Session.Unknown);
        _=source.Draft;
        var next=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        next.AttachDraft(scope,_=>Task.CompletedTask);
        await next.RestoreAsync(during!,default);
        Assert.True(next.Session.Blocked);
        Assert.Equal(DocumentPhase.Related,next.Session.PendingWrite?.Phase);
        Assert.Contains(next.UnconfirmedInput,x=>x.Contains("№201"));
        Assert.Equal((1,1),(f.Attempts,f.ReplacementWrites));
    }

    /// <summary>Потерян ответ для n+1, затем доставка n+2. Остаётся точный текст n, поздний ответ его не вытесняет.</summary>
    [Fact]
    public async Task MultipleDeliveryFailures()
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.NewAsync(),f,f.Store);
        string? during=null;
        source.AttachDraft(scope,_=>{during=source.Draft;return Task.CompletedTask;});
        f.Store.Uncertain=true;
        await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        var accepted=source.Draft;
        var late=scope.Revision;
        _=source.Draft;
        scope.Delivered(late);
        Assert.Equal(during,scope.ForRestore(accepted));
        var target=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        target.AttachDraft(scope,_=>Task.CompletedTask);
        await Assert.ThrowsAsync<DocumentConflictException>(()=>target.RestoreAsync(accepted,default));
        await target.RestoreAsync(scope.ForRestore(accepted)!,default);
        Assert.True(target.Session.Unknown);
        target.RevokeAccess();
        scope.Delivered(scope.Revision);
        Assert.Null(scope.ProtectedInput);
        Assert.Empty(target.UnconfirmedInput);
        Assert.Equal((1,1,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
    }

    /// <summary>R2-01 А. После принятого создания перенос не зависит от поиска людей и не накладывается на новую форму.</summary>
    [Theory]
    [InlineData(true,false)]
    [InlineData(false,false)]
    [InlineData(true,true)]
    [InlineData(false,true)]
    public async Task PendingCreateWithoutDirectory(bool protectedCopy,bool cancel)
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.NewAsync(),f,f.Store);
        source.Editor.Description("Сверить заявление");
        string? during=null;
        source.AttachDraft(scope,_=>{ during=source.Draft; return Task.CompletedTask; });
        f.Store.Uncertain=true;
        var result=await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        Assert.NotNull(during);
        f.Store.Uncertain=false;
        var draft=protectedCopy?during!:source.Draft;
        for(var i=0;i<2;i++)
        {
            var next=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
            next.AttachDraft(scope,_=>Task.CompletedTask);
            var baseline=next.Session.Input;
            Assert.Equal(source.Session.Source.Audit,next.Session.Source.Audit);
            int searches=0;
            f.BeforeFind=_=>
            {
                searches++;
                if (cancel) throw new OperationCanceledException();
                throw new IOException("Справочник недоступен.");
            };
            await next.RestoreAsync(draft,default);
            Assert.True(next.View is { Unknown:true,Blocked:true });
            Assert.Equal(DocumentPhase.Document,next.Session.PendingWrite?.Phase);
            Assert.Equal(0,searches);
            Assert.Same(baseline,next.Session.Input);
            var review=string.Join(" ",next.UnconfirmedInput);
            Assert.Contains("Сверить заявление",review);
            Assert.Contains("Организация",review);
            Assert.DoesNotContain("Лицо сотрудника",review);
            Assert.DoesNotContain("КодЛица",review);
            foreach(var intent in new[]{DocumentIntent.Apply,DocumentIntent.Ok,DocumentIntent.Sign})
                Assert.False((await next.Session.ExecuteAsync(intent,new Answers())).Succeeded);
            Assert.Equal((1,1,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
            f.BeforeFind=null;
            draft=next.Draft;
            if (i==1)
            {
                next.RevokeAccess();
                Assert.Empty(next.UnconfirmedInput);
                Assert.Throws<DocumentConflictException>(()=>next.Draft);
            }
        }
    }

    /// <summary>R2-02. Без живого владельца нет ни экспорта ввода, ни импорта даже старого текста с нулевой областью.</summary>
    [Fact]
    public async Task NoImplicitDraftOwner()
    {
        var f=new VacationFixture();
        var source=new VacationScreen(await f.NewAsync(),f,f.Store);
        var target=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        Assert.Throws<DocumentConflictException>(()=>source.Draft);
        var owner=new ClayDocumentDraftOwner();
        source.AttachDraft(owner,_=>Task.CompletedTask);
        var before=source.Draft;
        var json=System.Text.Json.Nodes.JsonNode.Parse(before)!;
        json["Owner"]=Guid.Empty;
        json["Revision"]=0;
        await Assert.ThrowsAsync<DocumentConflictException>(()=>target.RestoreAsync(json.ToJsonString(),default));
        await Assert.ThrowsAsync<DocumentConflictException>(()=>target.RestoreAsync(before,default));
        Assert.False(target.Session.Modified);
        Assert.True(target.Session.Editable);
    }

    /// <summary>Старый формат с нулевой областью и ревизией не разблокирует создание после потерянного ответа.</summary>
    [Fact]
    public async Task LegacyUnboundSnapshotBeforeSend()
    {
        var f=new VacationFixture();
        var source=new VacationScreen(await f.NewAsync(),f,f.Store);
        source.AttachDraft(new(),_=>Task.CompletedTask);
        var legacy=System.Text.Json.Nodes.JsonNode.Parse(source.Draft)!;
        legacy["Owner"]=Guid.Empty;
        legacy["Revision"]=0;
        Assert.Null(legacy["PendingWrite"]);
        f.Store.Uncertain=true;
        Assert.Equal(DocumentOutcome.Unknown,(await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        var page=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        await Assert.ThrowsAsync<DocumentConflictException>(()=>page.RestoreAsync(legacy.ToJsonString(),default));
        Assert.False(page.Session.Modified);
        Assert.Equal((1,1,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
    }

    /// <summary>R2-02. Даже защитный делегат без чтения Draft делает снимок перед отправкой устаревшим.</summary>
    [Fact]
    public async Task StaleBeforeProtectionAndIndependentTabs()
    {
        var f=new VacationFixture();
        var owner=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.NewAsync(),f,f.Store);
        source.AttachDraft(owner,_=>Task.CompletedTask);
        var stale=source.Draft;
        f.Store.Uncertain=true;
        Assert.Equal(DocumentOutcome.Unknown,(await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        var fresh=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        fresh.AttachDraft(owner,_=>Task.CompletedTask);
        await Assert.ThrowsAsync<DocumentConflictException>(()=>fresh.RestoreAsync(stale,default));
        var pending=source.Draft;
        var independent=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        independent.AttachDraft(new(),_=>Task.CompletedTask);
        await Assert.ThrowsAsync<DocumentConflictException>(()=>independent.RestoreAsync(pending,default));
        Assert.True(independent.Session.Editable);
        Assert.False(independent.Session.Modified);
        await fresh.RestoreAsync(pending,default);
        Assert.True(fresh.Session.Unknown);
        Assert.Equal((1,1,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
    }

    /// <summary>После отправки проверка доступа отменена, доступ отозван либо изменён владелец. Ввод не публикуется.</summary>
    [Theory]
    [InlineData("cancel")]
    [InlineData("denied")]
    [InlineData("actor")]
    public async Task PendingReadRequiresAccess(string change)
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        source.AttachDraft(scope,_=>Task.CompletedTask);
        source.Editor.Description("Доступ к сверке");
        f.Store.Uncertain=true;
        Assert.Equal(DocumentOutcome.Unknown,(await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        var pending=source.Draft;
        var target=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        target.AttachDraft(scope,_=>Task.CompletedTask);
        if(change=="actor") f.Role=102;
        if(change=="denied") f.Store.HiddenId=31;
        if(change=="cancel")
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>target.RestoreAsync(pending,new CancellationToken(true)));
            Assert.True(target.View.Unknown);
        }
        else
        {
            await Assert.ThrowsAsync<DocumentRuleException>(()=>target.RestoreAsync(pending,default));
            Assert.True(target.Session.Revoked);
        }
        Assert.True(target.Session.Blocked);
        Assert.Empty(target.UnconfirmedInput);
        Assert.False((await target.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal((1,0,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
    }

    /// <summary>Временная недоступность проверки допуска не должна навсегда лишать редактор сверки.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetryProtectedReview(bool cancel)
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        source.AttachDraft(scope,_=>Task.CompletedTask);
        source.Editor.Description("Записано");
        f.Store.BeforeWrite=()=>{ source.Editor.Description("Локальная версия"); return Task.CompletedTask; };
        f.Store.Uncertain=true;
        Assert.Equal(DocumentOutcome.Unknown,(await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        var pending=source.Draft;
        var target=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        target.AttachDraft(scope,_=>Task.CompletedTask);
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>target.RestoreAsync(pending,new CancellationToken(true)));
        else
        {
            f.Store.FailAccessProbe=true;
            await Assert.ThrowsAsync<TimeoutException>(()=>target.RestoreAsync(pending,default));
        }
        Assert.True(target.View is { Unknown:true,Blocked:true });
        Assert.Empty(target.UnconfirmedInput);
        Assert.Equal(pending,target.Draft);
        var altered=System.Text.Json.Nodes.JsonNode.Parse(pending)!;
        altered["Header"]!["Description"]="Другой ввод";
        await Assert.ThrowsAsync<DocumentConflictException>(()=>target.RestoreAsync(altered.ToJsonString(),default));
        Assert.False((await target.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        await target.RestoreAsync(pending,default);
        Assert.True(target.View is { Unknown:true,Blocked:true });
        Assert.Equal("Записано",target.View.Header.Description);
        Assert.Contains(target.UnconfirmedInput,x=>x.Contains("Локальная версия"));
        Assert.False((await target.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal((1,0,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
    }

    /// <summary>Нельзя присвоить новой форме чужие тип, сотрудника, цель или фазу подтверждения.</summary>
    [Theory]
    [InlineData("Actor")]
    [InlineData("Type")]
    [InlineData("Id")]
    [InlineData("Phase")]
    [InlineData("Revision")]
    public async Task RejectOtherOrigin(string property)
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var source=new VacationScreen(await f.NewAsync(),f,f.Store);
        source.AttachDraft(scope,_=>Task.CompletedTask);
        f.Store.DuplicateTarget=32;
        f.Store.Uncertain=true;
        Assert.Equal(DocumentOutcome.Unknown,(await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers { Choose=32 })).Outcome);
        var text=source.Draft;
        var json=System.Text.Json.Nodes.JsonNode.Parse(text)!;
        if (property=="Phase") json["PendingWrite"]!["Phase"]=(int)DocumentPhase.Signing;
        else json[property]=0==json[property]!.GetValue<int>() ? 1 : 0;
        var target=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        target.AttachDraft(scope,_=>Task.CompletedTask);
        await Assert.ThrowsAsync<DocumentConflictException>(()=>target.RestoreAsync(json.ToJsonString(),default));
        Assert.False(target.Session.Unknown);
        Assert.Empty(target.UnconfirmedInput);
        await target.RestoreAsync(text,default);
        Assert.True(target.Session.Unknown);
        Assert.Equal(32,target.Session.PendingWrite?.Target);
        Assert.False((await target.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal((1,0,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
    }

    /// <summary>Старое восстановление, дожидаясь справочника, не получает право затереть новую защиту команды.</summary>
    [Fact]
    public async Task SupersededDuringDirectoryRead()
    {
        var f=new VacationFixture();
        var scope=new ClayDocumentDraftOwner();
        var owner=new VacationScreen(await f.NewAsync(),f,f.Store);
        var target=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        owner.AttachDraft(scope,_=>Task.CompletedTask);
        target.AttachDraft(scope,_=>Task.CompletedTask);
        var old=owner.Draft;
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeFind=_=>{started.TrySetResult();return resume.Task;};
        var restoring=target.RestoreAsync(old,default);
        string current;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            f.BeforeFind=null;
            f.Store.Uncertain=true;
            Assert.Equal(DocumentOutcome.Unknown,(await owner.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
            current=owner.Draft;
        }
        finally { resume.TrySetResult(); }
        await Assert.ThrowsAsync<DocumentConflictException>(()=>restoring);
        Assert.True(target.View.Blocked);
        Assert.Throws<DocumentConflictException>(()=>target.Draft);
        Assert.False((await target.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        var latest=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        latest.AttachDraft(scope,_=>Task.CompletedTask);
        await latest.RestoreAsync(current,default);
        Assert.True(latest.Session.Unknown);
        Assert.Equal((1,1,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites));
    }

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
        var scope=new ClayDocumentDraftOwner();
        page.AttachDraft(scope,_=>Task.CompletedTask);
        var candidate=VacationReplacement.New(editor.Session.Input.Body,new VacationOption { Id=201,Name="Тест" },"Отпуск",editor.Today);
        await editor.Roster.ChangeAsync(editor.Session,editor.Today,null,candidate,default);
        var saved=editor.Roster.Rows.Single();
        var proposed=saved with {Last=new(2027,3,6)};
        await Assert.ThrowsAsync<DocumentWriteException>(()=>editor.Roster.ChangeAsync(editor.Session,editor.Today,saved,proposed,default));
        var target=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        target.AttachDraft(scope,_=>Task.CompletedTask);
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
        var scope=new ClayDocumentDraftOwner();
        screen.AttachDraft(scope,_=>{protectedInput=screen.Draft;return Task.CompletedTask;});
        await Assert.ThrowsAsync<DocumentWriteException>(()=>editor.Roster.ChangeAsync(editor.Session,editor.Today,null,candidate,default));
        foreach (var text in new Func<string>[] { ()=>protectedInput!,()=>screen.Draft })
        {
            var next=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
            next.AttachDraft(scope,_=>Task.CompletedTask);
            await next.RestoreAsync(text(),default);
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
        var scope=new ClayDocumentDraftOwner();
        page.AttachDraft(scope,_=>Task.CompletedTask);
        editor.Description("До подписи");
        var q=new Answers { BeforeAnswer=()=>f.Store.Uncertain=f.Store.CoreWrites>0 };
        var result=await editor.Session.ExecuteAsync(DocumentIntent.Sign,q);
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        Assert.True(result.CoreSaved);
        Assert.Contains("подписи неизвестен",result.Message);
        Assert.DoesNotContain("не добавлена",result.Message);
        f.Store.Uncertain=false;
        var next=new VacationScreen(await f.Editors.OpenAsync(31,false,default),f,f.Store);
        next.AttachDraft(scope,_=>Task.CompletedTask);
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
