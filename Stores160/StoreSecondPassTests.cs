using Bunit;
using Microsoft.Extensions.Configuration;
using Microsoft.JSInterop;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Stores.Components.Pages;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессии второго прохода Stores на изолированных данных.</summary>
public sealed class StoreSecondPassTests
{
    /// <summary>ST-012. Пара номер или IBAN меняет обязательность совместно.</summary>
    [Theory, InlineData(2), InlineData(21)]
    public async Task Required(int type)
    {
        await using var b = new BunitContext();
        var nav = new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&_StoreType="+type);
        StoreActionTests.Setup(b,nav,new(new(),false){ Respond=cmd=>cmd.CommandText.Contains("КорневойРесурс")
            ? Script.Rows(Script.Row(("Id",type),("Root",4),("Name","Тип"))) : Script.Rows() });
        var page=b.Render<StoreEditor>();
        bool Yellow(string field)=>page.Find("#store-"+field).Closest(".clay-required-empty")!=null;
        Assert.True(Yellow("name"));
        page.Find("#store-name").Input("N");
        Assert.False(Yellow("name"));
        if(type==2) Assert.False(Yellow("iban"));
        page.Find("#store-name").Input("");
        Assert.True(Yellow("name"));
        if(type!=2) return;
        Assert.True(Yellow("iban"));
        page.Find("#store-iban").Input("IB");
        Assert.False(Yellow("name") || Yellow("iban"));
        page.Find("#store-iban").Input("");
        page.Find("[role=checkbox]").Click();
        Assert.True(page.Find("#store-name").HasAttribute("disabled"));
        Assert.False(Yellow("name") || Yellow("iban"));
    }

    /// <summary>ST-013. Закрытое условие исключается из списка, описание прямого условия остаётся с датой.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public async Task Query(bool revoke)
    {
        await using var v=new StoreStageScreen("clid=11&StoreSrchQuery=802&StoreActual=1",
            new(new([Script.Rows()]),false));
        await v.Find();
        if(!revoke)
        {
            Assert.Contains("С местом",v.Page.Find(".store-description").TextContent);
            return;
        }
        v.Allowed=false;
        await v.Find();
        Assert.Single(v.Persons.CommandLog);
        Assert.DoesNotContain(v.Page.FindComponent<ClayGrid<object>>().Instance.Conditions,x=>x.Id==802);
        Assert.NotEmpty(v.Page.FindAll(".store-retry"));
    }

