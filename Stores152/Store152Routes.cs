using Bunit;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class Store150RouteTests
{
    /// <summary>Конфликт не запускает SQL и не допускает старую команду.</summary>
    [Fact]
    public async Task Store152Navigation()
    {
        await using var c=new Circuit();
        await c.Find();
        var sent=c.SavedClick;
        await c.Go("Search=pear&StoreSrchText=plum");
        c.Stopped();
        Assert.Contains("Search",c.Host.Markup);
        Assert.Contains("StoreSrchText",c.Host.Markup);
        Assert.DoesNotContain("pear",c.Host.Markup);
        Assert.DoesNotContain("plum",c.Host.Markup);
        await c.Host.InvokeAsync(()=>sent.InvokeAsync());
        Assert.Single(c.Persons.CommandLog);
        Assert.Single(c.Reads);
        Assert.Equal(1,c.Checks);
        Assert.Empty(c.Writes);
        await c.Go("clid=12");
        Assert.Equal("TWELVE",c.Text);
        await c.Find();
        Assert.Equal("%TWELVE%",c.Persons.ParameterLog.Last()["Pattern"]);
    }
}
