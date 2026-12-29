using System.Data;
using Clayzor.Lib.Entities.Documents;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>ЭФ-12. Реальный SqlDocumentStore и два адаптера. Команды остаются в управляемом DbConnection.</summary>
public sealed class WorkOrderSqlTests
{
    private static async Task<DocumentSession<WorkOrder>> CreateAsync(WorkOrderTransport wire)
    {
        Assert.IsType<SqlDocumentStore<WorkOrder>>(wire.Store);
        var page=await wire.OpenAsync();
        var input=page.Input;
        var sections=input.Sections;
        var roles=sections.Get<Assignment>("assignments").Add(new(2,42));
        var lines=sections.Get<ServiceLine>("services").Add(new(8,1m,100.05m,10m));
        page.Change(input with { Body=new("Север",400m,true),Sections=sections.With(roles).With(lines) });
        return page;
    }

    private static void AssertSingleTransaction(WorkOrderTransport wire)
    {
        var single=Assert.Single(wire.Trace.Select(x=>x.Tx).Distinct());
        Assert.Equal(IsolationLevel.Serializable,single.IsolationLevel);
        Assert.All(wire.Trace,x=>Assert.Same(single.Connection,x.Db));
        Assert.Contains(wire.Trace,x=>x.Name=="assignments.Read");
        Assert.Contains(wire.Trace,x=>x.Name=="services.Read");
        Assert.True(wire.Rechecks>0);
    }

    /// <summary>Отказ второй секции и неопределённые ответы commit и rollback. В UI нет промежуточного ключа.</summary>
    [Theory]
    [InlineData("second",false)]
    [InlineData("rollback",true)]
    [InlineData("commit",true)]
    public async Task TransactionBoundaries(string fault,bool unknown)
    {
        using var wire=new WorkOrderTransport { Fault=fault };
        var session=await CreateAsync(wire);
        var beforeSecond=-1;
        var intermediateOwner=-1;
        var provisional=false;
        wire.BeforeSecond=count=>
        {
            beforeSecond=count;
            intermediateOwner=session.Source.Id;
            provisional=session.Input.Sections.Get<Assignment>("assignments").Rows.Any(x=>x.Id!=null) || wire.Committed.Header!=null;
        };
        var accepted=0;
        var result=await session.ExecuteAsync(DocumentIntent.Apply,new Answers(),keyAccepted:_=>{accepted++;return Task.CompletedTask;});
        Assert.Equal(new[]{"header","assignments.Insert","services.Insert"},wire.Writes);
        Assert.Equal((1,0,false,0),(beforeSecond,intermediateOwner,provisional,accepted));
        AssertSingleTransaction(wire);
        Assert.Equal(unknown?DocumentOutcome.Unknown:DocumentOutcome.Refused,result.Outcome);
        Assert.False(result.CoreSaved);
        Assert.Equal(0,session.Source.Id);
        Assert.Null(session.Input.Sections.Get<Assignment>("assignments").Rows.Single().Id);
        Assert.Null(session.Input.Sections.Get<ServiceLine>("services").Rows.Single().Id);
        Assert.Equal(fault=="commit"?2:0,wire.Committed.Rows.Count);
        Assert.Equal(fault=="commit"?31:0,wire.Committed.Id);
        Assert.Equal(fault=="commit"?0:1,wire.Rollbacks);
        Assert.Equal(fault=="commit"?1:0,wire.Commits);
        var commands=wire.Trace.Count;
        wire.Fault=null;
        if (unknown)
        {
            Assert.True(session.Unknown);
            Assert.False((await session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
            Assert.Equal(commands,wire.Trace.Count);
            Assert.Equal(3,wire.Writes.Count);
        }
        else
        {
            Assert.True((await session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
            Assert.Equal(31,session.Source.Id);
            Assert.Equal(2,wire.Committed.Rows.Count);
        }
    }

    /// <summary>Проверяется соответствие двух PK, версий и адресов, чистый повтор и одна правка без шапки.</summary>
    [Fact]
    public async Task ConfirmAndReadBack()
    {
        using var wire=new WorkOrderTransport();
        var session=await CreateAsync(wire);
        var a=session.Input.Sections.Get<Assignment>("assignments").Rows.Single().LocalId;
        var b=session.Input.Sections.Get<ServiceLine>("services").Rows.Single().LocalId;
        var result=await session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.True(result.Succeeded,result.Failure?.ToString()??result.Message);
        AssertSingleTransaction(wire);
        Assert.Equal(1,wire.PostReads);
        Assert.Equal(1,wire.Commits);
        Assert.Equal((31,"А-31"),(result.Id,session.Source.Content.Header.Number));
        Assert.Equal(new[]{"header","assignments.Insert","services.Insert"},wire.Writes);
        var role=session.Source.Content.Sections.Get<Assignment>("assignments").Rows.Single();
        var service=session.Source.Content.Sections.Get<ServiceLine>("services").Rows.Single();
        Assert.Equal((a,31,(int?)7,10L),(role.LocalId,role.DocumentId,role.Id,role.Version));
        Assert.Equal((b,31,(int?)7,10L),(service.LocalId,service.DocumentId,service.Id,service.Version));
        Assert.False(session.Modified);
        wire.Trace.Clear();
        wire.Writes.Clear();
        Assert.Equal(DocumentOutcome.Unchanged,(await session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        Assert.Empty(wire.Trace);
        var next=await wire.OpenAsync(31);
        var lines=next.Input.Sections.Get<ServiceLine>("services");
        var fresh=lines.Rows.Single();
        Assert.NotEqual(b,fresh.LocalId);
        Assert.True(next.Source.SameVersion(session.Source));
        next.Change(next.Input with { Sections=next.Input.Sections.With(lines.Update(fresh.LocalId,fresh.Data with { Quantity=3m })) });
        var update=await next.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.True(update.Succeeded,update.Failure?.ToString()??update.Message);
        Assert.Equal("services.Update",Assert.Single(wire.Writes));
        AssertSingleTransaction(wire);
        var restored=await wire.OpenAsync(31);
        Assert.Equal(270.14m,WorkOrderDefinition.Total(restored.Input));
        Assert.Equal(11,restored.Input.Sections.Get<ServiceLine>("services").Rows.Single().Version);
        Assert.Equal(10,restored.Input.Sections.Get<Assignment>("assignments").Rows.Single().Version);
        Assert.Equal(session.Source.Audit,restored.Source.Audit);
        Assert.False(restored.Modified);
        var roles=restored.Input.Sections.Get<Assignment>("assignments");
        restored.Change(restored.Input with { Sections=restored.Input.Sections.With(roles.Remove(roles.Rows.Single().LocalId)) });
        wire.Fault="delete";
        Assert.False((await restored.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal(2,wire.Committed.Rows.Count);
        Assert.Equal(1,wire.Rollbacks);
    }

    /// <summary>Пропущенные и ошибочные ответы, расхождение последующего чтения откатывают шапку и позиции.</summary>
    [Theory]
    [InlineData("wrong-owner")]
    [InlineData("wrong-key")]
    [InlineData("missing")]
    [InlineData("stale")]
    public async Task InvalidReceipts(string fault)
    {
        using var wire=new WorkOrderTransport { Fault=fault };
        var session=await CreateAsync(wire);
        var result=await session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.False(result.Succeeded);
        Assert.Contains("assignments.Insert",wire.Writes);
        Assert.Equal(0,session.Source.Id);
        Assert.Equal(1,wire.Rollbacks);
        Assert.Empty(wire.Committed.Rows);
        Assert.Null(wire.Committed.Header);
    }
}
