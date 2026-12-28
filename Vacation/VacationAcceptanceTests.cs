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
        await restored.RestoreAsync(draft,default);
        Assert.Equal(2,f.Attempts);
        var b=reopened.Roster.Rows.Single(x=>x.LocalId==previous.Single(y=>y.DeputyId==202).LocalId && x.Id==null);
        Assert.Equal(uncertain?ReplacementState.Unknown:ReplacementState.Rejected,b.State);
        Assert.Contains(reopened.Roster.Rows,x=>x.DeputyId==203 && x.State==ReplacementState.Pending);
        Assert.False((await reopened.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal(2,f.Attempts);
        if (!uncertain)
        {
            await reopened.Roster.ChangeAsync(reopened.Session,reopened.Today,b,b with { Last=b.Last.AddDays(-1) },default);
            Assert.True((await reopened.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
            Assert.Equal(3,f.ReplacementWrites);
            Assert.Equal(4,f.Attempts);
            Assert.Equal(1,f.Store.NumberCalls);
        }
        Assert.Equal(1,f.Store.CoreWrites);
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
        var input=new VacationScreen(model,f,f.Store).Draft;
        var clean=await f.Editors.OpenAsync(0,false,default);
        await new VacationScreen(clean,f,f.Store).RestoreAsync(input,default);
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
