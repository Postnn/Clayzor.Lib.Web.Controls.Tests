using System.Data.Common;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Независимая модель удаления настройки и потери подтверждения между двумя ключами.</summary>
public sealed class Store146ProfileTests(ITestOutputHelper output)
{
    private sealed class Profile(int actor, string outcome="normal")
    {
        internal readonly Dictionary<(int User,int Client,string Key),string> Table=new();
        internal readonly List<string> Attempts=[];
        internal readonly TaskCompletionSource Blocked=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Current=actor;
        private int _checks;

        internal ScriptedConnection Connection() => new(new(),false){ Respond=Respond };

        private ScriptEntry Respond(DbCommand command)
        {
            var args=command.Parameters;
            if (args.Contains("WindowsPrincipal"))
            {
                _checks++;
                if (outcome=="changed" && _checks==3)
                    return new ScriptEntry { Started=Blocked,Release=Release, ReaderFactory=()=>
                        new ScriptedDataReader([Script.Row(("КодСотрудника",Current))]) };
                return Store146Screen.Employee(Current);
            }
            if (!args.Contains("Clid")) return Script.Rows();
            var client=(int)args["Clid"].Value!;
            var user=Current;
            if (!command.CommandText.Contains("INSERT"))
            {
                var keys=args.Cast<DbParameter>().Where(x=>x.ParameterName.StartsWith("Keys"))
                    .Select(x=>(string)x.Value!).ToArray();
                Assert.NotEmpty(keys);
                return Script.Rows(keys.Select(key=>
                {
                    var inherited=Table.GetValueOrDefault((user,0,key)) ?? (key switch
                    {
                        "StoreSrchChecked"=>"Text","StoreSrchText"=>"DEFAULT",_=>null
                    });
                    return Script.Row(("Name",key),("Value",Table.GetValueOrDefault((user,client,key)) ?? inherited),
                        ("Inherited",inherited));
                }).ToArray());
            }
            var name=(string)args["Name"].Value!;
            var value=(string)args["Value"].Value!;
            Attempts.Add($"{user}/{client}/{name}={value}");
            var second=Attempts.Count==2 && outcome!="normal";
            return new ScriptEntry
            {
                Started=second?Blocked:null,Release=second?Release:null,
                SetNonQueryOutputs=_=>
                {
                    if (second && outcome=="denied") throw SqlExceptionFactory.Create(547,"denied");
                    if (value.Length==0) Table.Remove((user,client,name));
                    else Table[(user,client,name)]=value;
                    if (second && outcome=="lost") throw SqlExceptionFactory.Create(547,"lost acknowledgement");
                }
            };
        }

        internal Store146Screen Open(int client, bool selection=false) =>
            new($"clid={client}"+(selection?"&return=1":""),Connection(),new ScriptedConnection(new(),false)
            {
                Respond=_=>Script.Rows(Script.Row(("Id",307),("Name","Проверка"),("Total",1)))
            });
    }

