using Bunit;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

internal static class ProjectWindow
{
    internal static Task Open(IRenderedComponent<ClaySelect<PersonFilterLookup,int?>> select)
    {
        var open=select.Instance.GetType().GetMethod("OpenAdvancedSearchAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        return select.InvokeAsync(()=>(Task)open.Invoke(select.Instance,null)!);
    }

    internal static async Task CancelAndClear(BunitContext ctx, IRenderedComponent<ClaySelect<PersonFilterLookup,int?>> field, Func<int?> value)
    {
        var service=ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        async Task Choose(int id,string name)
        {
            var pending=Open(field);
            var key=ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"].Last().Arguments[1]!.ToString()!;
            var result=await service.ApplyAsync(key,1,JsonSerializer.SerializeToElement(new[]{new{value=id,label=name}}));
            Assert.Equal("Accepted",result);
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(id,value());
        }
        await Choose(1,"Альфа");
        await field.Find("input").InputAsync("");
        await field.Find("input").InputAsync("Про");
        Assert.Equal(1,value());
        var open=Open(field);
        var request=ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"].Last();
        Assert.Contains("selectedid=1",request.Arguments[0]!.ToString());
        await service.CancelAsync(request.Arguments[1]!.ToString()!);
        await open.WaitAsync(TimeSpan.FromSeconds(5));
        await field.Find("input").BlurAsync(new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
        Assert.Equal("Альфа",field.Find("input").GetAttribute("value"));
        Assert.Equal(1,value());
        await Choose(2,"Бета");
        await field.InvokeAsync(field.Instance.ClearAsync);
        Assert.Null(value());
    }

    internal static async Task Reject(BunitContext context, Task pending)
    {
        var key=Assert.Single(context.JSInterop.Invocations["claySelectAdvancedSearch.open"]).Arguments[1]!.ToString()!;
        var service=context.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var response=JsonSerializer.SerializeToElement(new[]{new{value=21,label="Другой проект"}});
        Assert.Equal("Stale",await service.ApplyAsync(key,1,response));
        await service.CancelAsync(key);
        await pending.WaitAsync(TimeSpan.FromSeconds(4));
    }
}
