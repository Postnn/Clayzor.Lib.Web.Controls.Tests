using Bunit;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Entities.Stores;
using Microsoft.AspNetCore.Components.Web;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Отмена и ошибка чтения последней доступной страницы после сокращения.</summary>
public sealed class Store150RecoveryTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>Три команды формы для независимой проверки строк с пустым значением, X и NULL.</summary>
    [Theory, InlineData(23), InlineData(24)]
    public async Task Predicates(int mode)
    {
        using var users = new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows(),
            Script.Rows(Script.Row(("Name","StoreSrchChecked"),("Value","Text")),
                Script.Row(("Name","StoreSrchTextMode"),("Value",mode.ToString())))]),false)
        { FallbackEntry=Store146Screen.Employee(54) };
        using var remote = new ScriptedConnection(new([Script.Rows(),Script.Rows(),Script.Rows()]),false);
        await using var view = new Store146Screen("clid=11",users,remote);
        view.Find();
        view.Input("X");
        await view.BeginFind();
        view.Input("");
        await view.BeginFind();
        Assert.Equal(3,remote.CommandLog.Count);
        for (var i=0;i<3;i++)
            output.WriteLine("S150 "+System.Text.Json.JsonSerializer.Serialize(new{mode,i,sql=remote.CommandLog[i],args=remote.ParameterLog[i]}));
    }

    private static ScriptEntry Rows(int total,int first,int count) => Script.Rows(Enumerable.Range(first,count)
        .Select(id=>Script.Row(("Id",id),("Name",$"row-{id}!"),("Total",total))).ToArray());

    private sealed class Late(bool failure) : ScriptedDataReader(Rows(57,51,7).Rows!)
    {
        internal readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Cancelled=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Delivered;

        /// <inheritdoc/>
        public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            using var registration=cancellationToken.Register(()=>Cancelled.TrySetResult());
            Started.TrySetResult();
            await Release.Task;
            if(failure) throw SqlExceptionFactory.Create(547,"late");
            if(!Read()) return false;
            Delivered++;
            return true;
        }

        /// <inheritdoc/>
        public override Task<bool> NextResultAsync(CancellationToken cancellationToken)=>Task.FromResult(false);
    }

    /// <summary>На странице 4 потеряны строки, повтор страницы 2 не должен пережить изменение текста.</summary>
    [Theory,InlineData("data"),InlineData("error"),InlineData("cancel"),InlineData("current")]
    public async Task Pending(string outcome)
    {
        var late=new Late(outcome is "error" or "current");
        var blocked=outcome=="cancel"
            ? new ScriptEntry{Started=late.Started,Release=late.Release,Rows=Rows(57,51,7).Rows}
            : new ScriptEntry{ReaderFactory=()=>late};
        using var remote=new ScriptedConnection(new([Rows(151,1,50),Script.Rows(),Rows(57,1,50),blocked,
            Rows(1,401,1),Rows(1,402,1)]),false);
        await using var view=new Store146Screen("StoreExcept=403&Search=A",
            new(new([Store146Screen.Employee(54),Script.Rows()]),false),remote);
        await view.BeginFind();
        var read=view.Page.FindAll(".clay-grid-paginator button").Last().ClickAsync(new MouseEventArgs());
        var timeout=TimeSpan.FromSeconds(6);
        Task next=Task.CompletedTask;
        try
        {
            await late.Started.Task.WaitAsync(timeout);
            Assert.Equal(51L,remote.ParameterLog.Last()["Start"]);
            if(outcome!="current")
            {
                view.Input("B");
                next=view.BeginFind();
                if(outcome!="cancel") await late.Cancelled.Task.WaitAsync(timeout);
                if (outcome!="cancel")
                {
                    Assert.False(next.IsCompleted);
                    view.Page.WaitForAssertion(()=>Assert.Empty(view.Page.FindAll("#stores-search [data-store-id]")));
                }
                if(outcome=="cancel") await read.WaitAsync(timeout);
            }
        }
        finally
        {
            late.Release.TrySetResult();
            await Task.WhenAll(read,next).WaitAsync(timeout);
        }
        Assert.Equal(outcome=="data"?7:0,late.Delivered);
        Assert.Empty(view.Page.FindAll("[aria-label='Загрузка складов']"));
        if (outcome=="current")
        {
            Assert.Empty(view.Page.FindAll("#stores-search [data-store-id]"));
            await view.BeginFind();
        }
        Assert.Equal(401,Assert.Single(view.Page.FindComponent<ClayGrid<object>>().Instance.Items.Cast<Clayzor.Lib.Entities.Entity>()).Id);
        Assert.Equal(outcome=="current"?"%A%":"%B%",remote.ParameterLog.Last()["Pattern"]);
        view.Input("C");
        await view.BeginFind();
        Assert.Equal(402,Assert.Single(view.Page.FindComponent<ClayGrid<object>>().Instance.Items.Cast<Clayzor.Lib.Entities.Entity>()).Id);
        Assert.All(remote.ParameterLog,x=>Assert.Equal(403,x["Excluded1"]));
        Assert.Equal(6,remote.CommandLog.Count);
    }
}
