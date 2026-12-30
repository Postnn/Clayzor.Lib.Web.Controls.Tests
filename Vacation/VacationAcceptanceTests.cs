using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Clayzor.Lib.Web.DBSelect.Documents;
using Kesco.App.Web.Docs.Vacation.Services;
using Kesco.App.Web.Persons.Services;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Проверки двух потребителей, состояния переноса, условий при возврате из диалога и момента выдачи ID.</summary>
public sealed class VacationAcceptanceTests
{
    /// <summary>У окон ЭФ сохраняется перенос за заголовок без фоновой публикации изменения размера.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DocumentDialogLifetime(bool cancel)
    {
        var options=ClayDocumentQuestions.Options(editorCancel:cancel);
        Assert.Equal(MudBlazor.Extensions.MudDialogDragMode.Simple,options.DragMode);
        Assert.False(options.Resizeable);
        Assert.False(options.KeepRelations);
        Assert.True(options.KeepMaxSizeConstraints);
        Assert.Contains("clay-document-dialog",options.DialogAppearance?.Class);
        Assert.True(options.CloseOnEscapeKey);
        Assert.False(options.BackdropClick);
    }

    /// <summary>Оба параметра процедуры склонения должности и поле описания допускают 300 символов.</summary>
    [Fact]
    public void DirectorPositionIsNotShortenedBeforePrint()
    {
        Assert.Contains("@post nvarchar(300)",SQLQueries.VacationPrintNames);
        Assert.Contains("@title nvarchar(300)",SQLQueries.VacationPrintNames);
    }

    private static VacationReplacement Request(VacationEditor m,int id) =>
        VacationReplacement.New(m.Session.Input.Body,new VacationOption { Id=id,Name="Кандидат" },m.Kind!.Name,m.Today);

