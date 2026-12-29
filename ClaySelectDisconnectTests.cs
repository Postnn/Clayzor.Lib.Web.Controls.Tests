using Bunit;
using Clayzor.Lib.Web.Controls.Components.Select;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Освобождение настоящего селектора после разрыва соединения не завершает circuit ошибкой.</summary>
public sealed class ClaySelectDisconnectTests
{
    private sealed record Choice(int Key,string Text);

    /// <summary>Браузер закрыл вкладку между вызовом unregister и получением подтверждения.</summary>
    [Fact]
    public async Task UnregisterCancelledOnTabClose()
    {
        await using var b=new BunitContext();
        b.Services.AddMudServices();
        b.JSInterop.Mode=JSRuntimeMode.Loose;
        var remove=b.JSInterop.SetupVoid("claySelect.unregister",_=>true);
        int callbacks=0;
        var page=b.Render<ClaySelect<Choice,int?>>(p=>p
            .Add(x=>x.Items,[new(23,"Выбранное значение")])
            .Add(x=>x.Value,23)
            .Add(x=>x.ValueSelector,row=>row.Key)
            .Add(x=>x.TextSelector,row=>row.Text)
            .Add(x=>x.ValueChanged,_=>callbacks++));
        Assert.Equal("Выбранное значение",page.Find("input").GetAttribute("value"));
        remove.SetException(new TaskCanceledException());
        await page.InvokeAsync(async ()=>await ((IAsyncDisposable)page.Instance).DisposeAsync());
        Assert.Single(remove.Invocations);
        Assert.Equal(0,callbacks);
    }
}
