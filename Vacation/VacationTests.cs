using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Примеры календаря, каскадов и связанных изменений с проверкой получателя.</summary>
public class VacationTests
{
    /// <summary>Високосный год, повтор праздника, выходной, ручная граница и рабочая суббота.</summary>
    [Fact]
    public async Task HolidayBoundaries()
    {
        var source=new VacationFixture();
        var body=new VacationBody(First:new(2028,2,26),Last:new(2028,3,1));
        Task<VacationPeriod> Read(VacationBody b,PeriodChange action) =>
            VacationPeriod.CalculateAsync(source,188,b,action,default);
        var counted=await Read(body,PeriodChange.Last);
        Assert.Equal(3,counted.Body.Days);
        Assert.Equal(new DateOnly(2028,3,3),counted.ReturnDay);
        Assert.Equal(body.Last,(await Read(body with { Days=3,Last=null },PeriodChange.Days)).Body.Last);
        var explicitEnd=await Read(body with { Last=new(2028,2,29) },PeriodChange.Last);
        Assert.Equal(2,explicitEnd.Body.Days);
        Assert.Equal(new DateOnly(2028,2,29),explicitEnd.Body.Last);
        Assert.Equal(new DateOnly(2028,2,28),(await Read(explicitEnd.Body,PeriodChange.Days)).Body.Last);
        Assert.Equal(new DateOnly(2027,2,20),await source.WorkdayAsync(188,new(2027,2,20),default));
        var cleared=await Read(counted.Body with { Last=null },PeriodChange.Last);
        Assert.Null(cleared.Body.Last);
        Assert.Null(cleared.Body.Days);
        Assert.Null(cleared.ReturnDay);
        Assert.Equal(new DateOnly(2028,3,1),(await Read(body with { Last=null,Days=3 },PeriodChange.Company)).Body.Last);
        var single=await Read(body with { First=new(2028,3,1),Last=new(2028,2,29) },PeriodChange.Last);
        Assert.Equal(single.Body.First,single.Body.Last);
        Assert.Equal(0,single.Body.Days);
        Assert.Null(single.ReturnDay);
        foreach (var n in new[]{0,1096})
            await Assert.ThrowsAsync<DocumentRuleException>(()=>Read(body with { Days=n },PeriodChange.Days));
        foreach (var n in new[]{1,1095})
            Assert.Equal(n,(await Read((await Read(body with { Days=n },PeriodChange.Days)).Body,PeriodChange.Last)).Body.Days);
        foreach (var raw in new[]{"1,1","2.5","-1","0","1096","2147483648"}) Assert.False(VacationPeriod.TryDays(raw,out _));
        await Assert.ThrowsAsync<DocumentRuleException>(()=>Read(body with { First=DateOnly.MaxValue,Days=1 },PeriodChange.Days));
        source.HolidayFailure=true;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Read(body,PeriodChange.Last));
    }

    /// <summary>Отдельные пространства кодов, тексты и вид отпуска.</summary>
    [Fact]
    public async Task BindingsAndDefaults()
    {
        var fixture=new VacationFixture();
        var session=await fixture.Editors.OpenAsync(0,false,default);
        Assert.False(session.Session.Modified);
        Assert.Equal(101,session.Session.Input.Body.EmployeeId);
        Assert.Equal(111,session.Session.Input.Body.PersonId);
        Assert.Equal(11,session.Session.Input.Body.OrganisationId);
        Assert.Equal(91,session.Session.Input.Body.DirectorId);
        var example=VacationFixture.Example;
        var map=session.Session.Fields;
        var vector=map.Write(example,DocumentValues.Empty);
        Assert.Equal(101,vector["КодСотрудника1"]);
        Assert.Equal(111,vector["КодЛица3"]);
        Assert.Equal(11,vector["КодЛица1"]);
        Assert.Equal(91,vector["КодЛица2"]);
        Assert.Equal(1,vector["Int1"]);
        Assert.Equal(10,vector["Int2"]);
        Assert.Equal(example,map.Read(vector));
        Assert.DoesNotContain(1479,map.Missing(example with { PersonId=null }));
        Assert.Throws<DocumentRuleException>(()=>VacationFixture.Definition.Map.Resolve(
            VacationFixture.Contract.Fields.Select(x=>x.Id==1479?x with{Required=true}:x)));
        Assert.Throws<DocumentRuleException>(()=>VacationFixture.Definition.Map.Resolve(
            VacationFixture.Contract.Fields.Select(x=>x.Id==1276?x with{Size=12}:x)));
        Assert.Equal("Ежегодный [оплачиваемый]",VacationDefinition.KindCaption(true,"Ежегодный","Annual","оплачиваемый"));
        Assert.Equal("Annual",VacationDefinition.KindCaption(false,"Ежегодный","Annual","оплачиваемый"));
        Assert.Equal("Иванова А. В. Отпуск. 01.03.2027 -",VacationDefinition.Describe("Иванова А. В.","Отпуск",example with { Last=null }));
        foreach(var status in new[]{0,1,2})
        {
            Assert.Equal(status==0,VacationDefinition.Group(null,status));
            Assert.False(VacationDefinition.Group(7,status));
        }
        Assert.True(await session.SelectAsync(VacationLookup.Kind,4,default));
        Assert.True(await session.SelectAsync(VacationLookup.Worker,102,default));
        Assert.Null(session.Session.Input.Body.KindId);
        Assert.True(await session.SelectAsync(VacationLookup.Worker,null,default));
        Assert.Null(session.Session.Input.Body.PersonId);
        Assert.Null(session.Company);
        Assert.Null(session.Director);
        Assert.False(VacationDefinition.CanUseKind(4,null));
        await Assert.ThrowsAsync<DocumentRuleException>(()=>session.SelectAsync(VacationLookup.Worker,103,default));
        await session.SelectAsync(VacationLookup.Worker,105,default);
        Assert.Null(session.Company);
        await session.SelectAsync(VacationLookup.Company,12,default);
        Assert.Null(session.Director);
        var history=await fixture.Editors.OpenAsync(34,false,default);
        Assert.Equal(12,history.Company!.Id);
        Assert.Equal(3,history.Worker!.Status);
        Assert.False(history.Session.Modified);
        var group=await fixture.Editors.OpenAsync(36,false,default);
        var result=await group.Session.ExecuteAsync(DocumentIntent.Sign,new Answers());
        Assert.False(result.Succeeded);
        Assert.Equal(0,fixture.Store.SignWrites);
    }

    /// <summary>Поздний ответ A не меняет B, последующий ввод и очистка применяются.</summary>
    [Fact]
    public async Task DelayedSelectionAndCalendar()
    {
        var f=new VacationFixture();
        var m=await f.NewAsync();
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeFind=id=>id==101 ? gate.Task : Task.CompletedTask;
        var old=m.SelectAsync(VacationLookup.Worker,101,default);
        Assert.False(old.IsCompleted);
        Assert.True(await m.SelectAsync(VacationLookup.Worker,102,default));
        Assert.Equal(102,m.Worker!.Id);
        gate.SetResult();
        Assert.False(await old);
        Assert.Equal(102,m.Session.Input.Body.EmployeeId);
        var delay=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeCalendar=()=>delay.Task;
        var first=m.PeriodAsync(PeriodChange.Days,null,14,default);
        Assert.False(first.IsCompleted);
        Assert.Null(m.ReturnDay);
        f.BeforeCalendar=null;
        await m.PeriodAsync(PeriodChange.Days,null,5,default);
        delay.SetResult();
        await first;
        Assert.Equal(5,m.Session.Input.Body.Days);
        Assert.Equal(new DateOnly(2027,3,5),m.Session.Input.Body.Last);
        await m.PeriodAsync(PeriodChange.Last,null,null,default);
        Assert.Null(m.ReturnDay);
    }

    private static VacationReplacement Row(VacationEditor model,int deputy) =>
        VacationReplacement.New(model.Session.Input.Body,new VacationOption { Id=deputy,Name="Кандидат "+deputy },model.Kind!.Name,model.Today);

    /// <summary>Исключительная граница БД и особый случай сегодняшней даты.</summary>
    [Fact]
    public void DeputyPeriod()
    {
        var now=new DateOnly(2027,2,1);
        var deputy=new VacationOption { Id=202,Name="Сотрудник" };
        foreach(var delta in new[]{-1,0,1})
        {
            var owner=VacationFixture.Example with { First=now.AddDays(delta),Last=now.AddDays(45) };
            var row=VacationReplacement.New(owner,deputy,"Причина",now);
            Assert.Equal(now.AddDays(1),row.First);
            Assert.Equal(now.AddDays(30),row.Last);
            Assert.Equal(row.Last.AddDays(1),row.Until);
            row.Validate(owner,now);
            Assert.Throws<DocumentRuleException>(()=>(row with { Last=row.Last.AddDays(1) }).Validate(owner,now));
            Assert.Throws<DocumentRuleException>(()=>(row with { DeputyId=101 }).Validate(owner,now));
        }
        var same=VacationReplacement.New(VacationFixture.Example with { First=now,Last=now },deputy,"Причина",now);
        Assert.Equal(now,same.Last);
        Assert.Equal(now,same.First);
    }

    /// <summary>Сбой второй строки не повторяет ни создание, ни первую строку и не подписывает неполный документ.</summary>
    [Theory]
    [InlineData("reject")]
    [InlineData("unknown")]
    [InlineData("missing")]
    public async Task PartialCommit(string mode)
    {
        var f=new VacationFixture();
        var m=await f.NewAsync();
        foreach (var deputy in new[]{201,202,203}) await m.Roster.ChangeAsync(m.Session,m.Today,null,Row(m,deputy),default);
        m.Description("Ручной текст");
        await m.SelectAsync(VacationLookup.Kind,3,default);
        Assert.Equal("Ручной текст",m.Session.Input.Header.Description);
        Assert.All(m.Roster.Rows,x=>Assert.Contains("[по заявлению]",x.Notes));
        Assert.Equal(0,f.Attempts);
        if (mode=="reject") f.Reject=2;
        if (mode=="unknown") f.Lose=2;
        if (mode=="missing") f.MissingKey=2;
        var answer=new Answers();
        var result=await m.Session.ExecuteAsync(DocumentIntent.Sign,answer);
        Assert.Equal(mode=="reject"?DocumentOutcome.Partial:DocumentOutcome.Unknown,result.Outcome);
        Assert.True(result.Id>0 && result.CoreSaved);
        Assert.Equal(1,f.Store.CoreWrites);
        Assert.Equal(1,f.Store.NumberCalls);
        Assert.Equal(0,f.Store.SignWrites);
        Assert.Equal(2,f.Attempts);
        var first=m.Roster.Rows.Single(x=>x.DeputyId==201);
        var second=m.Roster.Rows.Single(x=>x.DeputyId==202);
        Assert.Equal(ReplacementState.Saved,first.State);
        Assert.Equal(ReplacementState.Pending,m.Roster.Rows.Single(x=>x.DeputyId==203).State);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.Ok,answer)).Succeeded);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.Sign,answer)).Succeeded);
        Assert.Equal(2,f.Attempts);
        await f.Editors.OpenAsync(result.Id,true,default);
        await f.Editors.OpenAsync(result.Id,false,default);
        Assert.Equal(2,f.Attempts);
        if (mode!="reject") return;
        await m.Roster.ChangeAsync(m.Session,m.Today,second,second with { Last=second.First },default);
        Assert.True((await m.Session.ExecuteAsync(DocumentIntent.Apply,answer)).Succeeded);
        Assert.Equal(4,f.Attempts);
        Assert.Equal(1,f.Store.CoreWrites);
        Assert.Equal(3,f.ReplacementWrites);
        var fresh=await f.Editors.OpenAsync(result.Id,false,default);
        Assert.Equal(3,fresh.Roster.Rows.Count());
        Assert.Equal(first.Id,fresh.Roster.Rows.Single(x=>x.DeputyId==201).Id);
        Assert.Equal(0,f.Store.SignWrites);
    }

    /// <summary>Смена сотрудника или скрытие области не переназначает и не отменяет черновую строку.</summary>
    [Fact]
    public async Task PendingRowsKeepOwner()
    {
        var f=new VacationFixture();
        var m=await f.NewAsync();
        await m.Roster.ChangeAsync(m.Session,m.Today,null,Row(m,201),default);
        await m.SelectAsync(VacationLookup.Worker,102,default);
        Assert.Equal(101,Assert.Single(m.Roster.Rows).EmployeeId);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        await m.PeriodAsync(PeriodChange.Last,null,null,default);
        Assert.True(m.ShowReplacements);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal(0,f.Store.CoreWrites);
        Assert.Equal(0,f.Attempts);
    }
}