    /// <summary>Зависимости запроса на другого сотрудника проходят реальное чтение адреса Persons.</summary>
    [Fact]
    public void DirectorAndEmployerContracts()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["URI_user_search"]="https://example.test/Users/search",
            ["URI_person_search"]="https://example.test/Persons/Search"
        }).Build();
        var urls=new VacationNavigation(config,null!,null!);
        var date=new DateOnly(2027,2,1);
        var filter=new VacationFilter(VacationLookup.Director,date,11,111);
        var address=urls.Search(filter,"И & К")!;
        var person=PersonSearchRequest.Parse(new Uri(address));
        Assert.Equal("И & К",person.Query.Search);
        var values=person.WithDefaults(new()).Query.ResetEditable().ToParameters();
        Assert.Equal(11,values.Get<int>("PersonLink"));
        Assert.Equal(1,values.Get<int>("PersonLinkType"));
        Assert.Equal(1,values.Get<int>("PersonSignType"));
        Assert.Equal(date.ToDateTime(TimeOnly.MinValue),values.Get<DateTime>("PersonLinkValidAt"));
        Assert.Equal(date.ToDateTime(TimeOnly.MinValue),values.Get<DateTime>("PersonValidAt"));
        var company=PersonSearchRequest.Parse(new Uri(urls.Search(filter with { Lookup=VacationLookup.Company },"")!));
        var args=company.Query.ToParameters();
        Assert.Equal(111,args.Get<int>("PersonLink"));
        Assert.Equal(2,args.Get<int>("PersonLinkType"));
        Assert.Null(args.Get<object>("PersonSignType"));
        var none=PersonSearchRequest.Parse(new Uri(urls.Search(filter with { Organisation=null },"")!)).Query.ToParameters();
        Assert.Null(none.Get<object>("PersonLink"));
        Assert.Null(none.Get<object>("PersonSignType"));
        Assert.Throws<FormatException>(()=>PersonSearchRequest.Parse(new Uri(address+"&PersonSignType=1")));
        var user=urls.Search(filter with { Lookup=VacationLookup.Deputy },"")!;
        Assert.Contains("userstate=3",user);
        Assert.Contains("HasLogin=1",user);
        Assert.DoesNotContain("IdsCompany",user);
        Assert.Contains("IdsCompany=11",urls.Search(filter with { Lookup=VacationLookup.Worker },""));
    }

    /// <summary>Начатая перед первым запросом замещения смена ключа и раздельное продолжение после отказа.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeyBeforeRowsAndRecovery(bool uncertain)
    {
        var f=new VacationFixture();
        var m=await f.NewAsync();
        var screen=new VacationScreen(m,f,f.Store);
        var scope=new ClayDocumentDraftOwner();
        screen.AttachDraft(scope,_=>Task.CompletedTask);
        foreach (var id in new[]{201,202,203})
            await m.Roster.ChangeAsync(m.Session,m.Today,null,Request(m,id),default);
        var previous=m.Roster.Rows.ToArray();
        if (uncertain) f.Lose=2;
        else f.Reject=2;
        int? observed=null;
        var result=await m.Session.ExecuteAsync(DocumentIntent.Sign,new Answers(),keyAccepted:key=>
        {
            Assert.Equal(0,f.Attempts);
            Assert.Equal(key,m.Session.Source.Id);
            Assert.Equal(1,f.Store.CoreWrites);
            observed=key;
            return Task.CompletedTask;
        });
        Assert.Equal(observed,result.Id);
        Assert.Equal(uncertain?DocumentOutcome.Unknown:DocumentOutcome.Partial,result.Outcome);
        Assert.Equal(2,f.Attempts);
        Assert.Equal(0,f.Store.SignWrites);
        var draft=screen.Draft;
        var reopened=await f.Editors.OpenAsync(result.Id,false,default);
        var restored=new VacationScreen(reopened,f,f.Store);
        restored.AttachDraft(scope,_=>Task.CompletedTask);
        await restored.RestoreAsync(draft,default);
        Assert.Equal(2,f.Attempts);
        Assert.False((await reopened.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal(2,f.Attempts);
        if (uncertain)
        {
            Assert.True(restored.View.Unknown);
            Assert.All(reopened.Roster.Rows,row=>Assert.NotNull(row.Id));
            Assert.Contains(restored.UnconfirmedInput,x=>x.Contains("№202") && x.Contains("результат неизвестен"));
            Assert.Contains(restored.UnconfirmedInput,x=>x.Contains("№203") && x.Contains("ожидает отправки"));
        }
        else
        {
            var b=reopened.Roster.Rows.Single(x=>x.LocalId==previous.Single(y=>y.DeputyId==202).LocalId && x.Id==null);
            Assert.Equal(ReplacementState.Rejected,b.State);
            Assert.Contains(reopened.Roster.Rows,x=>x.DeputyId==203 && x.State==ReplacementState.Pending);
            await reopened.Roster.ChangeAsync(reopened.Session,reopened.Today,b,b with { Last=b.Last.AddDays(-1) },default);
            Assert.True((await reopened.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
            Assert.Equal(3,f.ReplacementWrites);
            Assert.Equal(4,f.Attempts);
            Assert.Equal(1,f.Store.NumberCalls);
        }
        Assert.Equal(1,f.Store.CoreWrites);
    }

    /// <summary>Снимок ещё до ответа на Б. Допуск к заявлению не заменяет допуск к независимым строкам.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PendingQueueReview(bool visible)
    {
        var f=new VacationFixture { Lose=2 };
        var m=await f.NewAsync();
        var page=new VacationScreen(m,f,f.Store);
        var scope=new ClayDocumentDraftOwner();
        string? during=null;
        page.AttachDraft(scope,_=>
        {
            if (m.Session.PendingWrite is { Phase:DocumentPhase.Related,EmployeeFor:202 }) during=page.Draft;
            return Task.CompletedTask;
        });
        foreach(var id in new[]{201,202,203})
            await m.Roster.ChangeAsync(m.Session,m.Today,null,Request(m,id),default);
        var result=await m.Session.ExecuteAsync(DocumentIntent.Sign,new Answers());
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        Assert.NotNull(during);
        f.ReadReplacements=visible;
        var target=new VacationScreen(await f.Editors.OpenAsync(result.Id,false,default),f,f.Store);
        target.AttachDraft(scope,_=>Task.CompletedTask);
        await target.RestoreAsync(during,default);
        Assert.True(target.View is { Unknown:true,Blocked:true });
        Assert.DoesNotContain(target.UnconfirmedInput,x=>x.Contains("№201"));
        if (visible)
        {
            Assert.Contains(target.UnconfirmedInput,x=>x.Contains("№202") && x.Contains("результат неизвестен"));
            Assert.Contains(target.UnconfirmedInput,x=>x.Contains("№203") && x.Contains("ожидает отправки"));
        }
        else
        {
            Assert.NotNull(target.Editor.Roster.Warning);
            Assert.Empty(target.Editor.Roster.Rows);
            Assert.DoesNotContain(target.UnconfirmedInput,x=>x.Contains("№202") || x.Contains("№203"));
        }
        Assert.False((await target.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal((1,1,0,2),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites,f.Attempts));
    }

    /// <summary>Доступ к списку утрачен уже после успешного показа защищённого ввода.</summary>
    [Fact]
    public async Task RevokeIndependentReadAfterReview()
    {
        var f=new VacationFixture { Lose=1 };
        var m=await f.NewAsync();
        var page=new VacationScreen(m,f,f.Store);
        var scope=new ClayDocumentDraftOwner();
        page.AttachDraft(scope,_=>Task.CompletedTask);
        await m.Roster.ChangeAsync(m.Session,m.Today,null,Request(m,202),default);
        var result=await m.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        var next=new VacationScreen(await f.Editors.OpenAsync(result.Id,false,default),f,f.Store);
        next.AttachDraft(scope,_=>Task.CompletedTask);
        await next.RestoreAsync(page.Draft,default);
        Assert.Contains(next.UnconfirmedInput,x=>x.Contains("№202"));
        f.ReadReplacements=false;
        Assert.False(await next.CheckAccessAsync(default));
        Assert.Empty(next.UnconfirmedInput);
        Assert.False((await next.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal((1,1,1,0),(f.Store.CoreWrites,f.Store.NumberCalls,f.Attempts,f.Store.SignWrites));
    }

    /// <summary>Черновик не переносит строку прежнего работника на выбранного потом.</summary>
    [Fact]
    public async Task RestoredRowsKeepOwnerAndState()
    {
        var f=new VacationFixture();
        var model=await f.NewAsync();
        var row=Request(model,201);
        await model.Roster.ChangeAsync(model.Session,model.Today,null,row,default);
        await model.SelectAsync(VacationLookup.Worker,102,default);
        var scope=new ClayDocumentDraftOwner();
        var page=new VacationScreen(model,f,f.Store);
        page.AttachDraft(scope,_=>Task.CompletedTask);
        var input=page.Draft;
        var clean=await f.Editors.OpenAsync(0,false,default);
        var restoredPage=new VacationScreen(clean,f,f.Store);
        restoredPage.AttachDraft(scope,_=>Task.CompletedTask);
        await restoredPage.RestoreAsync(input,default);
        var restored=Assert.Single(clean.Roster.Rows);
        Assert.Equal(101,restored.EmployeeId);
        Assert.Equal(row.LocalId,restored.LocalId);
        Assert.Equal(102,clean.Session.Input.Body.EmployeeId);
        Assert.False((await clean.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal(0,f.Attempts);
        Assert.Equal(0,f.Store.CoreWrites);
    }

    /// <summary>Отзыв права до подтверждения действия останавливает операцию, не выполняя пробную запись.</summary>
    [Fact]
    public async Task RightsRecheckedAfterQuestion()
    {
        var f=new VacationFixture();
        var model=await f.NewAsync();
        await model.Roster.ChangeAsync(model.Session,model.Today,null,Request(model,201),default);
        var result=await model.Session.ExecuteAsync(DocumentIntent.Sign,new Answers { BeforeAnswer=()=>f.CanReplace=false });
        Assert.False(result.Succeeded);
        Assert.Equal(0,f.Store.CoreWrites);
        Assert.Equal(0,f.Attempts);
        Assert.Equal(0,f.Store.SignWrites);
    }

    /// <summary>Задержанная автоматическая подстановка не отменяет явную очистку.</summary>
    [Fact]
    public async Task ClearDuringEmployerResolution()
    {
        var f=new VacationFixture();
        var m=await f.NewAsync();
        var hold=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeFind=id=>id==11 ? hold.Task : Task.CompletedTask;
        var changing=m.SelectAsync(VacationLookup.Worker,102,default);
        Assert.False(changing.IsCompleted);
        Assert.True(await m.SelectAsync(VacationLookup.Company,null,default));
        hold.SetResult();
        Assert.True(await changing);
        Assert.Null(m.Company);
        Assert.Null(m.Session.Input.Body.DirectorId);
        Assert.False(m.Calculating);
    }

    /// <summary>Чужая карточка, повторное скрытие удаления и потеря доступа после чтения.</summary>
    [Fact]
    public async Task AuthorityForDeletion()
    {
        var f=new VacationFixture();
        var row=f.Store.Seed(41,VacationFixture.Example,archive:new(false,false,false,true,[1],[],"Изображение сохранится."));
        var m=await f.Editors.OpenAsync(row.Id,false,default);
        var result=await m.Session.ExecuteAsync(DocumentIntent.DeleteForm,new Answers { BeforeAnswer=()=>f.Store.ForbidDelete=true });
        Assert.False(result.Succeeded);
        Assert.Equal(0,f.Store.Deletes);
        f.Store.HiddenId=41;
        await Assert.ThrowsAsync<DocumentRuleException>(()=>f.Editors.OpenAsync(41,false,default));
    }
}