    /// <summary>ST-014. Параметры отчёта меняются в том же экземпляре.</summary>
    [Fact]
    public async Task PlanRoute()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        string Url(int id)=>"http://localhost/StoreOrder?id="+id+"&selected="+id;
        nav.NavigateTo(Url(1));
        var db=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            if(!cmd.Parameters.Contains("Report"))return Script.Rows(Script.Row(("Id",1),("Name","A")),Script.Row(("Id",2),("Name","B")));
            var id=(int)cmd.Parameters["Report"].Value!;
            return Script.Rows(Script.Row(("Id",id),("Name","Dock-"+id),("Position",1)));
        }};
        StoreActionTests.Setup(b,nav,db);
        var page=b.Render<StoreOrder>();
        foreach(var id in new[]{1,2,1})
        {
            await page.InvokeAsync(()=>nav.NavigateTo(Url(id)));
            page.WaitForAssertion(()=>Assert.Contains("Dock-"+id,page.Find(".store-plan-names").TextContent));
            Assert.DoesNotContain("Dock-"+(3-id),page.Markup);
        }
        page.FindAll("button").Single(x=>x.TextContent.Trim()=="Исключить").Click();
        var reads=db.CommandLog.Count;
        await page.InvokeAsync(()=>nav.NavigateTo(Url(1)+"&irrelevant=3#anchor"));
        Assert.Equal(reads,db.CommandLog.Count);
        Assert.Contains("Отменить исключение",page.Markup);
        Assert.Equal(0,db.CommittedTransactions);
    }

    /// <summary>ST-015. Всплывающий input без принятого значения не разрешает закрывать или перечитывать форму.</summary>
    [Theory, InlineData("OK"), InlineData("Применить")]
    public async Task RawInput(string command)
    {
        ScriptEntry Record(int id,string text)=>Script.Rows(Script.Row(("Id",id),("Name",text),
            ("Type",21),("Manager",7),("Keeper",8),("Resource",4),("Storage",3)));
        ScriptEntry Empty()=>Script.Rows();
        ScriptEntry Type()=>Script.Rows(Script.Row(("Id",21),("Root",4),("Name","Тип")));
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&_StoreType=21&_StoreManager=7&_StoreKeeper=8&_StoreResource=4&_StoreStorage=3&_StoreName=Seed");
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes=0;
        var remote=new ScriptedConnection(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            if(cmd.CommandText=="sp_Лица_InsUpd_Склады")
                return ++writes==1?new ScriptEntry{Started=started,Release=gate,SetNonQueryOutputs=StoreWriteTests.Result(42).SetNonQueryOutputs}:StoreWriteTests.Result(42);
            if(cmd.CommandText.Contains("DATEADD"))return Record(42,writes==2?"next":"Dock");
            return cmd.CommandText.Contains("КорневойРесурс")?Type():Empty();
        }};
        StoreActionTests.Setup(b,nav,remote);
        var page=b.Render<StoreEditor>();
        page.Find("#store-name").Input("Dock");
        var first=page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==command).ClickAsync(new MouseEventArgs());
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.Find(".store-dates input").Input("31.02");
            await page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        }
        finally {gate.TrySetResult();await first;}
        Assert.Empty(b.JSInterop.Invocations["storesWindow.close"]);
        Assert.Equal(1, writes);
        Assert.Equal(1, remote.CommandLog.Count(x=>x.Contains("DATEADD")));
        page.Find("#store-name").Input("next");
        await page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="OK").ClickAsync(new MouseEventArgs());
        Assert.Equal(2,writes);
        Assert.Equal(42,remote.ParameterLog.Last(x=>x.ContainsKey("КодСклада"))["КодСклада"]);
    }

    /// <summary>ST-016. Подпись сверяется по отображённым данным.</summary>
    [Fact]
    public void Signer()
    {
        var signer=new RequisiteSigner{Id=51,Name="A",Post="P"};
        var data=new StoreRequisites(new(){Id=7},[],[signer]);
        var form=new StorePrint(data);
        form.Signature(true);
        var now=new DateTime(2026,12,27);
        const string root="https://reports.invalid";
        Assert.Contains("sign1=51",form.Url(data,root,now));
        Assert.Throws<FormatException>(()=>form.Url(data with{Signers=[signer with{Post=null}]},root,now));
    }

    /// <summary>ST-017. Фильтр не подменяет заданный порядок.</summary>
    [Fact]
    public async Task Sort()
    {
        await using var v=new StoreStageScreen("StoreActual=1&StoreSrchSort=КодСклада%20DESC",new(new([Script.Rows()]),false));
        await v.Find();
        var sql=Assert.Single(v.Persons.CommandLog);
        Assert.Contains("ORDER BY Id DESC",sql);
        Assert.Contains("N'#'",sql);
    }

    /// <summary>ST-018. Исключённую запись дочернего окна нельзя передать родителю.</summary>
    [Fact]
    public async Task Excluded()
    {
        await using var v=new StoreStageScreen("StoreExcept=42&return=1&returnFormat=items&requestId="+Guid.NewGuid().ToString("N")+
            "&returnOrigin=http://localhost",new(new(),false));
        var service=v.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var pending=v.Click(".clay-grid-service-add");
        var request=(string)v.JSInterop.VerifyInvoke("claySelectAdvancedSearch.open").Arguments[1]!;
        var data=JsonSerializer.SerializeToElement(new[]{new{value=42,label="Dock"}});
        var result=await v.Page.InvokeAsync(()=>service.ApplyAsync(request,1,data));
        await service.CancelAsync(request);
        await pending.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Empty(v.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.NotEqual("Accepted",result);
    }

    /// <summary>ST-019. Слишком ранняя дата отклоняется до запроса.</summary>
    [Fact]
    public async Task DateLimit()
    {
        await using var v=new StoreStageScreen("StoreActual=17000101",new(new([Script.Rows()]),false));
        if(v.Page.FindAll(Store146Screen.Form).Count>0) await v.Find();
        Assert.Empty(v.Persons.CommandLog);
        Assert.Contains("дат",v.Page.Markup,StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>ST-020. NULL и пустая строка образуют два независимых родителя.</summary>
    [Fact]
    public async Task EmptyGroups()
    {
        var groups=Script.Rows(Script.Row(("K0",null),("K1","А"),("Cnt",1)),
            Script.Row(("K0",""),("K1","Б"),("Cnt",1)));
        await using var v=new StoreStageScreen("",new(new([Script.Rows(),groups]),false));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        var query=new ClayDataQuery { GroupEnabled=true,GroupColumns=["Branch","Name"],PageSize=50 };
        await v.Page.InvokeAsync(()=>grid.OnQueryChanged.InvokeAsync(query));
        var headers=grid.Items.Cast<GroupHeaderRow>().ToArray();
        Assert.Equal(2,headers.Length);
        Assert.NotEqual(headers[0].FullKey,headers[1].FullKey);
        Assert.All(headers,h=>Assert.NotEmpty(h.FullKey));
    }

    /// <summary>ST-020. Скрытие названия в группе не снимает выбор. Дочерние ID читаются с теми же ограничениями.</summary>
    [Fact]
    public async Task GroupSelection()
    {
        var group=Script.Rows(Script.Row(("K0","А"),("Cnt",1)));
        var row=Script.Rows(Script.Row(("Id",71),("Name","А"),("Total",1)));
        await using var v=new StoreStageScreen("StoreExcept=91&return=1&returnFormat=items&requestId="+Guid.NewGuid().ToString("N")+
            "&returnOrigin=http://localhost",new(new([row,group,group,row,row]),false));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        await v.Page.InvokeAsync(()=>((IClayGrid)grid).AddGroupAsync("Name"));
        var header=Assert.IsType<GroupHeaderRow>(Assert.Single(grid.Items));
        await v.Page.InvokeAsync(()=>grid.OnGroupToggle.InvokeAsync(header));
        Assert.Single(v.Page.FindAll(".store-pick"));
        await v.Click(".toolbar-select-btn");
        await v.Click("[title='Переключить выделение группы']");
        Assert.Equal("true",v.Page.Find("[title='Выбрать запись']").GetAttribute("aria-checked"));
        Assert.Contains("NOT IN",v.Persons.CommandLog.Last());
        Assert.Contains("Name = @",v.Persons.CommandLog.Last());
    }

    /// <summary>ST-018. После создания выдаётся только подтверждённая строка нужного типа.</summary>
    [Theory, InlineData(false,"StoreType"), InlineData(true,"StoreType"), InlineData(false,"StoreSrchType")]
    public async Task ChildType(bool visible,string parameter)
    {
        var rows=visible?Script.Rows(Script.Row(("Id",42),("Name","Dock"),("TypeId",21))):Script.Rows();
        await using var v=new StoreStageScreen(parameter+"=21&return=1&returnFormat=items&requestId="+Guid.NewGuid().ToString("N")+
            "&returnOrigin=http://localhost",new(new([rows]),false));
        const string send="claySelectAdvancedSearch.returnValue";
        v.JSInterop.Setup<bool>(send,_=>true).SetResult(true);
        var service=v.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var pending=v.Click(".clay-grid-service-add");
        var request=(string)v.JSInterop.VerifyInvoke("claySelectAdvancedSearch.open").Arguments[1]!;
        var data=JsonSerializer.SerializeToElement(new[]{new{value=42,label="Dock"}});
        var result=await v.Page.InvokeAsync(()=>service.ApplyAsync(request,1,data));
        await service.CancelAsync(request);
        await pending.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(visible?1:0,v.JSInterop.Invocations[send].Count);
        Assert.Equal(visible,result=="Accepted");
        Assert.Contains("КодТипаСклада IN",Assert.Single(v.Persons.CommandLog));
        Assert.Contains(v.Persons.ParameterLog.Single().Values,x=>x is int id && id==21);
    }

    /// <summary>ST-019. Ветка грида проверяет суммарный размер списков до отправки.</summary>
    [Fact]
    public async Task ParameterLimit()
    {
        var ids=Enumerable.Range(1,500).ToArray();
        var list=new StoreList(1,ids);
        var filter=new StoreFilter(Store:list,Manager:list,Keeper:list,Storage:list,Resource:list);
        await Assert.ThrowsAsync<FormatException>(()=>StoreDirectoryRow.GridSourceAsync(new(){Id=54},[],null,[],
            default,filter,null,new Dapper.DynamicParameters()));
    }

    /// <summary>ST-021. Без адреса экспорт недоступен даже после ввода.</summary>
    [Fact]
    public async Task MissingExport()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=42");
        var db=new ScriptedConnection(new(),false){ Respond=cmd=>cmd.CommandText.Contains("DATEADD")
            ? StoreWriteTests.Row() : Script.Rows() };
        StoreActionTests.Setup(b,nav,db,configure:services=>
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()));
        var page=b.Render<StoreEditor>();
        page.WaitForElement("#store-name").Input("Правка");
        var export=page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Экспорт в 1С");
        Assert.True(export.HasAttribute("disabled"));
        Assert.Contains(page.FindComponents<MudBlazor.MudTooltip>(),x=>x.Instance.Text=="Не задан адрес экспорта 1С.");
        Assert.DoesNotContain("sp_Лица_InsUpd_Склады",db.CommandLog);
        Assert.Empty(b.JSInterop.Invocations["clayFormWindow.open"]);
    }

    /// <summary>ST-022. Отказ хранилища после подтверждения не маскирует запись и не повторяет INSERT.</summary>
    [Theory, InlineData("OK"), InlineData("Применить")]
    public async Task DraftAfterCommit(string command)
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&_StoreType=21&_StoreManager=7&_StoreKeeper=8&_StoreResource=4&_StoreStorage=3&_StoreName=Seed&return=1&returnFormat=items&returnOrigin=http://localhost&requestId="+Guid.NewGuid().ToString("N"));
        var db=new ScriptedConnection(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            if(cmd.CommandText=="sp_Лица_InsUpd_Склады")return StoreWriteTests.Result(42);
            if(cmd.CommandText.Contains("DATEADD"))return StoreWriteTests.Row();
            return cmd.CommandText.Contains("КорневойРесурс")?Script.Rows(Script.Row(("Id",21),("Root",4),("Name","Тип"))):Script.Rows();
        }};
        StoreActionTests.Setup(b,nav,db,drafts:true);
        b.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.register",_=>true).SetResult(new("draft",false,1,null));
        b.JSInterop.Setup<ClayDraftStorageHealth>("clayDraftStore.getHealth",_=>true).SetResult(new(true,0,null,1,1));
        b.JSInterop.Setup<long>("clayDraftStore.saveTyped",_=>true).SetResult(2);
        // Повтор discard того же идентификатора после потери подтверждения также невозможен.
        b.JSInterop.SetupVoid("clayDraftStore.discard",_=>true).SetException(new JSException("offline"));
        var page=b.Render<StoreEditor>();
        page.Find("#store-name").Input("Dock");
        await page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==command).ClickAsync(new MouseEventArgs());
        Assert.Equal(1,db.CommittedTransactions);
        Assert.Contains("id=42",nav.Uri);
        Assert.Contains("Склад сохранён",page.Markup);
        await page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Повторить очистку").ClickAsync(new MouseEventArgs());
        Assert.DoesNotContain("Повторить очистку",page.Markup);
        Assert.Equal(command=="OK",page.FindAll(".clay-form-toolbar-button").Any(x=>x.TextContent.Trim()=="Повторить возврат"));
        Assert.Single(b.JSInterop.Invocations["clayDraftStore.discard"]);
        Assert.Equal(2,b.JSInterop.Invocations["clayDraftStore.register"].Count);
        Assert.Empty(b.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Empty(b.JSInterop.Invocations["storesWindow.close"]);
        Assert.Single(db.CommandLog,x=>x=="sp_Лица_InsUpd_Склады");
    }
}
