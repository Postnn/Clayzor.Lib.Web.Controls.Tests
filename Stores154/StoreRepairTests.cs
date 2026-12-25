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
    private static string Check(string key)=>$"[data-condition='{key}'] [role=checkbox]";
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
        await v.Click(".store-expand");
        await v.Find();
        var ids=new List<int>();
        for(int i=0;i<(both?3:4);i++)
        {
            if(i!=0) await v.Next();
            Capture(v,both?"both":"single");
            var grid=v.Page.FindComponent<ClayGrid<StoreDirectoryRow>>().Instance;
            ids.AddRange(grid.Items.Select(x=>x.Id));
            Assert.Equal(both?5:7,grid.TotalCount);
        }
        Assert.Equal(both?new[]{12,15,20,22,29}:new[]{12,51,15,20,52,22,29},ids);
        var description=v.Page.Find(".store-description").TextContent;
        Assert.Equal(both,description.Contains("С IBAN"));
        Assert.Contains("С местом",description);
        Assert.Equal("true",v.Page.Find(Check("Query")).GetAttribute("aria-checked"));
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
        Assert.Empty(v.Page.FindAll(Store146Screen.Button));
        Assert.Empty(v.Persons.CommandLog);
    }

    /// <summary>Отказ именно при раскрытии. Доставляем все старые команды и проверяем повтор.</summary>
    [Theory,InlineData("rights"),InlineData("type"),InlineData("offline")]
    public async Task Refresh(string cause)
    {
        await using var v=new StoreStageScreen("StoreSrchQuery=801,802&StoreSrchResults=2",Results());
        await v.Find();
        await v.Click(".store-sort");
        var page=v.Page.FindComponent<ClayGrid<StoreDirectoryRow>>().Instance.OnQueryChanged;
        var buttons=v.Page.FindComponents<MudButton>();
        var link=buttons.First(b=>b.Markup.Contains("Keeper")).Instance.OnClick;
        var sort=buttons.First(b=>b.Markup.Contains("data-sort")).Instance.OnClick;
        v.Offline=cause=="offline";v.Foreign=cause=="type";v.Allowed=cause!="rights";
        await v.Click(".store-expand");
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
        await v.Page.InvokeAsync(()=>sort.InvokeAsync(new MouseEventArgs()));
        Observe("sort");
        await v.Page.InvokeAsync(()=>page.InvokeAsync(new ClayDataQuery{PageNumber=2,PageSize=2}));
        Observe("page");
        // После удаления грида MudBlazor асинхронно отключает popover. Других вызовов здесь быть не должно.
        Assert.All(calls,identifier=>Assert.Equal("mudPopover.disconnect",identifier));
        Assert.DoesNotContain(v.JSInterop.Invocations,x=>x.Identifier=="clayFormWindow.open");
        Assert.Equal(reads,v.Users.CommandLog.Count);
        trace.WriteLine($"stale: windows=0 persons={v.Persons.CommandLog.Count} writes={v.Writes.Count}");
        Assert.Single(v.Persons.CommandLog);
        Assert.Empty(v.Writes);
        Assert.Empty(v.Page.FindAll("#stores-search"));
        Assert.Contains("Повтор",v.Page.Markup);
        Assert.Equal("true",v.Page.Find(Check("Query")).GetAttribute("aria-checked"));
        v.Offline=v.Foreign=false;v.Allowed=true;
        await v.Click(".store-retry");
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
        var pending=v.Click(".store-expand");
        try
        {
            await v.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await v.Click(Check("Query"));
            v.Page.Find(Store146Screen.Field).Input("B");
            await v.Find();
            Assert.False(pending.IsCompleted);
            Assert.Contains("B",v.Page.Find(".store-description").TextContent);
        }
        finally {v.Release.TrySetResult();await pending;}
        Assert.Contains("B",v.Page.Find(".store-description").TextContent);
        Assert.NotEmpty(v.Page.FindAll(".store-person"));
        v.Page.Find(Store146Screen.Field).Input("C");
        await v.Find();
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
        if(mode!=0) profile["StoreSrchValidMode"]=mode.ToString();
        if(stored!=null) profile["StoreSrchValid"]=stored;
        var expected=mode==4||stored==""?(DateTime?)null:new DateTime(2028,2,stored==null?29:28);
        for(int i=0;i<2;i++)
        {
            await using var v=new StoreStageScreen("clid=11",Results(),profile:profile,clock:clock);
            clock.Now=clock.Now.AddDays(1);
            await v.Click(".store-expand");
            if(i==0) await v.Click(Check("Valid"));
            await v.Find();
            Capture(v,"date"+mode);
            Assert.Equal("true",v.Page.Find(Check("Valid")).GetAttribute("aria-checked"));
            if(mode==4) Assert.Contains("От IS NULL AND До IS NULL",v.Persons.CommandLog.Single());
            else
            {
                Assert.Equal(expected,v.Page.FindComponent<ClayDatePicker>().Instance.Value);
                var values=v.Persons.ParameterLog.Single().Values.OfType<DateTime>();
                if(expected==null) Assert.Empty(values);
                else Assert.Equal(expected.Value.AddDays(mode==3?1:0),Assert.Single(values));
                Assert.Contains(expected?.ToString("dd.MM.yyyy")??"дата очищена",v.Page.Find(".store-description").TextContent);
            }
        }
    }

    private static async Task Pick(StoreStageScreen v,string key)
    {
        var field=$"[data-condition='{key}']";
        await v.Click(field+" .clay-select-button");
        v.Page.WaitForElement(field+" .clay-select-option");
        await v.Click(field+" .clay-select-option");
    }

    /// <summary>Каждый частичный профиль читается из второго окна даже при потере подтверждения.</summary>
    [Theory,InlineData("Manager",false,false),InlineData("Manager",true,false),
        InlineData("ManagerMode",false,true),InlineData("Checked",false,true),InlineData("Checked",true,true),
        InlineData("Query",false,false),InlineData("Query",true,false),InlineData("Query",true,true),InlineData("Query",false,true)]
    public async Task Partial(string fail,bool applied,bool replace)
    {
        var p=new Dictionary<string,string>();
        if(replace){p["StoreSrchChecked"]="Query";p["StoreSrchQuery"]="802";}
        await using var v=new StoreStageScreen("clid=11",Results(),profile:p);
        await v.Click(".store-expand");
        if(replace) await v.Click("[data-query='802'] [role=checkbox]");
        if(fail=="Query" && !replace) await v.Click("[data-query='801'] [role=checkbox]");
        else await Pick(v,"Manager");
        v.FailKey="StoreSrch"+fail;v.AppliedBeforeFailure=applied;
        var search=v.Find();
        try
        {
            await v.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(search.IsCompleted);
            trace.WriteLine(string.Join(",",v.Writes));
            await using var other=new StoreStageScreen("clid=11",Results(),profile:p);
            Assert.NotEmpty(other.Page.FindAll(Store146Screen.Button));
            await other.Find();
            var active=p.GetValueOrDefault("StoreSrchChecked","");
            Assert.Equal(!replace?"":fail=="Query" || fail=="Checked" && applied?"Manager":"Query",active);
            Assert.Equal(active=="Manager",other.Persons.ParameterLog.Single().Values.Contains(71));
            Assert.Equal(active=="Query",other.Persons.CommandLog.Single().Contains("s.КодМестаХранения IS NOT NULL"));
        }
        finally {v.Release.TrySetResult();await search;}
        var count=v.Writes.Count;
        Assert.True(v.Errors.HasError);
        await v.Find();
        Assert.Equal(count,v.Writes.Count);
        await using var recovered=new StoreStageScreen("clid=11",Results(),profile:p);
        await recovered.Click(".store-expand");
        if(p.GetValueOrDefault("StoreSrchChecked")=="Query") await recovered.Click("[data-query='802'] [role=checkbox]");
        if(!p.ContainsKey("StoreSrchManager")) await Pick(recovered,"Manager");
        else if(p.GetValueOrDefault("StoreSrchChecked")!="Manager") await recovered.Click(Check("Manager"));
        await recovered.Find();
        Assert.Equal("Manager",p["StoreSrchChecked"]);
        Assert.Equal("71",p["StoreSrchManager"]);
        Assert.All(v.Users.ParameterLog.Select((args,i)=>(args,i)).Where(x=>x.args.ContainsKey("Name")),
            x=>Assert.Contains("WindowsPrincipal",v.Users.ParameterLog[x.i-1].Keys));
    }

    /// <summary>Смена родителя не снимает режим проверки наличия вне зависимости от старого ID.</summary>
    [Theory,InlineData(3,true),InlineData(3,false),InlineData(4,true),InlineData(4,false)]
    public async Task Dependency(int mode,bool selected)
    {
        await using var v=new StoreStageScreen("",Results());
        await v.Click(".store-expand");
        await Pick(v,"Manager");
        if(selected) await Pick(v,"MngrDpt");
        var menu=v.Page.FindComponents<MudSelect<int>>()[9];
        await menu.InvokeAsync(()=>menu.Instance.ValueChanged.InvokeAsync(mode));
        await v.Click("[data-condition='Manager'] .store-selection button");
        await v.Find();
        Assert.Contains("КодПодразделенияРаспорядителя IS "+(mode==3?"NOT ":"")+"NULL",v.Persons.CommandLog.Last());
        Assert.DoesNotContain(80,v.Persons.ParameterLog.Last().Values);
    }
}
