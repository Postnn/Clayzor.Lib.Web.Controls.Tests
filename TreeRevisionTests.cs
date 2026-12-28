using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.BProjects;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Kesco.App.Web.BProjects.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессии по независимой приёмке дерева и его получателей.</summary>
public class TreeRevisionTests
{
    private static ProjectEntry Parse(string query,bool card=false) =>
        ProjectEntry.Parse(new Uri("http://localhost/Search?"+query),new ConfigurationBuilder().Build(),card);

    /// <summary>Опорная L теперь принадлежит C либо A. Не допускается даже попытка UPDATE.</summary>
    [Theory]
    [InlineData("231",false)]
    [InlineData("213",false)]
    [InlineData("123",true)]
    public async Task ReorderKeepsOriginalNeighbour(string order,bool success)
    {
        static LocationTreeRow Row(int id) => new() { Id=id,ParentId=7,Left=id*2,Right=id*2+1 };
        static ScriptEntry Snapshot(string order) => Script.Rows(order.Select((key,index) =>
            Script.Row(("Id",key-'0'),("ParentId",7),("Left",2+index*2),("Right",3+index*2))).ToArray());
        var queue = new Queue<ScriptEntry>([Snapshot(order)]);
        if(success)
        {
            queue.Enqueue(Script.Rows(Script.Row(("Id",3),("ParentId",7),("Left",6),("Right",7))));
            queue.Enqueue(Script.Scalar(1));
            queue.Enqueue(Script.NonQuery());
            queue.Enqueue(Snapshot("132"));
            queue.Enqueue(Script.Scalar(1));
        }
        var remote=new ScriptedConnection(queue,false){AllowTransactions=true};
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        Task<bool> Drop() => LocationWriteData.ReorderAsync(db,Row(3),Row(2),Row(2),false,default);
        if(success) Assert.True(await Drop());
        else await Assert.ThrowsAsync<LocationRuleException>(Drop);
        Assert.Equal(success?1:0,remote.CommittedTransactions);
        Assert.Equal(success?0:1,remote.RolledBackTransactions);
        Assert.Equal(success?1:0,remote.CommandLog.Count(x=>x.Contains("UPDATE dbo.vwРасположения")));
        Assert.Empty(queue);
    }

    /// <summary>Родитель не становится результатом после загрузки всех детей нулевого корня.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task NavigationOnly(int mode)
    {
        var data=new BProjectFixture();
        var tree=new ProjectTree(data,1,Parse($"return={mode}"),new ClayTreeState(),()=>null,()=>"Дальний",
            ()=>Task.CompletedTask,default,true);
        var filtered=await tree.LoadFilteredAsync("Name LIKE @p0",new(),100);
        Assert.Equal(1,tree.Count);
        var all=await tree.LoadLevelAsync(new(filtered.Nodes.First()));
        Assert.Equal(2,all.Nodes.Count);
        Assert.False(tree.Rows[1].Match);
        Assert.False(await tree.StillMatches(1,default));
        Assert.True(await tree.StillMatches(100,default));
        var leaf=tree.Rows[100];
        await data.Change(1,ProjectArea.Full,new(ProjectAction.Edit,leaf,tree.Rows[10],"Новое"),default);
        Assert.False(await tree.StillMatches(100,default));
    }

    /// <summary>Повторные параметры jsTree разрешены только внутри исходного контекста.</summary>
    [Fact]
    public async Task LegacyProjectHttpContext()
    {
        Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();
        using var cache=new MemoryCache(new MemoryCacheOptions());
        var directory=new BProjectFixture();
        using var services=new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        async Task<(int Code,string Key,string Body)> Get(string query,int actor=7)
        {
            var http=new DefaultHttpContext { RequestServices=services };
            http.Request.Scheme="http";
            http.Request.Host=new HostString("localhost");
            http.Request.Method="GET";
            http.Request.QueryString=new QueryString("?"+query);
            http.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name,"fixture")],"fixture"));
            using var stream=new MemoryStream();
            http.Response.Body=stream;
            var remote=new ScriptedConnection(new([Script.Rows(Script.Row(("КодСотрудника",actor)))]),false);
            using var users=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
            var result=await ProjectHandler.Handle(http,directory,users,cache,new ConfigurationBuilder().Build(),default);
            await result.ExecuteAsync(http);
            return (http.Response.StatusCode,http.Response.Headers["X-Project-Page"].ToString(),
                System.Text.Encoding.UTF8.GetString(stream.ToArray()));
        }
        const string fields="ctrlid=tvProject&clid=12&rootids=1&selectedids=10&return=1&returnCondition=&loadId=0";
        var first=await Get(fields+"&searchParam=filter&searchText=100");
        Assert.Equal(200,first.Code);
        Assert.NotEmpty(first.Key);
        var page="idpage="+first.Key;
        var again=await Get(fields+"&"+page+"&searchParam=filter&searchText=100");
        Assert.Equal(first.Body,again.Body);
        Assert.Contains("100",again.Body);
        var level=await Get(fields+"&"+page+"&nodeid=1&searchText=&searchParam=");
        Assert.Equal(200,level.Code);
        Assert.Contains("20",level.Body);
        Assert.Equal(403,(await Get(page,8)).Code);
        foreach (var invalid in new[]{"clid=13","rootids=2","return=2","selectedids=30","ctrlid=x","sql=1","returnCondition=foo","orgMode=all"})
            Assert.Equal(400,(await Get(page+"&"+invalid)).Code);
    }

    /// <summary>Ручная область окна сохраняется и при переходе из карточки обратно к дереву.</summary>
    [Theory]
    [InlineData("orgMode=none")]
    [InlineData("orgMode=all&orgList=4,5")]
    [InlineData("orgMode=any&orgList=4")]
    public void OrganisationArea(string query)
    {
        var start=Parse(query);
        var card=Parse(start.Address("BProject.aspx","id",10).Split('?')[1],true);
        var end=Parse(card.Address("Search.aspx","id",10).Split('?')[1]);
        Assert.True(start.Area.Restricted && card.Area.Restricted && end.Area.Restricted);
        Assert.Equal(start.Area.All,end.Area.All);
        Assert.Equal(start.Area.Organisations,end.Area.Organisations);
        Assert.Throws<FormatException>(()=>Parse(query+"&new=1",true));
    }
}
