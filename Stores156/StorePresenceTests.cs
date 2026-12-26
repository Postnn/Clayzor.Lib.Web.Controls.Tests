using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>ST-005. Действующий компонент, circuit и процессный реестр без внешнего стенда.</summary>
public sealed class StorePresenceTests(ITestOutputHelper trace)
{
    private sealed class Clock : TimeProvider
    {
        internal long Now;
        public override long TimestampFrequency=>TimeSpan.TicksPerSecond;
        public override long GetTimestamp()=>Now;
    }

    /// <summary>Новая запись не видна. После Apply две вкладки используют один ключ. Отказ снимает аренду.</summary>
    [Fact]
    public async Task Lifecycle()
    {
        var clock=new Clock();
        var registry=new ClayProcessPresenceRegistry(clock,new ClayPresenceOptions());
        clock.Now=TimeSpan.FromMinutes(2).Ticks;
        var actor=54;
        var denied=0;
        var users=new ScriptedConnection(new(),false){Respond=cmd=>cmd.Parameters.Contains("WindowsPrincipal")?
            Store146Screen.Employee(actor):Script.Rows()};
        ScriptedConnection Database()=>new(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            if(cmd.CommandText=="sp_Лица_InsUpd_Склады")return StoreWriteTests.Result(42);
            if(cmd.CommandText.Contains("КорневойРесурс"))return Script.Rows(Script.Row(("Id",21),("Root",4),("Name","Тип")));
            if(cmd.CommandText.Contains("DATEADD"))
            {
                var id=(int)cmd.Parameters["Id"].Value!;
                return id==denied?Script.Rows():StoreWriteTests.Row(id);
            }
            return Script.Rows();
        }};
        async Task<ClayPresenceCircuit> Connect(BunitContext context,FakeNavigationManager nav)
        {
            StoreActionTests.Setup(context,nav,Database(),configure:s=>
            {
                s.AddSingleton<IClayPresenceRegistry>(registry);
                s.AddClayEntityPresence();
                s.AddKeyedSingleton("DS_user",new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>users));
            });
            var circuit=context.Services.GetServices<CircuitHandler>().OfType<ClayPresenceCircuit>().Single();
            await circuit.OnConnectionUpAsync(null!,default);
            return circuit;
        }
        static ClayPresenceKey Key(int id)=>ClayPresenceKey.Create("DS_person","store",id);
        async Task<int[]> Members(int id)
        {
            var state=await registry.HeartbeatAsync(Key(id),new(900,"Свидетель",ClayPresenceActivity.Viewing),null,default);
            await registry.LeaveAsync(state!.Lease);
            var ids=state.Participants!.Select(x=>x.EmployeeId).Order().ToArray();
            trace.WriteLine($"{id} [{string.Join(",",ids)}]");
            return ids;
        }
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&_StoreType=21&_StoreManager=7&_StoreKeeper=8&_StoreResource=4&_StoreStorage=3&_StoreName=Seed");
        var circuit=await Connect(b,nav);
        var page=b.Render<StoreEditor>();
        page.Find("#store-name").Input("Dock");
        Assert.Empty(await Members(42));
        Assert.DoesNotContain(page.FindComponents<ClayPresencePanel>(),p=>p.Instance.Target!=null);
        await page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Применить").ClickAsync(new MouseEventArgs());
        Assert.Contains("id=42",nav.Uri);
        Assert.Equal(new[]{54},await Members(42));
        var target=page.FindComponent<ClayPresencePanel>().Instance.Target!;
        Assert.Equal(Key(42),target.Key);
        await using(var b2=new BunitContext())
        {
            var other=new FakeNavigationManager();
            other.NavigateTo("http://localhost/Store.aspx?id=42&clid=17");
            actor=87;
            await Connect(b2,other);
            var second=b2.Render<StoreEditor>();
            Assert.Equal(target.Key,second.FindComponent<ClayPresencePanel>().Instance.Target!.Key);
            Assert.Equal(new[]{54,87},await Members(42));
            Assert.Equal("1",second.Find(".clay-presence-count").TextContent);
        }
        actor=54;
        Assert.Equal(new[]{54},await Members(42));
        await page.InvokeAsync(()=>nav.NavigateTo("http://localhost/Store?id=43"));
        page.Render();
        Assert.Empty(await Members(42));
        Assert.Equal(new[]{54},await Members(43));
        var principal=(await new TestAuthenticationStateProvider().GetAuthenticationStateAsync()).User;
        Assert.Null(await target.AuthorizeAsync(principal,default));
        var live=page.FindComponent<ClayPresencePanel>().Instance.Target!;
        Assert.Equal(Key(43),live.Key);
        actor=87;
        Assert.Null(await live.AuthorizeAsync(principal,default));
        actor=54;
        denied=43;
        Assert.Null(await live.AuthorizeAsync(principal,default));
        await page.InvokeAsync(()=>circuit.OnConnectionDownAsync(null!,default));
        await page.InvokeAsync(()=>circuit.OnConnectionUpAsync(null!,default));
        Assert.Empty(await Members(43));
        denied=44;
        await page.InvokeAsync(()=>nav.NavigateTo("http://localhost/Store?id=44"));
        page.Render();
        Assert.Contains("недоступен",page.Markup);
        Assert.DoesNotContain("Dock",page.Markup);
        Assert.DoesNotContain(page.FindComponents<ClayPresencePanel>(),p=>p.Instance.Target!=null);
        Assert.Empty(await Members(43));
        Assert.Empty(await Members(44));
    }
}
