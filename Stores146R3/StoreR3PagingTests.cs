using System.Data.Common;
using System.Reflection;
using Bunit;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Xunit.Abstractions;
using Search = Kesco.App.Web.Stores.Components.Pages.Search;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Управляемый первый запрос неизменного сценария G1 и повторная потеря страницы.</summary>
public sealed class StoreR3PagingTests(ITestOutputHelper trace)
{
    /// <summary>Воспроизводит проверку до завершения Click без подмены формы, обработчика и ожидаемых строк.</summary>
    [Fact]
    public async Task HeldFirstRead()
    {
        var fixture=new StoreG1PaginationTests();
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        // Точка задержки в штатном тестовом транспорте. Исходная проверка не имеет публичного конструктора с DI.
        var db=(ScriptedConnection)typeof(StoreG1PaginationTests).GetField("_db",flags)!.GetValue(fixture)!;
        var page=(IRenderedComponent<Search>)typeof(StoreG1PaginationTests).GetField("_page",flags)!.GetValue(fixture)!;
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned=false;
        ScriptEntry Respond(DbCommand command)
        {
            var next=db.DequeueEntry();
            if(db.CommandLog.Count!=0) return next;
            return new ScriptEntry{Rows=next.Rows,Started=started,Release=release,SetReaderOutputs=_=>returned=true};
        }
        typeof(ScriptedConnection).GetProperty("Respond",flags)!.SetValue(db,(Func<DbCommand,ScriptEntry>)Respond);
        var timeout=TimeSpan.FromSeconds(10);
        try
        {
            Assert.Empty(db.CommandLog);
            var prior=page.RenderCount;
            var test=fixture.SingleTotalAcrossPages();
            try
            {
                await started.Task.WaitAsync(timeout);
                page.WaitForElement("[aria-label='Загрузка складов']",timeout);
                Assert.Single(db.CommandLog);
                Assert.Equal(1L,Assert.Single(db.ParameterLog)["Start"]);
                Assert.False(returned);
                Assert.Empty(page.FindAll("#stores-search tbody tr"));
                Assert.True(page.RenderCount>prior);
                trace.WriteLine($"pending renders={prior}->{page.RenderCount}, commands=1, rows=0, test={test.Status}");
            }
            finally
            {
                release.TrySetResult();
            }
            await test.WaitAsync(timeout);
            Assert.True(returned);
            Assert.Equal(7,db.CommandLog.Count);
            Assert.Equal(new long[]{1,1,1,6,1,1,1},db.ParameterLog.Select(p=>(long)p["Start"]!));
            Assert.Equal(5,page.FindAll("#stores-search tbody tr").Count);
            Assert.Single(page.Find(".clay-search-panel").TextContent.Split("Всего:").Skip(1));
            Assert.Contains("Всего: 8 записей",page.Find(".clay-search-panel").TextContent);
            trace.WriteLine($"complete renders={page.RenderCount}, commands=7, rows=5, total=8");
        }
        finally { await ((IAsyncLifetime)fixture).DisposeAsync(); }
    }

    /// <summary>Следующая команда разрешена при обоих исходах. Непустая выдача имеет ровно один счётчик.</summary>
    [Theory, InlineData(false),InlineData(true)]
    public async Task Recalculate(bool vanishAgain)
    {
        ScriptEntry Page(int total,int first,int count) => Script.Rows(Enumerable.Range(first,count)
            .Select(x=>Script.Row(("Id",x),("Name",$"S{x}"),("Total",total))).ToArray());
        using var remote=new ScriptedConnection(new([Page(101,1,50),Script.Rows(),Page(100,1,50),
            vanishAgain?Script.Rows():Page(100,51,50),Page(4,1,4)]),false);
        await using var view=new Store146Screen("StoreExcept=404",new(new([Store146Screen.Employee(54),Script.Rows()]),false),remote);
        void Check(int total,int first,int count)
        {
            var grid=view.Page.FindComponent<ClayGrid<object>>().Instance;
            Assert.Equal(total,grid.TotalCount);
            Assert.Equal(Enumerable.Range(first,count),grid.Items.Cast<Clayzor.Lib.Entities.Entity>().Select(x=>x.Id));
            var text=view.Page.Find(".clay-search-panel").TextContent;
            Assert.Equal(1,text.Split("Всего:").Length-1);
            Assert.Contains($"Всего: {total} записей",text);
            Assert.Equal(count,view.Page.FindAll("#stores-search tbody tr").Count);
        }
        await view.BeginFind();
        Check(101,1,50);
        await view.Page.FindAll(".clay-grid-paginator button").Last().ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(new long[]{1,101,1,51},remote.ParameterLog.Select(p=>(long)p["Start"]!));
        if(vanishAgain)
        {
            Assert.Empty(view.Page.FindAll("#stores-search [data-store-id]"));
            Assert.Contains("Список снова изменился",view.Page.Markup);
            Assert.DoesNotContain("Всего:",view.Page.Markup);
        }
        else Check(100,51,50);
        await view.BeginFind();
        Assert.Equal(5,remote.CommandLog.Count);
        Assert.All(remote.ParameterLog,p=>Assert.Equal(404,p["Excluded1"]));
        Check(4,1,4);
    }
}
