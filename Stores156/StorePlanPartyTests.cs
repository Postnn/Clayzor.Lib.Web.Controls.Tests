using Bunit;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.WebUtilities;
using MudBlazor;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>ST-004. Адресат перехода и повторная проверка доступа в текущем плане.</summary>
public sealed class StorePlanPartyTests(ITestOutputHelper trace)
{
    /// <summary>Смена отчёта, пока договорённость об открытии окна ещё не подтверждена сервером.</summary>
    [Fact]
    public async Task Switch()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/StoreOrder?id=1");
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold=false;
        var remote=new ScriptedConnection(new(),false){Respond=cmd=>
        {
            if(!cmd.Parameters.Contains("Report"))
                return Script.Rows(Script.Row(("Id",1),("Name","A")),Script.Row(("Id",2),("Name","B")));
            var report=(int)cmd.Parameters["Report"].Value!;
            var rows=Script.Rows(Script.Row(("Id",42),("Position",1),("Name","Dock-"+report),("Keeper","Лицо"),("KeeperId",71)));
            return hold && report==1?new ScriptEntry{Started=started,Release=gate,Rows=rows.Rows}:rows;
        }};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<StoreOrder>();
        const string open="clayFormWindow.open";
        b.JSInterop.Setup<bool>(open,_=>true).SetResult(true);
        hold=true;
        var first=page.Find(".store-plan-keeper").ClickAsync(new MouseEventArgs());
        Task next=Task.CompletedTask;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var select=page.FindComponents<MudSelect<int>>().First();
            next=select.InvokeAsync(()=>select.Instance.ValueChanged.InvokeAsync(2));
            Assert.False(first.IsCompleted);
            Assert.False(next.IsCompleted);
        }
        finally {gate.TrySetResult();await Task.WhenAll(first,next);}
        Assert.Contains("Dock-2",page.Markup);
        Assert.DoesNotContain(b.JSInterop.Invocations,x=>x.Identifier==open);
        await page.Find(".store-plan-keeper").ClickAsync(new MouseEventArgs());
        b.JSInterop.VerifyInvoke(open);
    }

    /// <summary>Одинаковые подписи, скрытая сторона, отзыв прав и независимый порядок.</summary>
    [Theory,InlineData(71,72),InlineData(null,72),InlineData(71,null),InlineData(null,null)]
    public async Task Open(int? keeper,int? manager)
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/StoreOrder?id=1&selected=42");
        var allowed=true;
        var remote=new ScriptedConnection(new(),false){Respond=cmd=>
        {
            if(!cmd.Parameters.Contains("Report"))return Script.Rows(Script.Row(("Id",1),("Name","План")));
            Assert.Equal(1,cmd.Parameters["Report"].Value);
            return Script.Rows(Script.Row(("Id",41),("Position",1),("Name","Dock-41"),
                    ("Keeper",DBNull.Value),("Manager",DBNull.Value),("KeeperId",DBNull.Value),("ManagerId",DBNull.Value)),
                Script.Row(("Id",42),("Position",2),("Name","Dock-42"),
                    ("Keeper","Лицо"),("Manager","Лицо"),("KeeperId",allowed?keeper??(object)DBNull.Value:DBNull.Value),
                    ("ManagerId",allowed?manager??(object)DBNull.Value:DBNull.Value)));
        }};
        StoreActionTests.Setup(b,nav,remote);
        const string open="clayFormWindow.open";
        b.JSInterop.Setup<bool>(open,_=>true).SetResult(true);
        var page=b.Render<StoreOrder>();
        trace.WriteLine("PLAN "+System.Text.Json.JsonSerializer.Serialize(remote.CommandLog.Last()));
        page.FindAll("button").First(x=>x.TextContent.Trim()=="Выше").Click();
        void Check()
        {
            var grid=page.FindComponent<ClayGrid<StorePosition>>().Instance;
            Assert.Equal([42,41],grid.Items.Select(x=>x.Id));
            Assert.Contains("Выбраны Dock-42",page.Markup);
            Assert.Equal(2,page.FindAll("tbody tr").Count);
            Assert.DoesNotContain("id=71",page.Markup);
            Assert.DoesNotContain("id=72",page.Markup);
        }
        Check();
        foreach(var (role,id,clid) in new[]{("keeper",keeper,15),("manager",manager,16)})
        {
            var selector=".store-plan-"+role;
            if(id==null){Assert.Empty(page.FindAll(selector));continue;}
            var button=page.Find(selector);
            Assert.Equal("Лицо",button.TextContent.Trim());
            await button.ClickAsync(new MouseEventArgs());
            var call=b.JSInterop.Invocations.Last(x=>x.Identifier==open);
            var uri=new Uri((string)call.Arguments[0]!);
            Assert.Equal("https://reports.invalid/Dossier",uri.GetLeftPart(UriPartial.Path));
            var query=QueryHelpers.ParseQuery(uri.Query);
            Assert.Equal(id.ToString(),query["id"]);
            Assert.Equal(clid.ToString(),query["clid"]);
            Assert.Equal("persons-dossier-"+id,call.Arguments[1]);
            trace.WriteLine(uri.AbsoluteUri);
            Check();
        }
        var count=new[]{keeper,manager}.Count(x=>x.HasValue);
        Assert.Equal(count,b.JSInterop.Invocations.Count(x=>x.Identifier==open));
        allowed=false;
        foreach(var role in new[]{"keeper","manager"})
            if(page.FindAll(".store-plan-"+role).SingleOrDefault() is {} button)
                await button.ClickAsync(new MouseEventArgs());
        Assert.Equal(count,b.JSInterop.Invocations.Count(x=>x.Identifier==open));
        Check();
        Assert.DoesNotContain(remote.CommandLog,x=>!x.StartsWith("SELECT"));
    }
}