    /// <summary>Снятие последнего флага не должно незаметно вернуть общий текст.</summary>
    [Theory, InlineData(true),InlineData(false)]
    public async Task ClearAndReopen(bool last)
    {
        var p=new Profile(54);
        p.Table[(54,0,"StoreSrchText")]="COMMON";
        p.Table[(54,11,"StoreSrchText")]="LOCAL";
        p.Table[(54,11,"StoreSrchChecked")]=last?"Text":"Manager,Text";
        p.Table[(54,11,"StoreSrchManager")]="321";
        await using (var page=p.Open(11))
        {
            Assert.Equal("LOCAL",page.Text);
            page.Input("");
            await page.BeginFind();
            Assert.DoesNotContain(" LIKE ",page.Persons.CommandLog.Single());
            Assert.Equal(last,page.Page.Markup.Contains("только в этом окне"));
        }
        Assert.Equal(last ? Array.Empty<string>() : new[]{"54/11/StoreSrchChecked=Manager","54/11/StoreSrchText="},p.Attempts.ToArray());
        var local=last?"LOCAL":"";
        foreach (var (actor,client,text) in new[]{(54,11,local),(54,12,"COMMON"),(54,11,local),(87,11,"DEFAULT")})
        {
            p.Current=actor;
            await using var reopened=p.Open(client);
            Assert.Equal(text,reopened.Text);
            reopened.Find();
            Assert.Equal(text!="",reopened.Persons.CommandLog.Single().Contains(" LIKE "));
            output.WriteLine($"open {actor}/{client} => '{reopened.Text}'");
        }
        p.Current=54;
        await using var choice=p.Open(11,true);
        Assert.Empty(choice.Page.FindAll(Store146Screen.Form));
        Assert.Empty(choice.Persons.CommandLog);
        using var users=p.Connection();
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>users);
        var selection=new StorePreferenceSession(new StorePreferences(db,new(){Id=54},()=>Task.FromResult<string?>("fixture")));
        p.Table[(54,11,"StoreSrchFields")]="Valid";
        await selection.OpenAsync(new(54,11,true));
        Assert.Equal("Valid",Assert.Single(selection.Values).Value);
        selection.Edit("StoreSrchText","selection");
        await selection.PageCloseAsync();
        Assert.Equal(last?0:2,p.Attempts.Count);
        output.WriteLine("writes "+string.Join(" -> ",p.Attempts));
    }

    /// <summary>Смена CLID в момент второй проверки прав либо после отправки второго INSERT.</summary>
    [Theory,InlineData("changed"),InlineData("denied"),InlineData("lost"),InlineData("success")]
    public async Task SecondKey(string outcome)
    {
        var p=new Profile(54,outcome);
        p.Table[(54,11,"StoreSrchChecked")]="Manager";
        p.Table[(54,11,"StoreSrchManager")]="321";
        p.Table[(54,12,"StoreSrchText")]="TWELVE";
        await using var page=p.Open(11);
        Assert.Equal("",page.Text);
        page.Input("FIRST");
        var pending=page.BeginFind();
        try
        {
            await p.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("FIRST",p.Table[(54,11,"StoreSrchText")]);
            Assert.Equal("Manager",p.Table[(54,11,"StoreSrchChecked")]);
            if (outcome=="changed") p.Current=87;
            page.Nav.NavigateTo("http://localhost/Search?clid=12");
            page.Page.Render();
            Assert.Empty(page.Page.FindAll(Store146Screen.Form));
            Assert.Equal(outcome=="changed"?1:2,p.Attempts.Count);
        }
        finally
        {
            p.Release.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        if (outcome!="changed")
        {
            Assert.Equal("TWELVE",page.Text);
            page.Input("NEXT");
            await page.BeginFind();
            Assert.Equal("NEXT",p.Table[(54,12,"StoreSrchText")]);
        }
        else
        {
            Assert.DoesNotContain(p.Attempts,x=>x.StartsWith("87/"));
            await using var other=p.Open(12);
            Assert.Equal("DEFAULT",other.Text);
            other.Find();
            Assert.Single(other.Persons.CommandLog);
        }
        p.Current=54;
        await using var reopened=p.Open(11);
        var applied=outcome is "success" or "lost";
        Assert.Equal(applied?"FIRST":"",reopened.Text);
        reopened.Find();
        Assert.Equal(applied,reopened.Persons.CommandLog.Single().Contains(" LIKE "));
        Assert.Equal(outcome=="changed"?new[]{"54/11/StoreSrchText=FIRST"}:
            new[]{"54/11/StoreSrchText=FIRST","54/11/StoreSrchChecked=Manager,Text","54/12/StoreSrchText=NEXT"},p.Attempts.ToArray());
        output.WriteLine($"{outcome}: {string.Join(" -> ",p.Attempts)}; reopen 11 '{reopened.Text}'");
    }

    /// <summary>Повтор закрытия при ожидающем втором ключе и после неизвестного результата не дублирует запись.</summary>
    [Theory,InlineData("lost"),InlineData("denied"),InlineData("success")]
    public async Task DuplicateClose(string outcome)
    {
        var p=new Profile(54,outcome);
        using var users=p.Connection();
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>users);
        var session=new StorePreferenceSession(new StorePreferences(db,new(){Id=54},()=>Task.FromResult<string?>("fixture")));
        await session.OpenAsync(new(54,11,false));
        session.Edit("StoreSrchText","ONE");
        session.Edit("StoreSrchResults","13");
        var closing=session.PageCloseAsync();
        try
        {
            await p.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await session.PageCloseAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>session.OpenAsync(new(54,12,false)));
            Assert.Equal(2,p.Attempts.Count);
        }
        finally { p.Release.TrySetResult(); }
        if (outcome=="success") await closing;
        else await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>closing);
        await session.PageCloseAsync();
        Assert.Equal(new[]{"54/11/StoreSrchText=ONE","54/11/StoreSrchResults=13"},p.Attempts.ToArray());
        await using var next=p.Open(11);
        Assert.Equal("ONE",next.Text);
        next.Find();
        Assert.Equal(outcome=="denied"?50L:13L,next.Persons.ParameterLog.Single()["Finish"]);
        output.WriteLine($"{outcome}: {string.Join(" -> ",p.Attempts)}; size {next.Persons.ParameterLog.Single()["Finish"]}");
    }
}
