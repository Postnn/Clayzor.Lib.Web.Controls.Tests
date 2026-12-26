using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>S07. Серверное пересечение, повторная авторизация и запрет расширения.</summary>
public sealed class StoreAdditionalTests(ITestOutputHelper trace)
{
    private static ScriptedConnection Catalog()=>new(new(),false)
    {
        Respond=cmd=>
        {
            var p=cmd.Parameters;
            int[] ids=[12,15,20,22,29];
            return Script.Rows(ids.Skip(Convert.ToInt32(p["Start"].Value)-1).Take(2)
                .Select(id=>Script.Row(("Id",id),("Name","D"+id),("Total",5))).ToArray());
        }
    };

    /// <summary>Оба предиката применены к одному множеству до COUNT и ROW_NUMBER.</summary>
    [Fact]
    public async Task Intersection()
    {
        await using var view=new StoreStageScreen("StoreSrchQuery=801,802,801&StoreSrchResults=2",Catalog());
        Assert.Empty(view.Persons.CommandLog);
        await view.Find();
        var ids=new List<int>();
        for(int page=1;page<=3;page++)
        {
            if(page!=1) await view.Next();
            var grid=view.Page.FindComponent<ClayGrid<object>>().Instance;
            Assert.Equal(5,grid.TotalCount);
            Assert.Equal(page,grid.PageNumber);
            ids.AddRange(grid.Items.Cast<Clayzor.Lib.Entities.Entity>().Select(x=>x.Id));
            var sql=view.Persons.CommandLog.Last();
            Assert.Contains("s.IBAN IS NOT NULL",sql);
            Assert.Contains("s.КодМестаХранения IS NOT NULL",sql);
            Assert.DoesNotContain("801",sql);
            trace.WriteLine("S07 "+System.Text.Json.JsonSerializer.Serialize(new{page,sql,args=view.Persons.ParameterLog.Last()}));
        }
        Assert.Equal([12,15,20,22,29],ids);
        Assert.True(view.Users.CommandLog.Count(x=>x.Contains("НастройкиУсловия"))>=3);
        Assert.All(view.Users.CommandLog.Where(x=>x.Contains("НастройкиУсловия")),sql=>Assert.DoesNotContain("Запрос",sql));
    }

    /// <summary>Строки теряют доступность, даже если отказ произошёл при переходе на вторую страницу.</summary>
    [Theory,InlineData("type"),InlineData("rights"),InlineData("offline"),InlineData("owner")]
    public async Task Revocation(string state)
    {
        await using var view=new StoreStageScreen("StoreSrchQuery=801,802&StoreSrchResults=2",Catalog());
        await view.Find();
        Assert.Contains("D12",view.Page.Markup);
        view.Foreign=state=="type";
        view.Allowed=state!="rights";
        view.Offline=state=="offline";
        if(state=="owner") view.Actor=87;
        await view.Next();
        view.Page.WaitForAssertion(()=>Assert.Empty(view.Page.FindAll("#stores-search [data-store-id]")));
        Assert.Single(view.Persons.CommandLog);
        if(state=="offline") Assert.True(view.Errors.HasError);
        if(state=="owner") { Assert.Empty(view.Page.FindAll(Store146Screen.Form)); return; }
        Assert.Contains("услови",view.Page.Markup);
        view.Foreign=view.Offline=false;
        view.Allowed=true;
        await view.Find();
        Assert.Equal(2,view.Persons.CommandLog.Count);
    }

    /// <summary>Условие неизвестного ID, переданный SQL, пустой набор и отсутствие карты не разрешают полный поиск.</summary>
    [Theory,InlineData("999",true),InlineData("801",false),InlineData("1%20OR%201=1",true),InlineData("",true)]
    public async Task Blocked(string id,bool mapped)
    {
        await using var view=new StoreStageScreen("StoreSrchQuery="+id,Catalog(),mapped);
        if(view.Page.FindAll(Store146Screen.Form).Count>0) await view.Find();
        Assert.Empty(view.Persons.CommandLog);
        Assert.Empty(view.Page.FindAll("#stores-search [data-store-id]"));
    }
}
