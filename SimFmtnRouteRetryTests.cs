using Bunit;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>R09. Смена маршрута FMTN через Router, сохранение и чтение в изолированном транспорте.</summary>
public sealed class SimFmtnRouteRetryTests
{
    /// <summary>При потере первого чтения на новом ключе повтор не отправляет запись и уведомление.</summary>
    [Theory]
    [InlineData(false,false,false)]
    [InlineData(false,true,false)]
    [InlineData(true,false,false)]
    [InlineData(true,true,false)]
    [InlineData(false,false,true)]
    [InlineData(true,true,true)]
    public async Task ReloadNewPrefix(bool close,bool actorFailure,bool create)
    {
        const string first="00123456789", second="00123456790";
        const string notify="clayModelEquipmentForm.refreshOpener", exit="clayModelEquipmentForm.close";
        DapperColumnMapper.Initialize();
        await using var b=new BunitContext();
        string? stored=create?null:first;
        var description="Снимок";
        var writes=new List<(string Sql,string Key)>();
        int attempts=0,loaded=0;
        NavigationManager nav=null!;
        bool NewRoute()=>new Uri(nav.Uri).Query.Contains("id="+second);
        using var remote=new ScriptedConnection(new(),false){AllowTransactions=true,Respond=cmd=>
        {
            var sql=cmd.CommandText;
            var reading=NewRoute() && cmd.Transaction==null && writes.Count==1;
            if(sql==SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
            {
                if(reading && ++attempts==1 && actorFailure) return Script.Rows();
                return Script.Rows(Script.Row(("Id",4),("FullName","Оператор")));
            }
            if(sql==SQLQueries.SELECT_ТекущиеРолиДляСотрудника)
                return Script.Rows(Script.Row(("RoleId",(int)Роли.Администратор_тарифов_связи),("PersonId",0)));
            if(sql==SQLQueries.SELECT_SimFmtnAccess)
            {
                if(reading && attempts==1 && !actorFailure)return Script.Error(SqlExceptionFactory.Create(547,"access timeout"));
                return Script.Rows(Script.Row(("CanRead",true),("CanUpdate",true),("CanInsert",true),("CanDelete",true)));
            }
            string Arg(string name)=>cmd.Parameters[name].Value!.ToString()!;
            if(sql==SQLQueries.UPDATE_SimFmtn || sql==SQLQueries.INSERT_SimFmtn)
            {
                Assert.NotNull(cmd.Transaction);
                writes.Add((sql,Arg(sql==SQLQueries.INSERT_SimFmtn?"Prefix":"Key")));
                stored=Arg("Prefix");
                description=Arg("Description");
                return Script.NonQuery();
            }
            Assert.True(cmd.Parameters.Contains("Key"),sql);
            if(Arg("Key")!=stored)return Script.Rows();
            if(reading)loaded++;
            return Script.Rows(Script.Row(("Prefix",stored!),("ShortNumber","5101"),("Description",description),
                ("ChangedBy",4),("ChangedAt",new DateTime(2026,12,25))));
        }};
        b.Services.AddMudServices();
        b.Services.AddMudExtensions();
        b.Services.AddSingleton(new ClayAppSettings());
        b.Services.AddSingleton(new ClayDraftSettings{Enabled=false});
        b.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        b.Services.AddSingleton<ClayErrorService>();
        b.Services.AddScoped<ClayDraftService>();
        b.Services.AddScoped<AuthenticationStateProvider,TestAuthenticationStateProvider>();
        b.Services.AddScoped(_=>new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote));
        nav=b.Services.GetRequiredService<NavigationManager>();
        b.JSInterop.Mode=JSRuntimeMode.Loose;
        var failedDelivery=create && close;
        if(failedDelivery)b.JSInterop.Setup<bool?>(notify,_=>failedDelivery).SetResult(false);
        b.JSInterop.Setup<bool?>(notify,_=>!failedDelivery).SetResult(true);
        var deliveries=failedDelivery?2:1;
        b.Renderer.SetRendererInfo(new RendererInfo("Server",true));
        b.Render<MudPopoverProvider>();
        var dialogs=b.Render<MudDialogProvider>();
        nav.NavigateTo("/Equipment/SIM_FMTN?parentidp=host"+(create?"":"&id="+first));
        var host=b.Render<Router>(p=>p.Add(x=>x.AppAssembly,typeof(SimFmtnForm).Assembly)
            .Add(x=>x.Found,(RouteData route)=>builder=>{
                builder.OpenComponent(0,route.PageType);
                builder.CloseComponent();
            }));
        var editor=host.FindComponent<SimFmtnForm>().Instance;
        Task Click(string label)=>host.InvokeAsync(()=>host.FindAll(".clay-form-toolbar-button")
            .Single(x=>x.TextContent.Trim()==label).ClickAsync(new MouseEventArgs()));
        host.WaitForAssertion(()=>Assert.True(host.FindAll(".clay-entity-form-content input:not([type=hidden])").Count==3,host.Markup[..Math.Min(host.Markup.Length,900)]+string.Join(",",remote.CommandLog.Select(x=>x[..Math.Min(45,x.Length)]))));
        await host.FindAll(".clay-entity-form-content input:not([type=hidden])")[0].InputAsync(second);
        if(create)await host.FindAll(".clay-entity-form-content input:not([type=hidden])")[1].InputAsync("5101");
        var save=Click(close?"OK":"Применить");
        if(failedDelivery)
        {
            dialogs.WaitForAssertion(()=>Assert.Contains("Обновите его вручную",dialogs.FindComponent<ConfirmDialog>().Markup));
            await dialogs.InvokeAsync(()=>dialogs.FindComponent<ConfirmDialog>().FindAll("button")
                .Single(x=>x.TextContent.Trim()=="Нет").ClickAsync(new MouseEventArgs()));
            await save;
            Assert.False(NewRoute());
            Assert.Single(writes);
            Assert.Single(b.JSInterop.Invocations[notify]);
            Assert.Empty(b.JSInterop.Invocations[exit]);
            failedDelivery=false;
            await Click("Повторить уведомление");
        }
        await save;
        host.WaitForAssertion(()=>Assert.True(NewRoute(),host.Find("body, .clay-entity-form-content").TextContent));
        Assert.Same(editor,host.FindComponent<SimFmtnForm>().Instance);
        Assert.Contains("parentidp=host",nav.Uri);
        host.WaitForAssertion(()=>Assert.Equal(1,attempts));
        Assert.Empty(host.FindAll(".clay-entity-form-content input:not([type=hidden])"));
        Assert.Empty(b.JSInterop.Invocations[exit]);
        Assert.Equal(deliveries,b.JSInterop.Invocations[notify].Count);
        Assert.Single(writes);
        Assert.Equal(create?SQLQueries.INSERT_SimFmtn:SQLQueries.UPDATE_SimFmtn,writes[0].Sql);
        Assert.Equal(create?second:first,writes[0].Key);
        Assert.Equal(0,loaded);
        await Click("Обновить");
        host.WaitForAssertion(()=>Assert.Equal(2,attempts));
        Assert.Equal(1,loaded);
        Assert.Single(writes);
        Assert.Equal(deliveries,b.JSInterop.Invocations[notify].Count);
        Assert.Equal(1,remote.CommittedTransactions);
        if(close)
        {
            host.WaitForAssertion(()=>Assert.Single(b.JSInterop.Invocations[exit]));
            return;
        }
        Assert.Empty(b.JSInterop.Invocations[exit]);
        Assert.Equal(second,host.FindAll(".clay-entity-form-content input:not([type=hidden])")[0].GetAttribute("value"));
        await host.FindAll(".clay-entity-form-content input:not([type=hidden])")[2].InputAsync("Вторая правка");
        await Click("Применить");
        Assert.Equal(2,writes.Count);
        Assert.Equal((SQLQueries.UPDATE_SimFmtn,second),writes[1]);
        Assert.Equal("Вторая правка",description);
        Assert.Equal(2,remote.CommittedTransactions);
        Assert.Empty(b.JSInterop.Invocations[exit]);
    }
}
