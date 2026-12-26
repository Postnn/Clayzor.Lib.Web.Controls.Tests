using Clayzor.Lib.Entities;
using Clayzor.Lib.Web.Controls.Services;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using MudBlazor.Services;
using Kesco.App.Web.Locations.Components.Pages.Locations;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессии независимого ревью ET-01–23 на изолированных соединениях.</summary>
public sealed class EditorReviewTests
{
    /// <summary>R01. Изменение назначения после UPDATE не меняет снимок MOVE.</summary>
    [Theory, InlineData(null), InlineData(17)]
    public async Task SocketDestination(int? destination)
    {
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var steps=new Queue<ScriptEntry>();
        if (destination.HasValue) steps.Enqueue(Script.Scalar(1));
        steps.Enqueue(new ScriptEntry { Started=started, Release=release, AffectedRows=1 });
        steps.Enqueue(Script.NonQuery());
        using var remote=new ScriptedConnection(steps,false){AllowTransactions=true};
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        var draft=new LocationSocketDraft{Id=42,LocationId=2,Name="Dock",MoveLocationId=destination};
        var save=LocationSocketData.SaveAsync(db,new(){Id=42,LocationId=2,Name="A"},draft,default);
        try { await started.Task.WaitAsync(TimeSpan.FromSeconds(5));draft.MoveLocationId=88; }
        finally { release.TrySetResult(); }
        Assert.Equal(42,await save);
        Assert.Equal(destination.HasValue?3:1,remote.CommandLog.Count);
        if(destination.HasValue) Assert.Equal(destination,remote.ParameterLog.Last()["LocationId"]);
        Assert.Equal(88,draft.MoveLocationId);
    }

