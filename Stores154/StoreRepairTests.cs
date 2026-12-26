using Clayzor.Lib.Web.Controls.Components.Filter;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессии #154 R2 на одной форме с отдельными каналами пользователя и складов.</summary>
public sealed class StoreRepairTests(ITestOutputHelper trace)
{
    private static ScriptedConnection Results()=>new(new(),false){ Respond=cmd=>
    {
        if(!cmd.Parameters.Contains("Start"))
            return cmd.Parameters.Contains("Ids1")
                ? Script.Rows(Script.Row(("Id",80),("Name","Unit")))
                : Script.Rows(Script.Row(("КодЛица",71),("Кличка","North")));
        int[] ids=cmd.CommandText.Contains("s.IBAN IS NOT NULL")?[12,15,20,22,29]:[12,51,15,20,52,22,29];
        int start=Convert.ToInt32(cmd.Parameters["Start"].Value);
        return Script.Rows(ids.Skip(start-1).Take(2).Select(id=>Script.Row(("Id",id),("Name","D"+id),
            ("KeeperId",9),("Keeper","Keeper"),("Total",ids.Length))).ToArray());
    }};
    private void Capture(StoreStageScreen v,string tag)
    {
        trace.WriteLine("R2FORM "+System.Text.Json.JsonSerializer.Serialize(new{tag,sql=v.Persons.CommandLog.Last(),args=v.Persons.ParameterLog.Last()}));
    }

    /// <summary>Фактические страницы, флажки и Parse при конкуренции трёх источников.</summary>
    [Theory,InlineData("_StoreSrchQuery=802",true,true),InlineData("StoreSrchQuery=802",true,false),
        InlineData("_StoreSrchQuery=802",false,false)]
    public async Task Priority(string query,bool saved,bool both)
    {
        var profile=new Dictionary<string,string>{{"StoreSrchResults","2"}};
        if(saved){profile["StoreSrchChecked"]="Query";profile["StoreSrchQuery"]="801,802";}
        await using var v=new StoreStageScreen("clid=11&"+query,Results(),profile:profile);
        await v.Find();
        var ids=new List<int>();
        for(int i=0;i<(both?3:4);i++)
        {
            if(i!=0) await v.Next();
            Capture(v,both?"both":"single");
            var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
            ids.AddRange(grid.Items.Cast<Clayzor.Lib.Entities.Entity>().Select(x=>x.Id));
            Assert.Equal(both?5:7,grid.TotalCount);
        }
        Assert.Equal(both?new[]{12,15,20,22,29}:new[]{12,51,15,20,52,22,29},ids);
        var description=v.Page.Find(".store-description").TextContent;
        Assert.Equal(both,description.Contains("С IBAN"));
        Assert.Contains("С местом",description);
        Assert.Empty(v.Page.FindAll(".store-expand"));
        var catalog=new StoreQueryCatalog(v.Services.GetRequiredKeyedService<DbManager>("DS_user"),
            v.Services.GetServices<StoreQueryRule>(),()=>Task.FromResult("fixture"));
        var parsed=StoreSearchEntry.Parse(new Uri("http://localhost/?"+query),profile,new(2028,2,29),catalog);
        Assert.Equal(both?new[]{801,802}:new[]{802},parsed.Filter.Query);
    }

    /// <summary>Прямой пустой ключ не разрешает обход обязательного ограничения.</summary>
    [Fact]
    public async Task EmptyQuery()
    {
        await using var v=new StoreStageScreen("StoreSrchQuery=&_StoreSrchQuery=802",Results(),
            profile:new(){{"StoreSrchChecked","Query"},{"StoreSrchQuery","801,802"}});
        Assert.Empty(v.Page.FindAll(Store146Screen.Form));
        Assert.Empty(v.Persons.CommandLog);
    }

