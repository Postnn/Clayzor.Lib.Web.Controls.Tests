using System.Text.Json;
using Bunit;
using Kesco.App.Web.Stores.Services;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Прямой текст и режимы двух семейств, от холодного URL до обеих команд.</summary>
public sealed class Store152MixedTests(ITestOutputHelper trace)
{
    private static StoreSearchEntry Parse(string query) =>
        StoreSearchEntry.Parse(new Uri("http://localhost/Search?"+query));

    private async Task<(string? Input,string Markup,int Users,int Persons)> Run(string query)
    {
        StoreSearchEntry? parsed=null;
        string? rejection=null;
        try { parsed=Parse(query); }
        catch(FormatException ex) { rejection=ex.Message; }
        using var users=new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows(),Script.Rows()]),false);
        using var db=new ScriptedConnection(new([Script.Rows()]),false);
        await using var view=new Store146Screen(query,users,db);
        var field=view.Page.FindAll(Store146Screen.Field).SingleOrDefault();
        var input=field?.GetAttribute("value");
        var mode=view.Page.FindAll("details").Select(x=>x.TextContent.Trim()).ToArray();
        if(field!=null) await view.BeginFind();
        static object[] Log(ScriptedConnection channel) => channel.CommandLog.Select((sql,i)=>
            (object)new { sql,args=channel.ParameterLog[i].ToDictionary(x=>x.Key,x=>x.Key=="WindowsPrincipal"?(object)"synthetic":x.Value) }).ToArray();
        trace.WriteLine("MIX "+JsonSerializer.Serialize(new{query,rejection,parsed=parsed?.Filter.Text,
            keys=parsed?.Conditions.Where(x=>x.Applied).Select(x=>x.Key),
            input,mode,button=view.Page.FindAll(Store146Screen.Button).Count,users=Log(users),persons=Log(db)}));
        return (input,view.Page.Markup,users.CommandLog.Count,db.CommandLog.Count);
    }

    /// <summary>Ни совпадение значений, ни отдельное совпадение ID не позволяют потерять Search.</summary>
    [Theory, InlineData("pear",23,false), InlineData("pear",24,false),
        InlineData("pear",23,true),InlineData("pear",24,true),
        InlineData("211",23,false),InlineData("211",24,true)]
    public async Task ColdConflict(string text,int mode,bool same)
    {
        var query=$"Search={text}&StoreSrchTextMode={mode}"+(same?"&StoreSrchText="+text:"");
        var result=await Run(query);
        var error=Assert.Throws<FormatException>(()=>Parse(query));
        foreach(var message in new[]{result.Markup,error.Message})
        {
            Assert.Contains("Search",message);
            Assert.Contains("StoreSrchTextMode",message);
            Assert.DoesNotContain(text,message);
            Assert.DoesNotContain("SearchMode",message);
        }
        Assert.Null(result.Input);
        Assert.Equal((0,0),(result.Users,result.Persons));
    }

    /// <summary>Регистр, экранирование и ведущие нули не обходят проверку.</summary>
    [Theory,InlineData("sEaRcH=pear&storesrchtextmode=023"),InlineData("Search=pear&StoreSrchTextMode=%32%34")]
    public void Normalized(string query) => Assert.Throws<FormatException>(()=>Parse(query));

    /// <summary>Обычные режимы, равные прямые значения и подсказки не снимают условие.</summary>
    [Theory,InlineData("Search=pear","pear",11),
        InlineData("Search=211","211",11),
        InlineData("Search=pear&StoreSrchText=pear","pear",11),
        InlineData("Search=pear&StoreSrchTextMode=11","pear",11),
        InlineData("Search=pear&StoreSrchTextMode=21","pear",21),
        InlineData("Search=pear&StoreHowSearch=0","pear",17),
        InlineData("Search=pear&StoreHowSearch=1","pear",15),
        InlineData("Search=pear&_StoreSrchTextMode=23","pear",11),
        InlineData("Search=pear&_Search=plum&_StoreSrchText=plum","pear",11),
        InlineData("StoreSrchText=pear&_Search=plum&_StoreSrchText=plum","pear",11),
        InlineData("Search=&_Search=pear","",11),
        InlineData("Search=&StoreSrchTextMode=23","",23),
        InlineData("StoreSrchTextMode=23","",23),
        InlineData("StoreSrchTextMode=24","",24),
        InlineData("StoreSrchText=&StoreSrchTextMode=24","",24)]
    public async Task Compatible(string query,string value,int mode)
    {
        var result=await Run(query);
        var parsed=Parse(query);
        Assert.Equal(value,result.Input);
        Assert.Equal(1,result.Persons);
        Assert.Equal(value,parsed.Filter.Text!.Value);
        Assert.Equal(mode,parsed.Filter.Text.Mode);
        Assert.DoesNotContain(parsed.Conditions,x=>x.Key=="SearchMode");
        if(query.Contains("&StoreSrchTextMode="))
            Assert.Contains(parsed.Conditions,x=>x.Key=="StoreSrchTextMode" && x.Applied);
    }

    /// <summary>Разные прямые значения, пустой вход и отсутствие ключа.</summary>
    [Fact]
    public async Task Distinct()
    {
        Assert.Null(Parse("").Filter.Text);
        var refused=await Run("Search=pear&StoreSrchText=plum");
        Assert.Equal((0,0),(refused.Users,refused.Persons));
        Assert.Contains("StoreSrchText",refused.Markup);
        Assert.DoesNotContain("plum",refused.Markup);
    }
}

public sealed partial class Store150RouteTests
{
    /// <summary>Старое событие после смены адреса не вызывает запрос при конфликте.</summary>
    [Theory, InlineData(23),InlineData(24)]
    public async Task Store152MixedNavigation(int mode)
    {
        await using var c=new Circuit();
        await c.Find();
        var stale=c.SavedClick;
        await c.Go($"Search=pear&StoreSrchTextMode={mode}&StoreSrchText=pear");
        c.Stopped();
        Assert.Contains("Search",c.Host.Markup);
        Assert.Contains("StoreSrchTextMode",c.Host.Markup);
        Assert.DoesNotContain("pear",c.Host.Markup);
        await c.Host.InvokeAsync(()=>stale.InvokeAsync());
        Assert.Single(c.Persons.CommandLog);
        Assert.Single(c.Reads);
        Assert.Equal(1,c.Checks);
        Assert.Empty(c.Writes);
        await c.Go("Search=pear&StoreSrchText=pear");
        await c.Find();
        Assert.Equal("%pear%",c.Persons.ParameterLog.Last()["Pattern"]);
        Assert.Equal(2,c.Persons.CommandLog.Count);
        Assert.Empty(c.Writes);
    }
}
