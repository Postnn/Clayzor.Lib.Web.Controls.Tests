using Bunit;
using Clayzor.Lib.Entities.Documents.SZ;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Docs.Payments;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests.Payments;

/// <summary>Оба диалога платежа с управляемым справочником и отрисовкой в bUnit без SQL.</summary>
public sealed class PositionTests
{
    private sealed class Choices:ISzDirectory
    {
        internal readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<Choice[]> Held=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Returned=new(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<Choice[]> ISzDirectory.Find(SzFilter filter,string search,int? id,CancellationToken ct)
        {
            if(id==10)
            {
                Started.TrySetResult();
                try{return await Held.Task;}
                finally{Returned.TrySetResult();}
            }
            return [new Choice{Id=11,Title="Второй вариант",Fraction=0.1m}];
        }
        Task<bool> ISzDirectory.MayCreate(int recipient,CancellationToken ct)=>throw new NotSupportedException();
        Task<int?> ISzDirectory.Previous(int payer,int id,DateOnly day,CancellationToken ct)=>throw new NotSupportedException();
    }

    private static IRenderedComponent<MudDialogProvider> Host(BunitContext ctx,Choices source)
    {
        ctx.JSInterop.Mode=JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddScoped<ClayErrorService>();
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<ClayFormWindowService>();
        ctx.Services.AddSingleton<ISzDirectory>(source);
        ctx.Render<MudPopoverProvider>();
        return ctx.Render<MudDialogProvider>();
    }

    private static Task<IDialogReference> Open(BunitContext ctx,IRenderedComponent<MudDialogProvider> host,
        string key,Allocation? row,decimal? amount=null)
    {
        var service=ctx.Services.GetRequiredService<IDialogService>();
        return host.InvokeAsync(()=>service.ShowAsync<PositionDialog>("Позиция",new DialogParameters<PositionDialog>
        {
            {x=>x.Filter,new SzFilter(key,new DateOnly(2026,1,1),2)},
            {x=>x.Initial,row},
            {x=>x.DefaultAmount,amount},
            {x=>x.IsCurrent,()=>Task.FromResult(true)}
        }));
    }

    private static AngleSharp.Dom.IElement Command(IRenderedComponent<MudDialogProvider> view,string label)=>
        view.FindAll(".clay-dialog-actions button").Single(b=>b.TextContent.Trim()==label);

    /// <summary>Во время поиска нельзя принять неполную строку. Запоздалый результат не заменяет следующую.</summary>
    [Theory]
    [InlineData("vat",false)]
    [InlineData("budget",false)]
    [InlineData("vat",true)]
    [InlineData("budget",true)]
    public async Task SwitchWhileLoading(string key,bool failure)
    {
        await using var ctx=new BunitContext();
        var source=new Choices();
        var host=Host(ctx,source);
        var first=Open(ctx,host,key,new(10,31m));
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        host.WaitForElement(".clay-dialog-actions");
        Assert.True(Command(host,"OK").HasAttribute("disabled"));
        Command(host,"OK").Click();
        Command(host,"Отмена").Click();
        var second=await Open(ctx,host,key,new(11,55m)).WaitAsync(TimeSpan.FromSeconds(4));
        host.WaitForAssertion(()=>Assert.False(Command(host,"OK").HasAttribute("disabled")));
        if(failure)source.Held.SetException(new IOException("Запоздалый отказ"));
        else source.Held.SetResult([new Choice{Id=10,Title="Первый вариант",Fraction=0.2m}]);
        await source.Returned.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True((await (await first).Result)!.Canceled);
        await host.InvokeAsync(async ()=>await Task.Yield());
        Assert.False(ctx.Renderer.UnhandledException.IsCompleted);
        Assert.False(second.Result.IsCompleted);
        Command(host,"OK").Click();
        var result=await second.Result.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(new Allocation(11,55m,key=="vat"?5m:null),Assert.IsType<Allocation>(result!.Data));
    }