    /// <summary>Отказ именно при раскрытии. Доставляем все старые команды и проверяем повтор.</summary>
    [Theory,InlineData("rights"),InlineData("type"),InlineData("offline")]
    public async Task Refresh(string cause)
    {
        await using var v=new StoreStageScreen("StoreSrchQuery=801,802&StoreSrchResults=2",Results());
        await v.Find();
        var page=v.Page.FindComponent<ClayGrid<object>>().Instance.OnQueryChanged;
        var buttons=v.Page.FindComponents<MudButton>();
        var link=buttons.First(b=>b.Markup.Contains("Keeper")).Instance.OnClick;

        v.Offline=cause=="offline";v.Foreign=cause=="type";v.Allowed=cause!="rights";
        await v.Find();
        var calls=new List<string>();
        var cursor=v.JSInterop.Invocations.Count;
        var reads=v.Users.CommandLog.Count;
        void Observe(string step)
        {
            var next=v.JSInterop.Invocations.Skip(cursor).Select(x=>x.Identifier).ToArray();
            cursor+=next.Length;
            calls.AddRange(next);
            trace.WriteLine(step+" "+string.Join(",",next));
        }
        await v.Page.InvokeAsync(()=>link.InvokeAsync(new MouseEventArgs()));
        Observe("link");
        await v.Page.InvokeAsync(()=>page.InvokeAsync(new ClayDataQuery { PageSize=2,SortColumns=[new("Name",false)] }));
        Observe("sort");
        await v.Page.InvokeAsync(()=>page.InvokeAsync(new ClayDataQuery{PageNumber=2,PageSize=2}));
        Observe("page");
        // После сброса строк меню колонок отключают свои обработчики MudBlazor.
        Assert.All(calls,identifier=>Assert.True(identifier.StartsWith("mud") || identifier=="clayGridColumnDrag.init",identifier));
        Assert.DoesNotContain(v.JSInterop.Invocations,x=>x.Identifier=="clayFormWindow.open");
        Assert.Equal(reads,v.Users.CommandLog.Count);
        trace.WriteLine($"stale: windows=0 persons={v.Persons.CommandLog.Count} writes={v.Writes.Count}");
        Assert.Single(v.Persons.CommandLog);
        Assert.Empty(v.Writes);
        Assert.Empty(v.Page.FindAll("#stores-search [data-store-id]"));
        Assert.True(v.Page.Markup.Contains("Повтор") || v.Page.Markup.Contains("недоступно"));
        Assert.Empty(v.Page.FindAll(".store-expand"));
        v.Offline=v.Foreign=false;v.Allowed=true;

        await v.Find();
        Assert.Equal(2,v.Persons.CommandLog.Count);
        Assert.Contains("s.IBAN IS NOT NULL",v.Persons.CommandLog.Last());
        Assert.Contains("s.КодМестаХранения IS NOT NULL",v.Persons.CommandLog.Last());
        Assert.NotEmpty(v.Page.FindAll(".store-person"));
    }

    /// <summary>Независимый B остаётся после запоздалого отказа списка A.</summary>
    [Fact]
    public async Task LateRefresh()
    {
        await using var v=new StoreStageScreen("StoreExcept=91&_StoreSrchQuery=802",Results());
        await v.Find();
        v.DelayCatalog=v.LateFailure=true;
        var pending=v.Find();
        try
        {
            await v.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await v.Page.Find(Store146Screen.Form).TriggerEventAsync("onreset",EventArgs.Empty);
            await Store146Screen.Type(v.Page,"B");
            Assert.False(pending.IsCompleted);
            Assert.Equal("%B%",v.Persons.ParameterLog.Last()["Pattern"]);
        }
        finally {v.Release.TrySetResult();await pending;}
        Assert.Equal("%B%",v.Persons.ParameterLog.Last()["Pattern"]);
        Assert.NotEmpty(v.Page.FindAll(".store-person"));
        await Store146Screen.Type(v.Page,"C");
        Assert.Equal("%C%",v.Persons.ParameterLog.Last()["Pattern"]);
    }

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now=new(2028,2,29,12,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
        public override TimeZoneInfo LocalTimeZone=>TimeZoneInfo.Utc;
    }

