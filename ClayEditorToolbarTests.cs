using Bunit;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки общего набора команд без зависимостей от конкретной сущности.</summary>
public sealed class ClayEditorToolbarTests
{
    private static BunitContext Host()
    {
        var host=new BunitContext();
        host.JSInterop.Mode=JSRuntimeMode.Loose;
        host.Services.AddMudServices();
        return host;
    }

    private static RenderFragment Extra(string text)=>builder=>
    {
        builder.OpenComponent<ClayToolbarButton>(0);
        builder.AddAttribute(1,"Options",new ClayToolbarButtonOptions { Text=text });
        builder.CloseComponent();
    };

    /// <summary>Все пять мест вставки, меню и обычная панель без стандартных команд.</summary>
    [Fact]
    public async Task Positions()
    {
        await using var host=Host();
        var popovers=host.Render<MudPopoverProvider>();
        var plain=host.Render<ClayToolbar>(p=>p.AddChildContent(Extra("Команда")));
        Assert.Equal("Команда",plain.Find("button").TextContent.Trim());
        var editor=host.Render<ClayEditorToolbar>(p=>p
            .Add(x=>x.BeforeOk,b=>{
                b.OpenComponent<ClayMenu>(0);
                b.AddAttribute(1,"Icon",Icons.Material.Filled.ArrowDropDown);
                b.AddAttribute(2,"ButtonOptions",new ClayToolbarButtonOptions {Text="Операции"});
                b.AddAttribute(3,"ChildContent",(RenderFragment)(child=>child.AddContent(0,"Пункт")));
                b.CloseComponent();
            })
            .Add(x=>x.BeforeApply,Extra("Б"))
            .Add(x=>x.BeforeRefresh,Extra("В"))
            .Add(x=>x.BeforeCancel,Extra("Г"))
            .Add(x=>x.AfterCancel,Extra("Д")));
        Assert.Single(editor.FindAll(".clay-form-toolbar-bar"));
        Assert.Single(editor.FindComponents<ClayMenu>());
        Assert.Equal(new[]{"Операции","OK","Б","Применить","В","Обновить","Г","Отмена","Д"},
            editor.FindAll("button").Select(x=>x.TextContent.Trim()));
        await editor.FindAll("button").First().ClickAsync(new MouseEventArgs());
        popovers.WaitForAssertion(()=>Assert.Contains("Пункт",popovers.Markup));
    }

    /// <summary>Повторная команда записи не дублирует запись. Обновление дожидается результата.</summary>
    [Theory,InlineData(true),InlineData(false)]
    public async Task Overlap(bool ok)
    {
        await using var host=Host();
        host.Render<MudPopoverProvider>();
        var log=new List<string>();
        var gate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor=host.Render<ClayEditorToolbar>(p=>p.Add(x=>x.Modified,true)
            .Add(x=>x.SaveAsync,()=>{log.Add("save");return gate.Task;})
            .Add(x=>x.ReadStateAsync,()=>Task.FromResult<ClayEditorState?>(new(true,1,1)))
            .Add(x=>x.OnSavedClose,()=>log.Add("close"))
            .Add(x=>x.OnDiscardClose,()=>log.Add("discard"))
            .Add(x=>x.OnReload,()=>log.Add("load"))
            .Add(x=>x.OnRefreshNotifications,()=>log.Add("notifications")));
        Task Click(string label)=>editor.FindAll("button").Single(x=>x.TextContent.Trim()==label).ClickAsync(new MouseEventArgs());
        var pending=Click("Применить");
        try
        {
            editor.WaitForAssertion(()=>Assert.Equal(new[]{"save"},log));
            await Click("OK");
            await Click("Обновить");
            Assert.Equal(new[]{"save"},log);
        }
        finally {gate.SetResult(ok);await pending;}
        Assert.Equal(ok ? new[]{"save","load","notifications"} : new[]{"save","notifications"},log);
        await Click("Обновить");
        Assert.Equal("notifications",log.Last());
    }

    /// <summary>При смене маршрута отложенная команда не выполняется для следующего владельца.</summary>
    [Fact]
    public async Task ChangeOwnerDuringCommit()
    {
        await using var host=Host();
        host.Render<MudPopoverProvider>();
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls=new List<string>();
        var editor=host.Render<ClayEditorToolbar>(p=>p.Add(x=>x.Modified,true)
            .Add(x=>x.OnCommit,(bool close)=>{calls.Add(close?"OK":"Apply");return gate.Task;})
            .Add(x=>x.OnEditorCancel,()=>calls.Add("Cancel"))
            .Add(x=>x.OnReload,()=>calls.Add("Load"))
            .Add(x=>x.OnRefreshNotifications,()=>calls.Add("Notify")));
        Task Click(string label)=>editor.FindAll("button").Single(x=>x.TextContent.Trim()==label).ClickAsync(new MouseEventArgs());
        var pending=Click("Применить");
        try
        {
            editor.WaitForAssertion(()=>Assert.Equal(new[]{"Apply"},calls));
            await Click("Отмена");
            var nav=(NavigationManager)host.Services.GetService(typeof(NavigationManager))!;
            await editor.InvokeAsync(()=>{nav.NavigateTo("/two");nav.NavigateTo("/");});
        }
        finally {gate.SetResult();await pending;}
        Assert.Equal(new[]{"Apply"},calls);
        await Click("Обновить");
        Assert.Equal(new[]{"Apply","Notify"},calls);
    }

    /// <summary>ET-19. Создание через Apply, новый ключ в URL и повторный ввод с обновлением через OK.</summary>
    [Fact]
    public async Task LocationCreateThenRename()
    {
        await using var host=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/LocationForm?id=0&idpp=7");
        using var remote=new ScriptedConnection(new([
            Script.Scalar(0),Script.Scalar(42),
            Script.Rows(Script.Row(("Id",42),("Name","Первое"),("LocationPath","Тест/Первое"))),
            Script.Scalar(0),Script.NonQuery()]),false){AllowTransactions=true};
        StoreActionTests.Setup(host,nav,remote);
        var page=host.Render<Kesco.App.Web.Locations.Components.Pages.Locations.LocationForm>();
        page.WaitForElement(".location-form-fields input");
        Task Click(string label)=>page.InvokeAsync(()=>page.FindAll(".clay-form-toolbar-button")
            .Single(x=>x.TextContent.Trim()==label).ClickAsync(new MouseEventArgs()));
        await page.Find(".location-form-fields input").InputAsync("Первое");
        await Click("Применить");
        Assert.Contains("id=42",nav.Uri);
        Assert.Contains("idpp=7",nav.Uri);
        Assert.Equal(1,remote.CommittedTransactions);
        Assert.Equal(3,remote.CommandLog.Count);
        Assert.Empty(host.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        await page.Find(".location-form-fields input").InputAsync("Второе");
        await Click("Обновить");
        Assert.Equal(3,remote.CommandLog.Count);
        await Click("OK");
        Assert.Equal(2,remote.CommittedTransactions);
        Assert.Equal(42,remote.ParameterLog.Last()["Id"]);
        Assert.Equal("Второе",remote.ParameterLog.Last()["Name"]);
        Assert.Single(host.JSInterop.Invocations["clayModelEquipmentForm.close"]);
    }
}
