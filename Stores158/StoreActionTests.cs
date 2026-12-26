using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Stores.Components.Pages;
using Kesco.App.Web.Stores.Services;
using Clayzor.Lib.Entities.Stores;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Microsoft.AspNetCore.Components.Web;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Применение новой карточки и подтверждение через диалог.</summary>
public sealed class StoreActionTests
{
    internal static void Setup(BunitContext b,FakeNavigationManager nav,ScriptedConnection remote,ScriptedConnection? documents=null,bool? drafts=null,IStoreWriteAccess? access=null,Action<IServiceCollection>? configure=null)
    {
        Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();
        b.JSInterop.Mode=JSRuntimeMode.Loose;
        if(documents!=null) b.Services.AddKeyedSingleton("DS_doc",new DbManager("Server=docs",new FakeSqlErrorHandler(),()=>documents));
        var users=new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows()]),false);
        b.Services.AddSingleton(new ClayErrorService());
        if(drafts.HasValue)
        {
            b.Services.AddSingleton(new ClayDraftSettings{Enabled=drafts.Value});
            b.Services.AddScoped<ClayDraftService>();
        }
        b.Services.AddMudServices();
        b.Services.AddMudExtensions();
        b.Services.AddSingleton<NavigationManager>(nav);
        b.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        b.Services.AddSingleton(new ClayAppSettings());
        b.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"URI_person_form","https://reports.invalid/Dossier"},{"URI_Report","https://reports.invalid"},{"URI_export","https://export.invalid"}}).Build());
        b.Services.AddSingleton(new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote));
        b.Services.AddKeyedSingleton("DS_user",new DbManager("Server=user",new FakeSqlErrorHandler(),()=>users));
        b.Services.AddScoped<StoreUserContext>();
        b.Services.AddSingleton<IStoreWriteAccess>(access??new FixtureAccess());
        b.Services.AddScoped<ClaySelectAdvancedSearchService>();
        b.Services.AddTransient<StoreDelivery>();
        b.Services.AddSingleton(new ClayFormWindowService(b.JSInterop.JSRuntime));
        configure?.Invoke(b.Services);
        b.Renderer.SetRendererInfo(new RendererInfo("Server",true));
        b.Render<MudBlazor.MudPopoverProvider>();
    }

    /// <summary>URL экспорта не открывается и не отправляется за пределы теста.</summary>
    [Fact]
    public void Export()
    {
        Assert.EndsWith("id=42&DirOU=2&Dir1S=14,66",StoreCardInput.Export("https://fixture.invalid/export",StoreWriteTests.Card));
        Assert.EndsWith("Dir1S=3",StoreCardInput.Export("https://fixture.invalid/",StoreWriteTests.Card with{Type=8}));
        Assert.Throws<FormatException>(()=>StoreCardInput.Export(null,StoreWriteTests.Card));
        Assert.Throws<FormatException>(()=>StoreCardInput.Export("https://fixture.invalid",new()));
    }

    /// <summary>Переход из поиска и приём фактического результата дочерней карточки через обработчик ClaySelect.</summary>
    [Fact]
    public async Task RoundTrip()
    {
        await using var parent=new StoreStageScreen("clid=75&StoreSrchType=21&StoreSrchManager=7&StoreSrchKeeper=8&StoreSrchRsrc=4&StoreSrchStorage=3&StoreSrchName=Seed",
            new(new([Script.Rows(Script.Row(("Id",42),("Name","Dock"),("Total",1)))]),false));
        var pending=parent.Click(".clay-grid-service-add");
        var open=parent.JSInterop.VerifyInvoke("claySelectAdvancedSearch.open");
        var id=(string)open.Arguments[1]!;
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo(open.Arguments[0]+"&returnOrigin=http://localhost&returnAck=1&requestId="+id);
        var remote=new ScriptedConnection(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            if(cmd.CommandText=="sp_Лица_InsUpd_Склады") return StoreWriteTests.Result(42);
            if(cmd.CommandText.Contains("DATEADD")) return StoreWriteTests.Row();
            if(cmd.CommandText.Contains("КорневойРесурс")) return Script.Rows(Script.Row(("Id",21),("Root",4),("Name","Тип")));
            return Script.Rows();
        }};
        Setup(b,nav,remote);
        var send=b.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue",_=>true);
        var page=b.Render<StoreEditor>();
        Assert.All(page.FindAll(".clay-form-toolbar-button").Take(2),x=>Assert.True(x.HasAttribute("disabled")));
        page.Find("#store-name").Input("Dock");
        var confirm=page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="OK").ClickAsync(new MouseEventArgs());
        try
        {
            var call=b.JSInterop.VerifyInvoke("claySelectAdvancedSearch.returnValue");
            Assert.Equal(id,call.Arguments[0]);
            var payload=System.Text.Json.JsonSerializer.SerializeToElement(call.Arguments[1]);
            Assert.Equal(42,payload[0].GetProperty("value").GetInt32());
            var receiver=parent.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
            Assert.Equal("Accepted",await parent.Page.InvokeAsync(()=>receiver.ApplyAsync(id,1,payload)));
            await pending.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.Equal("Dock",parent.Page.Find("[data-store-id='42']").TextContent);
            await receiver.ApplyAsync(id,1,payload);
            Assert.Single(parent.Persons.CommandLog);
        }
        finally {send.SetResult(true);await confirm;}
        Assert.Equal(1,remote.CommittedTransactions);
    }

    /// <summary>Подтверждённое создание не повторяется по ОК.</summary>
    [Fact]
    public async Task Create()
    {
        Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();
        await using var b=new BunitContext();
        b.JSInterop.Mode=JSRuntimeMode.Loose;
        const string send="claySelectAdvancedSearch.returnValue";
        b.JSInterop.Setup<bool>(send,_=>true).SetResult(true);
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&clid=75&_StoreType=21&_StoreManager=7&_StoreKeeper=8&_StoreResource=4&_StoreStorage=3&_StoreName=Seed&return=1&returnFormat=items&requestId="+Guid.NewGuid().ToString("N")+"&returnOrigin=http://localhost");
        var remote=new ScriptedConnection(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            if(cmd.CommandText=="sp_Лица_InsUpd_Склады") return StoreWriteTests.Result(42);
            if(cmd.CommandText.Contains("DATEADD")) return StoreWriteTests.Row();
            if(cmd.CommandText.Contains("КорневойРесурс")) return Script.Rows(Script.Row(("Id",21),("Root",4),("Name","Тип")));
            return Script.Rows();
        }};
        Setup(b,nav,remote,configure:services=>
            Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.RemoveAll<IStoreWriteAccess>(services));
        var page=b.Render<StoreEditor>();
        Assert.All(page.FindAll(".clay-form-toolbar-button").Take(2),x=>Assert.True(x.HasAttribute("disabled")));
        page.Find("#store-name").Input("Dock");
        Assert.True(page.FindAll(".store-card-form .clay-form-toolbar-button").Any(x=>x.TextContent.Trim()=="Применить"),page.Markup);
        await page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Применить").ClickAsync(new MouseEventArgs());
        Assert.True(remote.CommittedTransactions==1,string.Join("|",remote.CommandLog.Select(x=>x[..Math.Min(40,x.Length)]))+" "+page.Nodes[0].TextContent+" "+page.Markup[..Math.Min(500,page.Markup.Length)]);
        Assert.Contains("id=42",nav.Uri);
        Assert.Contains("clid=75",nav.Uri);
        Assert.All(page.FindAll(".clay-form-toolbar-button").Take(2),x=>Assert.True(x.HasAttribute("disabled")));
        Assert.Equal(2,remote.CommandLog.Count(x=>x.Contains("DATEADD")));
        Assert.DoesNotContain(b.JSInterop.Invocations,x=>x.Identifier==send);
        Assert.Single(remote.CommandLog,x=>x=="sp_Лица_InsUpd_Склады");
    }
}
