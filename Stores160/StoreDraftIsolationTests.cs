using System.Security.Claims;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>S22-03. Два независимых контекста и задержанные ответы регистрации карточки.</summary>
public sealed class StoreDraftIsolationTests
{
    private const string Register = "clayDraftStore.register";
    private const string Save = "clayDraftStore.saveTyped";
    private const string Unregister = "clayDraftStore.unregister";

    private sealed class Clock : TimeProvider
    {
        internal long Now;
        /// <inheritdoc/>
        public override long TimestampFrequency=>TimeSpan.TicksPerSecond;
        /// <inheritdoc/>
        public override long GetTimestamp()=>Now;
    }

    private sealed class Identity(int id) : AuthenticationStateProvider
    {
        /// <inheritdoc/>
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, $"FIXTURE\\actor{id}")], "test"))));
    }

    private static ScriptedConnection Database() => new(new(), false)
    {
        Respond = cmd => cmd.CommandText.Contains("DATEADD")
            ? StoreWriteTests.Row((int)cmd.Parameters["Id"].Value!)
            : cmd.CommandText.Contains("КорневойРесурс")
                ? Script.Rows(Script.Row(("Id",21),("Root",4),("Name","Тип"))) : Script.Rows()
    };

    private static string Url(int id) => $"http://localhost/Store.aspx?id={id}&clid=17";
    private static string? Value(IRenderedComponent<StoreEditor> page) =>
        page.Find("#store-name").GetAttribute("value");

    private static string Snapshot(int id,string name) => JsonSerializer.Serialize(new
    {
        Card = StoreWriteTests.Card with { Id=id, Name=name },
        Original = StoreWriteTests.Card with { Id=id },
        Reports = Array.Empty<int>(), Visible = Array.Empty<int>(), Included = Array.Empty<int>()
    });

    private static void CheckSaved(BunitContext context,string handle,int id,string text)
    {
        var call = context.JSInterop.Invocations[Save].Last();
        Assert.Equal(handle, call.Arguments[0]);
        using var snapshot = JsonDocument.Parse(Assert.IsType<string>(call.Arguments[1]));
        var card = snapshot.RootElement.GetProperty("Card");
        Assert.Equal(id, card.GetProperty("Id").GetInt32());
        Assert.Equal(text, card.GetProperty("Name").GetString());
    }

    /// <summary>Один склад, разные подключения сотрудника и независимые документы.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task TwoSessions(bool drafts)
    {
        var clock=new Clock();
        var registry = new ClayProcessPresenceRegistry(clock,new ClayPresenceOptions());
        clock.Now=TimeSpan.FromMinutes(2).Ticks;
        await using var a = new BunitContext();
        await using var b = new BunitContext();
        using var dbA = Database();
        using var dbB = Database();
        async Task<IRenderedComponent<StoreEditor>> Open(BunitContext context,int actor,ScriptedConnection db)
        {
            var nav = new FakeNavigationManager();
            nav.NavigateTo(Url(42));
            var users = new ScriptedConnection(new(),false) { Respond = cmd =>
            {
                if (!cmd.Parameters.Contains("WindowsPrincipal")) return Script.Rows();
                Assert.Equal($"FIXTURE\\actor{actor}",cmd.Parameters["WindowsPrincipal"].Value);
                return Store146Screen.Employee(actor);
            }};
            StoreActionTests.Setup(context,nav,db,drafts:drafts,configure:services=>
            {
                services.AddSingleton<AuthenticationStateProvider>(new Identity(actor));
                services.AddSingleton<IClayPresenceRegistry>(registry);
                services.AddClayEntityPresence();
                services.AddKeyedSingleton("DS_user",new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>users));
            });
            var circuit=context.Services.GetServices<CircuitHandler>().OfType<ClayPresenceCircuit>().Single();
            await circuit.OnConnectionUpAsync(null!, default);
            context.JSInterop.Setup<ClayDraftRestore>(Register, call=>
                Equals(call.Arguments[0],"Stores.Card") && Equals(call.Arguments[1],"42") &&
                Equals(call.Arguments[2],actor.ToString())).SetResult(new("h"+actor,true,1,Snapshot(42,"draft"+actor)));
            var page=context.Render<StoreEditor>();
            page.WaitForAssertion(()=>Assert.Equal(drafts ? "draft"+actor : "Dock",Value(page)));
            return page;
        }
        var first=await Open(a,54,dbA);
        var second=await Open(b,87,dbB);
        second.WaitForAssertion(()=>Assert.Equal("1",second.Find(".clay-presence-count").TextContent));
        first.Find("#store-name").Input("A54");
        second.Find("#store-name").Input("B87");
        Assert.Equal("A54",Value(first));
        Assert.Equal("B87",Value(second));
        if (drafts)
        {
            CheckSaved(a,"h54",42,"A54");
            CheckSaved(b,"h87",42,"B87");
            string Root(BunitContext ctx,IRenderedComponent<StoreEditor> page)
            {
                var call=Assert.Single(ctx.JSInterop.Invocations[Register]);
                Assert.Equal(5,call.Arguments.Count);
                var selector=Assert.IsType<string>(call.Arguments[4]);
                Assert.NotNull(Assert.Single(page.FindAll(selector)).QuerySelector("#store-name"));
                return selector;
            }
            Assert.NotEqual(Root(a,first),Root(b,second));
        }
        else
        {
            Assert.Empty(a.JSInterop.Invocations[Register]);
            Assert.Empty(b.JSInterop.Invocations[Register]);
        }
        Assert.Equal(0,dbA.CommittedTransactions+dbB.CommittedTransactions);
    }

    /// <summary>Первый ответ A после A → Б или A → Б → A не меняет следующую карточку.</summary>
    [Theory, InlineData(false,false), InlineData(false,true), InlineData(true,false), InlineData(true,true)]
    public async Task StaleRegistration(bool back,bool failure)
    {
        await using var b=new BunitContext();
        using var db=Database();
        var nav=new FakeNavigationManager();
        nav.NavigateTo(Url(42));
        StoreActionTests.Setup(b,nav,db,drafts:true);
        var initial=true;
        var held=b.JSInterop.Setup<ClayDraftRestore>(Register,_=>initial);
        b.JSInterop.Setup<ClayDraftRestore>(Register,call=>!initial && Equals(call.Arguments[1],"43"))
            .SetResult(new("B",true,1,Snapshot(43,"second")));
        b.JSInterop.Setup<ClayDraftRestore>(Register,call=>!initial && Equals(call.Arguments[1],"42"))
            .SetResult(new("A2",true,1,Snapshot(42,"third")));
        var page=b.Render<StoreEditor>();
        page.WaitForAssertion(()=>Assert.Single(b.JSInterop.Invocations[Register]));
        initial=false;
        async Task Change(int id,string expected)
        {
            await page.InvokeAsync(()=>nav.NavigateTo(Url(id)));
            page.Render();
            page.WaitForAssertion(()=>Assert.Equal(expected,Value(page)));
        }
        await Change(43,"second");
        if(back) await Change(42,"third");
        var key=back?42:43;
        var handle=back?"A2":"B";
        page.Find("#store-name").Input("before");
        CheckSaved(b,handle,key,"before");
        await page.InvokeAsync(()=>
        {
            if(failure) held.SetException(new JSException("late"));
            else held.SetResult(new("A1",true,1,Snapshot(42,"obsolete")));
        });
        if(!failure)page.WaitForAssertion(()=>Assert.Contains(b.JSInterop.Invocations[Unregister],x=>Equals(x.Arguments[0],"A1")));
        Assert.Equal("before",Value(page));
        page.Find("#store-name").Input("after");
        page.WaitForAssertion(()=>CheckSaved(b,handle,key,"after"));
        Assert.DoesNotContain("Черновик недоступен",page.Markup);
        Assert.False(page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Применить").HasAttribute("disabled"));
        Assert.Equal(0,db.CommittedTransactions);
    }

    /// <summary>Правка до получения регистрации остаётся в поле и записывается именно в текущий черновик.</summary>
    [Fact]
    public async Task InputDuringRegistration()
    {
        await using var b=new BunitContext();
        using var db=Database();
        var nav=new FakeNavigationManager();
        nav.NavigateTo(Url(42));
        StoreActionTests.Setup(b,nav,db,drafts:true);
        var held=b.JSInterop.Setup<ClayDraftRestore>(Register,_=>true);
        var page=b.Render<StoreEditor>();
        page.WaitForAssertion(()=>Assert.Single(b.JSInterop.Invocations[Register]));
        page.Find("#store-name").Input("first edit");
        Assert.Empty(b.JSInterop.Invocations[Save]);
        held.SetResult(new("active",true,1,Snapshot(42,"obsolete")));
        page.WaitForAssertion(()=>CheckSaved(b,"active",42,"first edit"));
        Assert.Equal("first edit",Value(page));
        page.Find("#store-name").Input("second edit");
        CheckSaved(b,"active",42,"second edit");
        Assert.Equal(0,db.CommittedTransactions);
    }

    /// <summary>Поздний отказ записи черновика A1 не переносится на B или повторно открытую A2.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task StaleWrite(bool back)
    {
        await using var b=new BunitContext();
        using var db=Database();
        var nav=new FakeNavigationManager();
        nav.NavigateTo(Url(42));
        StoreActionTests.Setup(b,nav,db,drafts:true);
        var first=true;
        b.JSInterop.Setup<ClayDraftRestore>(Register,_=>first).SetResult(new("A1",false,0,null));
        b.JSInterop.Setup<ClayDraftRestore>(Register,c=>!first && Equals(c.Arguments[1],"43")).SetResult(new("B",false,0,null));
        b.JSInterop.Setup<ClayDraftRestore>(Register,c=>!first && Equals(c.Arguments[1],"42")).SetResult(new("A2",false,0,null));
        var held=b.JSInterop.Setup<long>(Save,c=>Equals(c.Arguments[0],"A1"));
        b.JSInterop.Setup<long>(Save,c=>!Equals(c.Arguments[0],"A1")).SetResult(1);
        var page=b.Render<StoreEditor>();
        page.Find("#store-name").Input("old edit");
        CheckSaved(b,"A1",42,"old edit");
        first=false;
        try
        {
            foreach(var next in back ? new[]{43,42} : new[]{43})
            {
                await page.InvokeAsync(()=>nav.NavigateTo(Url(next)));
                page.Render();
                page.WaitForAssertion(()=>Assert.Equal("Dock",Value(page)));
                page.Find("#store-name").Input("new "+next);
                // A1 по-прежнему удерживается. Запрос новой регистрации уже дошёл до её приёмника.
                CheckSaved(b,next==42?"A2":"B",next,"new "+next);
            }
        }
        finally { held.SetException(new JSException("late write")); }
        var id=back?42:43;
        var handle=back?"A2":"B";
        page.WaitForAssertion(()=>CheckSaved(b,handle,id,"new "+id));
        page.Find("#store-name").Input("following");
        page.WaitForAssertion(()=>CheckSaved(b,handle,id,"following"));
        Assert.Equal("following",Value(page));
        Assert.DoesNotContain("Черновик недоступен",page.Markup);
        Assert.Equal(0,db.CommittedTransactions);
    }
}
