using System.Data.Common;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Дополнительная регрессия в реальной форме Users при ограничениях одиночного возврата.</summary>
public sealed class CandidatePageTests
{
    /// <summary>Доступны все разрешённые строки после повторных запросов на уменьшенном размере страницы.</summary>
    [Fact]
    public async Task FilteredSearchBeforePagingAndLateResult()
    {
        DapperColumnMapper.Initialize();
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count=0;
        var queries=new List<string>();
        var fake=new ScriptedConnection([],false)
        {
            Respond=cmd=>
            {
                object? Get(string key)=>cmd.Parameters.Cast<DbParameter>()
                    .Single(p=>p.ParameterName.TrimStart('@')==key).Value;
                if (cmd.CommandText==SQLQueries.SP_Сотрудники_Поиск)
                {
                    Assert.Equal("012",Get("Состояние"));
                    var term=(string)Get("Search")!;
                    count=term=="ожидание"?9:int.Parse(term);
                    queries.Add(term);
                    return Script.Rows(Enumerable.Range(1,count+1).Select(i=>
                        Script.Row(("КодСотрудника",i),("Сотрудник",$"Сотрудник {i:000}"))).ToArray());
                }
                if (!cmd.CommandText.Contains("AS Colleague",StringComparison.Ordinal)) return Script.Rows();
                Assert.Equal(true,Get("Login"));
                Assert.Equal(DBNull.Value,Get("Company"));
                var slow=queries.Last()=="ожидание";
                return new ScriptEntry
                {
                    Started=slow?entered:null,Release=slow?released:null,IgnoreCancellation=true,
                    Rows=[..Enumerable.Range(1,count).Select(i=>Script.Row(("Id",i),("Colleague",i==count)))]
                };
            }
        };
        await using var b=new BunitContext();
        b.JSInterop.Mode=JSRuntimeMode.Loose;
        b.Services.AddMudServices();
        b.Services.AddMudExtensions();
        var config=new ConfigurationBuilder().Build();
        b.Services.AddSingleton<IConfiguration>(config);
        b.Services.AddClayTree(config);
        b.Services.AddSingleton(new ClayAppSettings());
        b.Services.AddSingleton<ClayErrorService>();
        b.Services.AddSingleton<ISqlErrorHandler>(sp=>sp.GetRequiredService<ClayErrorService>());
        b.Services.AddSingleton<ClayFormWindowService>();
        b.Services.AddSingleton(new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>fake));
        b.Services.GetRequiredService<NavigationManager>().NavigateTo(
            "/search?return=1&search=11&userstate=3&HasLogin=1&SortColleagues=1&returnFormat=items");
        var page=b.Render<Search>();
        var timeout=TimeSpan.FromSeconds(8);
        var shell="#users-search-grid";
        var size=page.WaitForElement(shell+" .clay-grid-paginator input",timeout);
        await size.ChangeAsync(new ChangeEventArgs { Value="5" });
        int[] Shown()=>page.FindAll(shell+" tbody a").Select(el=>int.Parse(el.TextContent.Trim().Split(' ')[1])).ToArray();
        page.WaitForAssertion(()=>Assert.Equal(5,Shown().Length),timeout);
        async Task SearchAsync(string term)
        {
            await page.Find(".users-search-input input").InputAsync(term);
            await page.Find(".users-search-input").KeyDownAsync(new KeyboardEventArgs { Key="Enter" });
        }
        foreach (var total in new[]{8,1,0,5,9,10,11,50,51})
        {
            await SearchAsync(total.ToString());
            page.WaitForAssertion(()=>Assert.Equal(total,page.FindComponent<ClayGrid<EmployeeSearchRow>>().Instance.TotalCount),timeout);
            List<int> found=[];
            for (int offset=0;offset<Math.Max(total,1);offset+=5)
            {
                if (offset>0)
                {
                    var next=page.FindAll(shell+" .clay-grid-paginator button")[^2];
                    await next.ClickAsync(new MouseEventArgs());
                }
                var visible=Shown();
                Assert.Equal(Math.Min(total-offset,5),visible.Length);
                found.AddRange(visible);
            }
            Assert.Equal(Enumerable.Range(1,total),found.Order());
            if (total>0) Assert.Equal(total,found[0]);
        }
        var pending=SearchAsync("ожидание");
        await entered.Task.WaitAsync(timeout);
        var newer=SearchAsync("8");
        try
        {
            page.WaitForAssertion(()=>Assert.Equal("8",page.Find(".users-search-input input").GetAttribute("value")),timeout);
            Assert.False(pending.IsCompleted);
        }
        finally { released.TrySetResult();await pending;await newer; }
        page.WaitForAssertion(()=>Assert.Equal(new[]{8,1,2,3,4},Shown()),timeout);
        await SearchAsync("1");
        Assert.Equal(1,Assert.Single(Shown()));
        Assert.Equal(new[]{"ожидание","8","1"},queries.TakeLast(3));
    }
}
