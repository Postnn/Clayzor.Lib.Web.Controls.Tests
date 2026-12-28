using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Конкурирующие действия в одном окне и в разных вкладках.</summary>
public sealed class VacationConcurrencyTests
{
    /// <summary>Смена вида не отменяет ввод числа и не возвращается старый вид.</summary>
    [Fact]
    public async Task KindDuringCalendar()
    {
        var f=new VacationFixture();
        var m=await f.NewAsync();
        var delay=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeCalendar=()=>delay.Task;
        var pending=m.PeriodAsync(PeriodChange.Days,null,14,default);
        Assert.True(await m.SelectAsync(VacationLookup.Kind,3,default));
        delay.SetResult();
        await pending;
        Assert.Equal(14,m.Session.Input.Body.Days);
        Assert.Equal(3,m.Session.Input.Body.KindId);
        Assert.Equal(new DateOnly(2027,3,14),m.Session.Input.Body.Last);
        Assert.Equal(new DateOnly(2027,3,15),m.ReturnDay);
        Assert.False(m.Calculating);
    }

    /// <summary>Поздний работник не затирает введённый срок.</summary>
    [Fact]
    public async Task DaysDuringWorker()
    {
        var f=new VacationFixture();
        var m=await f.NewAsync();
        var delay=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeFind=id=>id==102?delay.Task:Task.CompletedTask;
        var pending=m.SelectAsync(VacationLookup.Worker,102,default);
        await m.PeriodAsync(PeriodChange.Days,null,14,default);
        delay.SetResult();
        Assert.True(await pending);
        Assert.Equal(102,m.Session.Input.Body.EmployeeId);
        Assert.Equal(14,m.Session.Input.Body.Days);
        Assert.Equal(new DateOnly(2027,3,14),m.Session.Input.Body.Last);
        Assert.Equal(11,m.Session.Input.Body.OrganisationId);
        Assert.Equal(91,m.Session.Input.Body.DirectorId);
        Assert.False(m.Calculating);
    }

    /// <summary>Недоступный сотрудник не оставляет персональные данные предыдущего.</summary>
    [Fact]
    public async Task InvalidWorkerClearsDependencies()
    {
        var m=await new VacationFixture().NewAsync();
        await Assert.ThrowsAsync<DocumentRuleException>(()=>m.SelectAsync(VacationLookup.Worker,103,default));
        Assert.Null(m.Session.Input.Body.PersonId);
        Assert.Null(m.Company);
        Assert.Null(m.Director);
        Assert.Null(m.Worker);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
    }

    /// <summary>Другая вкладка создала строку после загрузки. Нельзя укоротить отпуск поверх неё.</summary>
    [Fact]
    public async Task ExternalReplacementBeforeApply()
    {
        var f=new VacationFixture();
        var a=await f.Editors.OpenAsync(31,false,default);
        var b=await f.Editors.OpenAsync(31,false,default);
        var row=VacationReplacement.New(b.Session.Input.Body,new VacationOption { Id=201,Name="Заместитель" },"Тест",b.Today);
        await b.Roster.ChangeAsync(b.Session,b.Today,null,row,default);
        await a.PeriodAsync(PeriodChange.Last,new(2027,3,5),null,default);
        Assert.Equal(DocumentOutcome.Conflict,(await a.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        Assert.Equal(0,f.Store.CoreWrites);
        Assert.Equal(1,f.ReplacementWrites);
        Assert.Equal(new DateOnly(2027,3,5),a.Session.Input.Body.Last);
    }
}
