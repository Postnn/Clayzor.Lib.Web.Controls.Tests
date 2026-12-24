using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.Stores;
using Kesco.App.Web.Stores.Components;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Смена владельца настройки и зависимого выбора.</summary>
public sealed class StoreOwnerTests
{
    /// <summary>При исчезновении сотрудника или смене SID неподтверждённый ключ не записывается.</summary>
    [Theory, InlineData(false,false), InlineData(true,false), InlineData(false,true), InlineData(true,true)]
    public async Task Recheck(bool partial,bool absent)
    {
        ScriptEntry Actor(int id) => Script.Rows(Script.Row(("КодСотрудника",id)));
        Queue<ScriptEntry> script=new([Script.Rows()]);
        if (partial) { script.Enqueue(Actor(3)); script.Enqueue(Script.NonQuery()); }
        script.Enqueue(absent ? Script.Rows() : Actor(4));
        using var remote=new ScriptedConnection(script,false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var data=new StorePreferences(db,new(){Id=3},()=>Task.FromResult<string?>("fixture"));
        var owner=new StoreOwner(3,11,false);
        var session=new StorePreferenceSession(data);
        await session.OpenAsync(owner);
        if (partial) session.Edit("StoreSrchText","A");
        session.Edit("StoreSrchResults","5");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>session.PageCloseAsync());
        await session.PageCloseAsync();
        Assert.Equal(partial?1:0,remote.CommandLog.Count(x=>x.Contains("INSERT")));
        Assert.Equal(partial?"A":null,session.Values.GetValueOrDefault("StoreSrchText"));
        Assert.False(session.Values.ContainsKey("StoreSrchResults"));
    }

    /// <summary>Реальный ClaySelect теряет подпись A при переходе к Б, поздняя выдача не применяется к новой A.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task CompanyRoundTrip(bool error)
    {
        using var ctx=new BunitContext();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode=JSRuntimeMode.Loose;
        var waiting=new TaskCompletionSource<StoreOption[]>();
        var completed=new TaskCompletionSource();
        var generation=0;
        var changes=new List<int?>();
        StoreSelectDataSource Create(StoreScope scope)
        {
            var current=++generation;
            return new(scope,async (s,_,id,_,token)=>
            {
                if (current==1 && id==null)
                {
                    try { return await waiting.Task; }
                    finally { completed.TrySetResult(); }
                }
                return [new StoreOption{ Id=s.Ids.Single()+10,Name="Отдел "+current }];
            });
        }
        var cut=ctx.Render<StoreDepartmentSelect>(p=>p.Add(x=>x.Company,1).Add(x=>x.InitialId,11)
            .Add(x=>x.CreateSource,Create).Add(x=>x.DepartmentChanged,(int? id)=>changes.Add(id)));
        string? Value()=>cut.Find("input").GetAttribute("value");
        Assert.Equal("Отдел 1",Value());
        var previous=cut.FindComponent<ClaySelect<StoreOption,int?>>().Instance.ValueChanged;
        cut.Find(".clay-select-button").Click();
        Assert.Contains("Загрузка",cut.Markup);
        cut.Render(p=>p.Add(x=>x.Company,2));
        Assert.Equal("",Value());
        Assert.Null(changes.Last());
        cut.Find(".clay-select-button").Click();
        cut.WaitForElement(".clay-select-option").Click();
        Assert.Equal(12,changes.Last());
        cut.Render(p=>p.Add(x=>x.Company,1));
        Assert.Null(changes.Last());
        await cut.InvokeAsync(()=>previous.InvokeAsync(11));
        if (error) waiting.SetException(new FormatException("старый ответ"));
        else waiting.SetResult([new(){Id=11,Name="Старое"}]);
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("",Value());
        Assert.Null(changes.Last());
        cut.Find(".clay-select-button").Click();
        cut.WaitForElement(".clay-select-option").Click();
        Assert.Equal(11,changes.Last());
        Assert.Equal("Отдел 3",Value());
        Assert.DoesNotContain("старый ответ",cut.Markup);
    }

    /// <summary>Максимум 500 плюс контрольная строка. Неполный массив не выдаётся за весь результат.</summary>
    [Theory, InlineData(499), InlineData(500), InlineData(501)]
    public async Task Limit(int count)
    {
        using var source=new StoreSelectDataSource(new(StoreCatalog.Storage,[],[]),(_,_,_,take,_)=>
            Task.FromResult(Enumerable.Range(1,Math.Min(count,take)).Select(i=>new StoreOption{Id=i}).ToArray()));
        foreach (var limit in new[]{499,500})
        {
            var result=await source.SearchAsync(new(){Limit=limit});
            Assert.Equal(Math.Min(count,limit),result.Items.Count);
            Assert.Equal(count>limit,result.HasMore);
        }
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>source.SearchAsync(new(){Limit=501}));
        Assert.Equal(count>500,(await source.ExpandPageAsync("")).HasMore);
        if (count>500) await Assert.ThrowsAsync<InvalidOperationException>(()=>source.ExpandAsync(""));
        else Assert.Equal(count,(await source.ExpandAsync("")).Length);
    }
}
