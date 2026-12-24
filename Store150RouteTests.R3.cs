using Bunit;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class Store150RouteTests
{
    /// <summary>Employee всё время возвращает 54. Меняется только подтверждение исходного principal.</summary>
    [Theory, InlineData("same"), InlineData("unauthenticated"), InlineData("empty"), InlineData("different")]
    public async Task PrincipalAfterSelect(string state)
    {
        await using var c=new Circuit(delaySecond:true);
        c.Input("FIRST");
        var click=c.SavedClick;
        var a=c.Find();
        Task b=Task.CompletedTask;
        try
        {
            await c.Block.Task.WaitAsync(TimeSpan.FromSeconds(6));
            Assert.Equal(["54/11/StoreSrchText=FIRST"],c.Writes);
            Assert.Equal(54,c.Actor);
            if(state=="different") c.Auth.Name="beta";
            if(state=="empty") c.Auth.Name=null;
            if(state is "unauthenticated" or "empty") c.Auth.Authenticated=false;
            c.Input("B");
            b=c.Find();
            await c.Host.InvokeAsync(()=>{});
            Assert.Single(c.Persons.CommandLog);
            Assert.Equal("B",c.Text);
        }
        finally {c.Release.TrySetResult();await Task.WhenAll(a,b).WaitAsync(TimeSpan.FromSeconds(6));}
        trace.WriteLine($"{state} employee={c.Actor}, checks={c.Checks}, writes={string.Join(",",c.Writes)}");
        Assert.Equal(54,c.Actor);
        if(state=="same")
        {
            Assert.Equal(["54/11/StoreSrchText=FIRST","54/11/StoreSrchChecked=Manager,Text","54/11/StoreSrchText=B"],c.Writes);
            Assert.Equal(2,c.Persons.CommandLog.Count);
            Assert.Contains("result-%B%",c.Host.Markup);
        }
        else
        {
            Assert.Equal(["54/11/StoreSrchText=FIRST"],c.Writes);
            c.Stopped();
            Assert.Null(c.Session.CurrentUser);
            await c.Host.InvokeAsync(()=>click.InvokeAsync());
            Assert.Single(c.Persons.CommandLog);
        }
        c.Auth.Name="alpha";
        c.Auth.Authenticated=true;
        await c.Go("clid=12");
        Assert.Equal("TWELVE",c.Text);
        Assert.Equal(54,c.Session.CurrentUser!.Id);
        await c.Find();
        Assert.Equal("%TWELVE%",c.Persons.ParameterLog.Last()["Pattern"]);
        Assert.Single(c.Writes,x=>x.EndsWith("=FIRST"));
        Assert.Equal(state=="same"?3:1,c.Writes.Count);
    }

    /// <summary>После ошибки можно повторно открыть тот же URI, успешное открытие не дублируется.</summary>
    [Theory,InlineData("employee"),InlineData("settings")]
    public async Task SameAddressRetry(string channel)
    {
        await using var c=new Circuit("clid=12",failOnce:channel,wait:false);
        c.Host.WaitForAssertion(()=>Assert.True(c.Errors.HasError));
        c.Stopped();
        Assert.Empty(c.Persons.CommandLog);
        await c.Go("clid=12");
        Assert.Equal(1,c.Events);
        Assert.Equal("TWELVE",c.Text);
        await c.Go("clid=12");
        Assert.Equal(2,c.Events);
        Assert.Equal(channel=="employee"?2:1,c.Checks);
        Assert.Equal(channel=="settings"?2:1,c.Reads.Count);
        Assert.All(c.Reads,x=>Assert.Equal("54/12",x));
        await c.Find();
        Assert.Single(c.Persons.CommandLog);
        Assert.Empty(c.Writes);
    }

    /// <summary>Поздняя ошибка 11 не сбрасывает успешно принятый адрес 12.</summary>
    [Fact]
    public async Task LateOpeningError()
    {
        await using var c=new Circuit("clid=10"){DelayFailure=true};
        await c.Find();
        try
        {
            await c.Go("clid=11");
            await c.Block.Task.WaitAsync(TimeSpan.FromSeconds(6));
            c.Stopped();
            // Старый Search не читает профиль, поэтому не ждёт gate DS_user.
            await c.Go("clid=12&Search=NEW");
            Assert.Equal("NEW",c.Text);
            await c.Find();
            Assert.Contains("result-%NEW%",c.Host.Markup);
        }
        finally { c.Release.TrySetResult(); }
        c.Host.WaitForAssertion(()=>Assert.True(c.Errors.HasError));
        await c.Go("clid=12&Search=NEW");
        Assert.Contains("result-%NEW%",c.Host.Markup);
        Assert.Equal(2,c.Persons.CommandLog.Count);
        Assert.Empty(c.Writes);
        c.Input("NEXT");
        await c.Find();
        Assert.Equal("%NEXT%",c.Persons.ParameterLog.Last()["Pattern"]);
    }
}
