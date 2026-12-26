using System.Data.Common;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки восстановления и фактического ORDER BY для #146 R2.</summary>
public sealed class StoreR2Commands(ITestOutputHelper output)
{
    internal static void Emit(ITestOutputHelper sink,string tag,ScriptedConnection connection)
    {
        Assert.NotEmpty(connection.CommandLog);
        for (var index=0;index<connection.CommandLog.Count;index++)
        {
            var args=connection.ParameterLog[index];
            Assert.DoesNotContain("WindowsPrincipal",args.Keys);
            var dates=args.Where(p=>p.Value is DateTime).Select(p=>p.Key).ToArray();
            sink.WriteLine("R2 "+JsonSerializer.Serialize(new{tag,index,sql=connection.CommandLog[index],args,dates}));
        }
    }

    /// <summary>Все страницы соответствуют восстановленной сортировке. На четвёртом месте допустим явный ID.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task Order(bool explicitId)
    {
        var last=explicitId?"КодСклада DESC":"Примечание DESC";
        var expected="Склад ASC, IBAN DESC, Филиал ASC, "+last;
        var stored="Склады.Склад ASC, Склады.IBAN DESC, Склады.Филиал ASC, "+last+", От DESC";
        using var users=new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows(),
            Script.Rows(Script.Row(("Name","StoreSrchSort"),("Value","От DESC")),
                Script.Row(("Name","StoreSrchSort"),("Value",stored)),
                Script.Row(("Name","StoreSrchResults"),("Value","5")))]),false);
        var order=Enumerable.Range(1,32).OrderByDescending(id=>(id-1)/2)
            .ThenBy(id=>explicitId?-id:id).ToArray();
        using var db=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>
            {
                var skip=Convert.ToInt32(cmd.Parameters["Start"].Value)-1;
                return Script.Rows(order.Skip(skip).Take(5).Select(id=>Script.Row(("Id",id),("Name","Test"),("Total",32))).ToArray());
            }
        };
        await using var view=new Store146Screen("clid=11",users,db);
        view.Find();
        Assert.Contains(view.Page.FindAll("details"),item=>item.TextContent.Contains("Сортировка") && item.TextContent.Contains(expected));
        var union=new List<int>();
        for (var page=1; page<=7; page++)
        {
            if (page>1) view.Page.FindAll(".clay-grid-paginator button")[^2].Click();
            var grid=view.Page.FindComponent<ClayGrid<object>>().Instance;
            Assert.Equal(32,grid.TotalCount);
            Assert.Equal(page,grid.PageNumber);
            union.AddRange(grid.Items.Cast<Clayzor.Lib.Entities.Entity>().Select(x=>x.Id));
            var clause=expected+(explicitId?"":", КодСклада");
            Assert.Contains($"ROW_NUMBER() OVER(ORDER BY {clause})",db.CommandLog.Last());
            Assert.DoesNotContain("От DESC",db.CommandLog.Last());
            Assert.Equal((long)(page-1)*5+1,db.ParameterLog.Last()["Start"]);
        }
        Assert.Equal(order,union);
        Assert.Equal(32,union.Distinct().Count());
        Assert.DoesNotContain(users.CommandLog,x=>x.Contains("INSERT"));
        Emit(output,explicitId?"id-desc":"id-auto",db);
    }

    /// <summary>Различает отсутствующую ссылку и ссылку на невидимое имя.</summary>
    [Fact]
    public async Task MissingCaption()
    {
        using var users=new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows(),Script.Rows()]),false);
        using var db=new ScriptedConnection(new([Script.Rows()]),false);
        await using var view=new Store146Screen("StoreSrchSort=Хранитель%20ASC",users,db);
        view.Find();
        Assert.Contains("vwЛица",Assert.Single(db.CommandLog));
        Emit(output,"caption",db);
    }

    /// <summary>Проверяет маппинг фактической последовательности строк. SQL проверяется отдельно на тех же значениях.</summary>
    [Theory, InlineData(11,"LOCAL","COMMON"),InlineData(12,"COMMON","COMMON"),InlineData(0,"COMMON","DEFAULT")]
    public async Task ProfileOrder(int clid,string expected,string inherited)
    {
        Dictionary<string,object?> Row(string name,string value,string fallback) =>
            Script.Row(("Name",name),("Value",value),("Inherited",fallback));
        var rows=new List<Dictionary<string,object?>>
        {
            Row("StoreSrchChecked","Text",clid==0?"":"Text"),
            Row("StoreSrchText","COMMON",inherited)
        };
        if (clid==11) rows.Add(Row("StoreSrchText","LOCAL","COMMON"));
        using var users=new ScriptedConnection(new([Script.Rows(rows.ToArray())]),false);
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>users);
        var session=new StorePreferenceSession(new StorePreferences(db,new(){Id=54}));
        Assert.True(await session.OpenAsync(new(54,clid,false)));
        Assert.Equal(expected,session.Values["StoreSrchText"]);
        Assert.Equal(clid!=0,session.InheritsChecks);
        Assert.Equal(clid,users.ParameterLog.Single()["Clid"]);
        Emit(output,"profile"+clid,users);
    }

    /// <summary>Нетронутые неизвестные режимы переживают изменение размера. Активный режим блокирует выдачу.</summary>
    [Theory, InlineData(true,10), InlineData(false,0), InlineData(true,777), InlineData(false,777)]
    public async Task Unknown(bool text,int code)
    {
        DapperColumnMapper.Initialize();
        var target=text?"Text":"Manager";
        var key="StoreSrch"+target+"Mode";
        var stored=new Dictionary<string,string>
        {
            [key]=code.ToString(),["StoreSrch"+target]=text?"ALPHA":"321",["StoreSrchChecked"]="",
            ["StoreSrchResults"]="50"
        };
        var writes=new List<string>();
        ScriptEntry Respond(DbCommand cmd)
        {
            if(cmd.Parameters.Contains("WindowsPrincipal")) return Store146Screen.Employee(54);
            if(!cmd.Parameters.Contains("Clid")) return Script.Rows();
            if(cmd.Parameters.Contains("Name"))
            {
                var name=(string)cmd.Parameters["Name"].Value!;
                writes.Add(name);
                stored[name]=(string)cmd.Parameters["Value"].Value!;
                return Script.NonQuery();
            }
            return Script.Rows(stored.Select(x=>Script.Row(("Name",x.Key),("Value",x.Value))).ToArray());
        }
        ScriptedConnection Transport()=>new(new(),false){ Respond=Respond };
        using var users=Transport();
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>users);
        var session=new StorePreferenceSession(new StorePreferences(db,new(){Id=54},()=>Task.FromResult<string?>("fixture")));
        await session.OpenAsync(new(54,11,false));
        await session.PageCloseAsync();
        Assert.Empty(writes);
        session.Edit("StoreSrchResults","5");
        await session.PageCloseAsync();
        Assert.Equal(["StoreSrchResults"],writes);
        Assert.Equal(code.ToString(),stored[key]);
        using var catalog=new ScriptedConnection(new([Script.Rows()]),false);
        await using(var page=new Store146Screen("clid=11",Transport(),catalog))
        {
            page.Find();
            Assert.Equal(5L,catalog.ParameterLog.Single()["Finish"]);
            Assert.DoesNotContain(" LIKE ",catalog.CommandLog.Single());
            Assert.DoesNotContain("КодРаспорядителя IN",catalog.CommandLog.Single());
        }
        stored["StoreSrchChecked"]=target;
        using var denied=new ScriptedConnection(new(),false);
        await using var active=new Store146Screen("clid=11",Transport(),denied);
        Assert.Empty(active.Page.FindAll(Store146Screen.Form));
        Assert.Empty(denied.CommandLog);
        Assert.True(active.Page.Markup.Contains("режим",StringComparison.OrdinalIgnoreCase) ||
                    active.Page.Markup.Contains("условие",StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["StoreSrchResults"],writes);
        Assert.Equal(code.ToString(),stored[key]);
        var roundTrip=StorePreferenceSession.Encode(StorePreferenceSession.Decode(code,text),text);
        Assert.Equal(code switch{10=>21,0=>1,_=>777},roundTrip);
        output.WriteLine($"{key}={code}, helper={roundTrip}, after save={stored[key]}, active blocked");
    }

    /// <summary>Реальный вход выбора прекращается до первого обращения к профилю.</summary>
    [Fact]
    public async Task Receiver()
    {
        using var users=new ScriptedConnection(new(),false);
        using var persons=new ScriptedConnection(new(),false);
        await using var view=new Store146Screen("return=1&clid=11",users,persons);
        Assert.Contains("Режим выбора склада пока недоступен",view.Page.Markup);
        Assert.Empty(view.Page.FindAll(Store146Screen.Form));
        Assert.Empty(users.CommandLog);
        Assert.Empty(persons.CommandLog);
    }
}
