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
}