    /// <summary>Предусловия кнопки OK проверяются и для поступившего события, и при повторном открытии.</summary>
    [Theory]
    [InlineData("vat")]
    [InlineData("budget")]
    public async Task Invalid(string key)
    {
        await using var ctx=new BunitContext();
        var host=Host(ctx,new());
        foreach(var value in new[]{"","0","-1","1,235","3,","abc","18"})
        {
            var missingItem=value=="18";
            var row=missingItem?null:new Allocation(11,31m);
            var opened=await Open(ctx,host,key,row);
            host.WaitForElement(".clay-dialog-actions");
            if(!missingItem)host.WaitForAssertion(()=>Assert.False(Command(host,"OK").HasAttribute("disabled")));
            await host.FindAll("input").Last().InputAsync(new ChangeEventArgs{Value=value});
            host.WaitForAssertion(()=>Assert.True(Command(host,"OK").HasAttribute("disabled")));
            Assert.Equal(value,host.FindComponent<ClayTextBox>().Instance.Value??"");
            Assert.Contains(missingItem?key=="vat"?"Выберите ставку":"Выберите статью":"положительную сумму",host.Markup);
            var old=host.FindAll("input").Last().GetAttribute("value");
            Command(host,"OK").Click();
            Assert.False(opened.Result.IsCompleted);
            Assert.Equal(old,host.FindAll("input").Last().GetAttribute("value"));
            Command(host,"Отмена").Click();
            Assert.True((await opened.Result)!.Canceled);
        }
    }

    /// <summary>Ошибка текущего чтения видна в собственном диалоге и не превращается в выбор.</summary>
    [Theory]
    [InlineData("vat")]
    [InlineData("budget")]
    public async Task CurrentFailure(string key)
    {
        await using var ctx=new BunitContext();
        var source=new Choices();
        var host=Host(ctx,source);
        var pending=Open(ctx,host,key,new(10,31m));
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        source.Held.SetException(new IOException("Тест чтения"));
        var active=await pending.WaitAsync(TimeSpan.FromSeconds(4));
        host.WaitForAssertion(()=>Assert.Contains("Повторите выбор",host.Markup));
        Assert.False(ctx.Renderer.UnhandledException.IsCompleted);
        Assert.True(Command(host,"OK").HasAttribute("disabled"));
        Assert.Equal(31m,PositionAmount.Read(host.FindComponent<ClayTextBox>().Instance.Value));
        Command(host,"Отмена").Click();
        Assert.True((await active.Result)!.Canceled);
        var next=await Open(ctx,host,key,new(11,55m));
        host.WaitForAssertion(()=>Assert.False(Command(host,"OK").HasAttribute("disabled")));
        Assert.DoesNotContain("Повторите выбор",host.Markup);
        Command(host,"OK").Click();
        var result=await next.Result.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(11,Assert.IsType<Allocation>(result!.Data).Item);
    }

    /// <summary>Исправление суммы не требует ухода с поля. Передаётся только исправленное значение.</summary>
    [Theory]
    [InlineData("vat","12,21")]
    [InlineData("budget","12.21")]
    public async Task BeforeBlur(string key,string text)
    {
        await using var ctx=new BunitContext();
        var host=Host(ctx,new());
        var opened=await Open(ctx,host,key,new(11,31m));
        host.WaitForElement(".clay-dialog-actions");
        await host.FindAll("input").Last().InputAsync(new ChangeEventArgs{Value="1,235"});
        Assert.True(Command(host,"OK").HasAttribute("disabled"));
        await host.FindAll("input").Last().InputAsync(new ChangeEventArgs{Value=text});
        Command(host,"OK").Click();
        var accepted=await opened.Result.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(new Allocation(11,12.21m,key=="vat"?1.11m:null),Assert.IsType<Allocation>(accepted!.Data));
    }
}