    /// <summary>День открытия, выключенная дата и явная очистка при повторном входе.</summary>
    [Theory,InlineData(null,0),InlineData(null,1),InlineData(null,2),InlineData(null,3),InlineData(null,4),
        InlineData("28.02.2028",0),InlineData("",0)]
    public async Task Valid(string? stored,int mode)
    {
        var clock=new Clock();
        var profile=new Dictionary<string,string>();
        profile["StoreSrchChecked"]="Valid";
        if(mode!=0) profile["StoreSrchValidMode"]=mode.ToString();
        if(stored!=null) profile["StoreSrchValid"]=stored;
        var expected=mode==4||stored==""?(DateTime?)null:new DateTime(2028,2,stored==null?29:28);
        for(int i=0;i<2;i++)
        {
            await using var v=new StoreStageScreen("clid=11",Results(),profile:profile,clock:clock);
            clock.Now=clock.Now.AddHours(1);
            await v.Find();
            Capture(v,"date"+mode);
            Assert.Empty(v.Writes);
            if(mode==4) Assert.Contains("От IS NULL AND До IS NULL",v.Persons.CommandLog.Single());
            else
            {

                var values=v.Persons.ParameterLog.Single().Values.OfType<DateTime>();
                if(expected==null) Assert.Empty(values);
                else Assert.Equal(expected.Value.AddDays(mode==3?1:0),Assert.Single(values));
                Assert.Contains(expected?.ToString("dd.MM.yyyy")??"дата очищена",v.Page.Find(".store-description").TextContent);
            }
        }
    }

    /// <summary>При очистке старого профиля каждое промежуточное состояние читается во втором окне.</summary>
    [Theory,InlineData("Manager",false),InlineData("Manager",true),
        InlineData("ManagerMode",false),InlineData("Checked",false),InlineData("Checked",true),
        InlineData("Query",false),InlineData("Query",true)]
    public async Task Partial(string fail,bool applied)
    {
        var flag=fail=="Query" ? "Query" : "Manager";
        var profile=new Dictionary<string,string>{{"StoreSrchChecked",flag},{"StoreSrch"+flag,flag=="Query"?"802":"71"}};
        await using var v=new StoreStageScreen("clid=11",Results(),profile:profile);
        await v.Page.Find(Store146Screen.Form).TriggerEventAsync("onreset",EventArgs.Empty);
        v.FailKey="StoreSrch"+fail;
        v.AppliedBeforeFailure=applied;
        var search=v.Find();
        try
        {
            await v.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(search.IsCompleted);
            await using var other=new StoreStageScreen("clid=11",Results(),profile:profile);
            await other.Find();
            var active=fail=="Checked" && !applied;
            Assert.Equal(active,other.Persons.ParameterLog.Single().Values.Contains(71));
            Assert.DoesNotContain("s.КодМестаХранения IS NOT NULL",other.Persons.CommandLog.Single());
        }
        finally {v.Release.TrySetResult();await search;}
        Assert.True(v.Errors.HasError);
        var count=v.Writes.Count;
        await v.Find();
        Assert.Equal(count,v.Writes.Count);
        Assert.All(v.Users.ParameterLog.Select((args,i)=>(args,i)).Where(x=>x.args.ContainsKey("Name")),
            x=>Assert.Contains("WindowsPrincipal",v.Users.ParameterLog[x.i-1].Keys));
    }

    /// <summary>Проверка наличия подразделения независима от значения распорядителя.</summary>
    [Theory,InlineData(3,true),InlineData(3,false),InlineData(4,true),InlineData(4,false)]
    public async Task Dependency(int mode,bool selected)
    {
        await using var v=new StoreStageScreen("",Results());
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        var filter=new ClayFilterGroupNode { Nodes=[new ColumnFilter { Column="ManagerDepartment",
            Operator=mode==3 ? ColumnFilterOperator.IsNotNull : ColumnFilterOperator.IsNull }] };
        if (selected) filter.Nodes.Add(new ColumnFilter { Column="Manager", Value="North" });
        await v.Page.InvokeAsync(()=>grid.RestoreFilter(filter));
        Assert.Equal(selected,v.Persons.ParameterLog.Last().Values.Contains("%North%"));
        filter.Nodes.RemoveAll(x=>x is ColumnFilter { Column:"Manager" });
        await v.Page.InvokeAsync(()=>grid.RestoreFilter(filter));
        Assert.Contains("ManagerDepartment IS "+(mode==3?"NOT ":"")+"NULL",v.Persons.CommandLog.Last());
        Assert.DoesNotContain("%North%",v.Persons.ParameterLog.Last().Values);
    }
}