    /// <summary>R02. Позднее имя не теряется при создании и записывается по постоянному ключу.</summary>
    [Theory, InlineData("OK",false), InlineData("Применить",false), InlineData("Применить",true)]
    public async Task LateName(string command,bool duringRead)
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/LocationForm?id=0&idpp=7");
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var steps=new Queue<ScriptEntry>();
        steps.Enqueue(Script.Scalar(0));
        if (duringRead)
        {
            steps.Enqueue(Script.Scalar(42));
            steps.Enqueue(new ScriptEntry{Started=started,Release=release,Rows=Script.Rows(Script.Row(("Id",42),("Name","Первое"))).Rows});
        }
        else steps.Enqueue(new ScriptEntry{Started=started,Release=release,Scalar=42});
        steps.Enqueue(Script.Scalar(0));
        steps.Enqueue(Script.NonQuery());
        using var remote=new ScriptedConnection(steps,false){AllowTransactions=true};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<LocationForm>();
        Task Click(string label)=>page.InvokeAsync(()=>page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==label).ClickAsync(new MouseEventArgs()));
        await page.WaitForElement(".location-form-fields input").InputAsync("Первое");
        var pending=Click(command);
        try {await started.Task.WaitAsync(TimeSpan.FromSeconds(5));await page.Find(".location-form-fields input").InputAsync("Второе");}
        finally {release.TrySetResult();await pending;}
        Assert.Empty(b.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        Assert.Contains("id=42",nav.Uri);
        Assert.Equal("Второе",page.Find(".location-form-fields input").GetAttribute("value"));
        await Click("OK");
        Assert.Equal(2,remote.CommittedTransactions);
        Assert.Equal(42,remote.ParameterLog.Last()["Id"]);
        Assert.Equal("Второе",remote.ParameterLog.Last()["Name"]);
    }

    /// <summary>R02 #163. UPDATE принимает только действительный снимок имени и родителя после INSERT.</summary>
    [Theory]
    [InlineData(null, "OK", false)]
    [InlineData(null, "Применить", false)]
    [InlineData(null, "Применить", true)]
    [InlineData(0, "OK", false)]
    [InlineData(0, "Применить", false)]
    [InlineData(0, "Применить", true)]
    [InlineData(17, "OK", false)]
    [InlineData(17, "Применить", false)]
    [InlineData(17, "Применить", true)]
    [InlineData(17, "Применить", true, true)]
    public async Task LocationParentSnapshot(int? parent,string command,bool delayRead,bool conflict=false)
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/LocationForm?id=0&treeviewid=locations-search"+(parent.HasValue?"&parentid="+parent:""));
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        object? insertedParent=null;
        using var remote=new ScriptedConnection(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            object? Arg(string name)=>cmd.Parameters[name].Value;
            if(cmd.CommandText==SQLQueries.SELECT_LocationSiblingDuplicate)return Script.Scalar(0);
            if(cmd.CommandText==SQLQueries.SELECT_LocationParentPaths)
                return Script.Rows(Script.Row(("Path0","P"),("Path1","P")));
            if(cmd.CommandText==SQLQueries.SELECT_LocationDetails)
            {
                if(Equals(Arg("Id"),17)) return Script.Rows(Script.Row(("Id",17),("Name","P"),("LocationPath","P")));
                Assert.Equal(42,Arg("Id"));
                return new ScriptEntry{Started=started,Release=release,Rows=Script.Rows(
                    Script.Row(("Id",42),("Name","Первое"),("ParentId",insertedParent!))).Rows};
            }
            if(cmd.CommandText==SQLQueries.INSERT_Location)
            {
                insertedParent=Arg("ParentId");
                return delayRead?Script.Scalar(42):new ScriptEntry{Started=started,Release=release,Scalar=42};
            }
            Assert.Equal(SQLQueries.UPDATE_LocationName,cmd.CommandText);
            var match=Equals(Arg("ParentId"),insertedParent) && Equals(Arg("Id"),42) &&
                Equals(Arg("OriginalName"),conflict?"Чужое":"Первое");
            return new ScriptEntry{AffectedRows=match?1:0};
        }};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<LocationForm>();
        Task Click(string label)=>page.InvokeAsync(()=>page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==label).ClickAsync(new MouseEventArgs()));
        await page.WaitForElement(".location-form-fields input").InputAsync("Первое");
        var save=Click(command);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await page.Find(".location-form-fields input").InputAsync("Второе");
        }
        finally {release.TrySetResult();await save;}
        Assert.Contains("id=42",nav.Uri);
        Assert.Contains("treeviewid=locations-search",nav.Uri);
        Assert.Empty(b.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        Assert.Equal("Второе",page.Find(".location-form-fields input").GetAttribute("value"));
        await Click("OK");
        Assert.Single(remote.CommandLog,x=>x==SQLQueries.INSERT_Location);
        Assert.Single(remote.CommandLog,x=>x==SQLQueries.UPDATE_LocationName);
        var insert=remote.ParameterLog[remote.CommandLog.IndexOf(SQLQueries.INSERT_Location)];
        var update=remote.ParameterLog[remote.CommandLog.IndexOf(SQLQueries.UPDATE_LocationName)];
        Assert.Equal(parent is >0 ? (object)parent.Value : DBNull.Value,insert["ParentId"]);
        Assert.Equal(insert["ParentId"],update["ParentId"]);
        Assert.Equal("Первое",insert["Name"]);
        Assert.Equal("Первое",update["OriginalName"]);
        Assert.Equal("Второе",update["Name"]);
        Assert.Equal(42,update["Id"]);
        Assert.Equal(conflict?1:2,remote.CommittedTransactions);
        Assert.Equal(conflict?1:0,remote.RolledBackTransactions);
        Assert.Equal(conflict?0:1,b.JSInterop.Invocations["clayModelEquipmentForm.close"].Count);
        if(conflict) Assert.Contains("другим пользователем",page.Markup);
    }

    /// <summary>R11. Отказ OK возвращает управление отложенной команде.</summary>
    [Theory,InlineData("Отмена"),InlineData("Обновить")]
    public async Task PendingAfterFailure(string label)
    {
        await using var b=new BunitContext();
        b.Services.AddMudServices();
        b.JSInterop.Mode=JSRuntimeMode.Loose;
        b.Render<MudPopoverProvider>();
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var log=new List<string>();
        var editor=b.Render<ClayEditorToolbar>(p=>p.Add(x=>x.Modified,true)
            .Add(x=>x.OnCommit,(bool close)=>{log.Add("OK");return gate.Task;})
            .Add(x=>x.OnEditorCancel,()=>log.Add("Отмена"))
            .Add(x=>x.OnRefreshNotifications,()=>log.Add("Обновить")));
        Task Click(string text)=>editor.FindAll("button").Single(x=>x.TextContent.Trim()==text).ClickAsync(new MouseEventArgs());
        var pending=Click("OK");
        try {await Click(label);Assert.Single(log);}
        finally {gate.SetResult();await pending;}
        Assert.Equal(new[]{"OK",label},log);
    }

    /// <summary>R04. Два POST и повтор после Release подтверждают один вызов, только для того же владельца и результата.</summary>
    [Fact]
    public async Task SingleDelivery()
    {
        var registry=new ClayDialogRegistry(TimeProvider.System);
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls=0;
        var key=registry.Register("owner","field",null,_=>{calls++;return gate.Task;});
        var message=new ClayDialogMessage("select","field","[{}]");
        var first=registry.DeliverConfirmedAsync("owner",key,message);
        var duplicate=registry.DeliverConfirmedAsync("owner",key,message);
        Assert.False(duplicate.IsCompleted);
        registry.Release(key);
        gate.SetResult();
        Assert.True(await first);
        Assert.True(await duplicate);
        Assert.True(await registry.DeliverConfirmedAsync("owner",key,message));
        Assert.False(await registry.DeliverConfirmedAsync("other",key,message));
        Assert.False(await registry.DeliverConfirmedAsync("owner",key,message with { Value="[]" }));
        Assert.Equal(1,calls);
    }

    /// <summary>R13. Ожидающая цель вставки переживает обновление без чтения состава.</summary>
    [Fact]
    public async Task PlanInput()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/StoreOrder?id=1&selected=2");
        using var remote=new ScriptedConnection(new(),false){Respond=StoreUiBrowserTests.Reply};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<Kesco.App.Web.Stores.Components.Pages.StoreOrder>();
        var input=page.WaitForElement("#store-target");
        await input.InputAsync("05");
        var count=remote.CommandLog.Count;
        await page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        Assert.Equal(count,remote.CommandLog.Count);
        Assert.Equal("05",page.Find("#store-target").GetAttribute("value"));
    }
}
