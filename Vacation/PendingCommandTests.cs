using System.Collections.Immutable;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using Clayzor.Lib.Web.Controls.Components.Documents;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Отложенная смена цели, историческая строка замещения и исправления после отказов.</summary>
public sealed class PendingCommandTests
{
    private sealed class DelayedChoice : IDocumentQuestions
    {
        internal readonly TaskCompletionSource Open=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<int?> Choice=new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <inheritdoc/>
        public Task<bool> ConfirmAsync(string title,string text,CancellationToken ct)=>Task.FromResult(true);
        /// <inheritdoc/>
        public Task<int?> ChooseRepresentativeAsync(ImmutableArray<SigningPerson> candidates,CancellationToken ct)=>
            Task.FromResult<int?>(101);
        /// <inheritdoc/>
        public Task<int?> ChooseSimilarAsync(ImmutableArray<SimilarCard> candidates,CancellationToken ct)
        {
            Open.TrySetResult();
            return Choice.Task;
        }
    }

    /// <summary>Закрытие, ошибка или смена цели не продолжают сохранение и подпись.</summary>
    [Theory]
    [InlineData("changed-version")]
    [InlineData("lost-input")]
    [InlineData("failure")]
    [InlineData("cancel")]
    [InlineData("close")]
    public async Task SimilarConsentIsOneUse(string scenario)
    {
        var f=new VacationFixture();
        f.Store.DuplicateTarget=32;
        var editor=await f.NewAsync();
        var decision=new DelayedChoice();
        using var lifetime=new CancellationTokenSource();
        var command=editor.Session.ExecuteAsync(DocumentIntent.Sign,decision,lifetime.Token);
        await decision.Open.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.False(command.IsCompleted);
        Assert.Equal(DocumentOutcome.Refused,(await editor.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        if (scenario=="changed-version") f.Store.Mutate(32,doc=>doc with
            { Audit=doc.Audit with { HeaderUtc=doc.Audit.HeaderUtc!.Value.AddSeconds(1) } });
        if (scenario=="lost-input") editor.Description("Правка после открытия");
        if (scenario=="close") lifetime.Cancel();
        if (scenario=="failure") decision.Choice.SetException(new TimeoutException("Нет ответа"));
        else decision.Choice.SetResult(scenario=="cancel"?null:32);
        var result=await command;
        Assert.False(result.Succeeded);
        Assert.False(result.CoreSaved);
        Assert.False(result.SignatureSaved);
        Assert.Equal(0,result.Id);
        Assert.Equal(0,f.Store.SignWrites);
        Assert.Equal(0,f.Store.CoreWrites);
        Assert.False((await f.Store.ReadAsync(32,default)).HasForm);
        if (scenario=="lost-input") Assert.Equal("Правка после открытия",editor.Session.Input.Header.Description);
        if (scenario=="changed-version") Assert.Equal(DocumentOutcome.Conflict,result.Outcome);
    }

    /// <summary>В истории нет доступного ФИО. Положительные ключи и период не должны пропасть.</summary>
    [Fact]
    public async Task HistoricalDeputyWithoutName()
    {
        var f=new VacationFixture();
        using var script=new ScriptedConnection(new([
            Script.Rows(Script.Row(("CanSelect",true),("CanBrowse",true),("CanInsert",false),
                ("CanDelete",false),("CanUpdate",false))),
            Script.Rows(Script.Row(("CanChange",false),("Today",new DateTime(2027,2,1)))),
            Script.Rows(Script.Row(("Id",71),("DocumentId",31),("EmployeeId",101),("DeputyId",201),
                ("Name",DBNull.Value),("First",new DateTime(2027,3,1)),("Until",new DateTime(2027,3,4)),
                ("ChangedAt",new DateTime(2027,2,1)),("Notes","Основание")))
        ]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>script);
        var rows=await new SqlVacationReplacements(new(db,db,db,db,f),f.Store).ReadAsync(101,31,101,default);
        var item=Assert.Single(rows.Rows);
        Assert.Equal(71,item.Id);
        Assert.Equal(201,item.DeputyId);
        Assert.Equal(31,item.DocumentId);
        Assert.Equal(new DateOnly(2027,3,3),item.Last);
        Assert.Equal("Сотрудник недоступен",item.Name);
        Assert.False(rows.Access.Edit);
        Assert.Equal(3,script.CommandLog.Count);
        Assert.Equal(SQLQueries.TableAccess,script.CommandLog.First());
    }

    /// <summary>Начало в прошлом не может быть записано при окончании сегодня. Начало сегодня остаётся допустимым.</summary>
    [Fact]
    public void EndsToday()
    {
        var today=new DateOnly(2027,2,1);
        var employee=new VacationOption { Id=205,Name="Кандидат" };
        var body=VacationFixture.Example with { First=today.AddDays(-1),Last=today };
        var row=VacationReplacement.New(body,employee,"Тест",today);
        Assert.Equal(body.First,row.First);
        Assert.Equal(today,row.Last);
        Assert.Throws<DocumentRuleException>(()=>row.Validate(body,today));
        var corrected=VacationReplacement.New(body with { First=today },employee,"Тест",today);
        Assert.Equal(today,corrected.First);
        Assert.Equal(today,corrected.Last);
        corrected.Validate(body,today);
    }

    /// <summary>Сигналы не переносят содержимое вкладки и не достигают другого типа, ID, отправителя или снятой подписки.</summary>
    [Fact]
    public async Task OnlyOtherOpenCopiesAreNotified()
    {
        var bus=new DocumentChanges();
        var received=0;
        var others=0;
        Task Ignore() { others++;return Task.CompletedTask; }
        var me=bus.Subscribe(2353,31,Ignore);
        var peer=bus.Subscribe(2353,31,()=>{received++;return Task.CompletedTask;});
        bus.Subscribe(2353,32,Ignore);
        bus.Subscribe(12,31,Ignore);
        await bus.PublishAsync(2353,31,me);
        bus.Release(peer);
        await bus.PublishAsync(2353,31,me);
        Assert.Equal(1,received);
        Assert.Equal(0,others);
    }
}
