using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.BProjects;
using Clayzor.Lib.Entities.Tree;
using Kesco.App.Web.BProjects.Services;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Контракты выбора бизнес-проектов и проверки полномочий прямой записи.</summary>
public class BProjectTests
{
    private static ProjectEntry Entry(string query,bool card=false) =>
        ProjectEntry.Parse(new Uri("http://localhost:5028/Search.aspx?"+query),new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string,string?>{
                ["ClaySelect:RestrictReturnOrigins"]="true", ["BProjects:ReturnOrigins:0"]="http://localhost:5099"
            }).Build(),card);

    [Theory]
    [InlineData("rootids=")]
    [InlineData("root=1,,2")]
    [InlineData("return=3")]
    [InlineData("return=1&requestId=12345678123456781234567812345678&returnOrigin=http://other")]
    [InlineData("return=1&returnFormat=items")]
    [InlineData("id=2&ID=2")]
    [InlineData("id=broken&idloc=1")]
    [InlineData("selectedid=1&selectedids=2")]
    [InlineData("return=1&mvc=4")]
    [InlineData("return=2&requestId=0")]
    public void InvalidAddress(string query)=>Assert.Throws<FormatException>(()=>Entry(query));

    [Theory]
    [InlineData("id=0")]
    [InlineData("new=1&id=2")]
    [InlineData("new=1&root=3")]
    [InlineData("copyID=0")]
    [InlineData("copyID=1&parentId=2")]
    [InlineData("new=1&return=1")]
    [InlineData("parentId=-1")]
    public void NoImplicitCreate(string query)=>Assert.Throws<FormatException>(()=>Entry(query,true));

    [Fact]
    public void BoundsAndClid()
    {
        var entry=Entry("id=0&idloc=10&CLID=12&rootids=1,1,2&root=9&selectedids=10,100,10&extra=2&extra=3");
        Assert.Equal(10,entry.Id);
        Assert.Equal([1,2],entry.Area.Roots);
        Assert.Equal([10,100],entry.Selected);
        Assert.Equal(12,entry.Clid);
        Assert.Equal(ProjectAction.Create,Entry("parentId=0",true).Action);
        Assert.True(Entry("return=2&returnFormat=items&requestId=12345678123456781234567812345678&returnOrigin=http://localhost:5099").Items);
        Assert.Throws<FormatException>(()=>Entry("selectedid="+string.Join(',',Enumerable.Range(1,1001))));
    }

    [Theory]
    [InlineData(true,false,false)]
    [InlineData(false,true,false)]
    [InlineData(false,false,true)]
    [InlineData(false,false,false)]
    public async Task GrantsAreSeparate(bool insert,bool update,bool delete)
    {
        var connection=new ScriptedConnection(new([Script.Rows(Script.Row(("CanSelect",true),("CanBrowse",true),
            ("CanInsert",insert),("CanUpdate",update),("CanDelete",delete)))]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>connection);
        var rights=await new ProjectDirectory(db,db).Rights(17,default);
        Assert.Equal(insert,rights.Create);
        Assert.Equal(update,rights.Edit);
        Assert.False(rights.Close);
        Assert.Equal("dbo.БизнесПроекты",Assert.Single(connection.ParameterLog)["TableName"]);
        Assert.Contains("HAS_PERMS_BY_NAME",Assert.Single(connection.CommandLog));
    }

    [Fact]
    public async Task RevocationDoesNotIssueDml()
    {
        ScriptEntry Permissions(bool update)=>Script.Rows(Script.Row(("CanBrowse",true),("CanSelect",true),
            ("CanUpdate",update),("CanDelete",true)));
        var connection=new ScriptedConnection(new([Permissions(true),Permissions(false)]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>connection);
        var catalog=new ProjectDirectory(db,db);
        Assert.True((await catalog.Rights(17,default)).Close);
        var before=new BusinessProject{Id=1,Name="А",L=1,R=2};
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>catalog.Change(17,ProjectArea.Full,
            new(ProjectAction.Close,before,null,"А",[before]),default));
        Assert.Equal(2,connection.CommandLog.Count);
        Assert.All(connection.CommandLog,x=>Assert.Contains("HAS_PERMS_BY_NAME",x));
    }

    [Fact]
    public async Task ResidenceCannotWriteBeforePermission()
    {
        var connection=new ScriptedConnection(new([Script.Rows(Script.Row(("CanSelect",true)))]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>connection);
        var data=new ResidenceData(db,db,17);
        await Assert.ThrowsAsync<FormatException>(()=>data.ChangeAsync(ResidenceAction.Rename,new(){Id=10},null,"Имя",default));
        Assert.Single(connection.CommandLog);
        Assert.Equal("dbo.МестаХранения",connection.ParameterLog[0]["TableName"]);
    }

    private readonly BProjectFixture _data = new();
    private Task<BusinessProject[]> Read(ProjectRead mode,int id=0)=>_data.Read(7,ProjectArea.Full,mode,default,id);
    private async Task<BusinessProject> Get(int id)=>(await _data.Read(7,ProjectArea.Full,ProjectRead.Selected,default,ids:[id])).Single();
    private Task<int> Change(ProjectChange change)=>_data.Change(7,ProjectArea.Full,change,default);

    [Fact]
    public async Task MoveBothDirectionsAndReparent()
    {
        await Change(new(ProjectAction.Sort,await Get(10),await Get(30),"Бета"));
        Assert.Equal([20,30,10],(await Read(ProjectRead.Level,1)).Select(x=>x.Id));
        await Change(new(ProjectAction.Sort,await Get(10),await Get(20),"Бета"));
        Assert.Equal([10,20,30],(await Read(ProjectRead.Level,1)).Select(x=>x.Id));
        await Change(new(ProjectAction.Move,await Get(10),await Get(2),"Бета"));
        Assert.Equal([20,30],(await Read(ProjectRead.Level,1)).Select(x=>x.Id));
        Assert.Equal([2,10,100],(await _data.Read(7,ProjectArea.Full,ProjectRead.Path,default,ids:[100])).Select(x=>x.Id));
        await Assert.ThrowsAsync<FormatException>(async()=>await Change(new(ProjectAction.Move,await Get(2),await Get(100),"Европа")));
        Assert.Equal(3,_data.Writes);
    }

    [Fact]
    public async Task CloseIsAtomicAndNeverDeletes()
    {
        var old=await Read(ProjectRead.Branch,10);
        var added=await Change(new(ProjectAction.Create,null,old[0],"Ветка & 'новая'"));
        await Assert.ThrowsAsync<FormatException>(()=>Change(new(ProjectAction.Close,old[0],null,"Бета",old)));
        Assert.Equal(0,_data.Closed);
        var fresh=await Read(ProjectRead.Branch,10);
        await Change(new(ProjectAction.Close,fresh[0],null,"Бета",fresh));
        Assert.Equal(3,_data.Closed);
        foreach(var id in new[]{10,100,added}) await Assert.ThrowsAsync<FormatException>(()=>Get(id));
        Assert.Equal([20,30],(await Read(ProjectRead.Level,1)).Select(x=>x.Id));
    }

    [Fact]
    public async Task CopyOnlyOneRow()
    {
        var id=await Change(new(ProjectAction.Copy,await Get(10),await Get(1),"Копия"));
        Assert.Empty(await Read(ProjectRead.Level,id));
        await Change(new(ProjectAction.Edit,await Get(id),await Get(1),"Другое"));
        Assert.Equal("Другое",(await Get(id)).Name);
        Assert.Equal(10,(await Get(100)).Parent);
        Assert.Equal(2,_data.Writes);
    }

    [Fact]
    public async Task HiddenRelativeAndRootIsolation()
    {
        BranchChoice[] set=[];
        foreach(var id in new[]{100,20,2}) set=(await Get(id)).Choice.Toggle(set);
        Assert.Equal([100,20,2],set.Select(x=>x.Id));
        var found=await _data.Read(7,ProjectArea.Full,ProjectRead.Filter,default,phrase:"Бета");
        Assert.DoesNotContain(found,x=>x.Id==100);
        set=found.Single(x=>x.Match).Choice.Toggle(set);
        Assert.Equal([2,10,20],set.Select(x=>x.Id).Order());
        set=(await Get(1)).Choice.Toggle(set);
        Assert.Equal([1,2],set.Select(x=>x.Id).Order());
        set=(await Get(100)).Choice.Toggle(set);
        Assert.Equal([2,100],set.Select(x=>x.Id).Order());
        await Assert.ThrowsAsync<FormatException>(()=>_data.Read(7,new([10],[]),ProjectRead.Selected,default,ids:[10,20]));
    }

    /// <summary>На границе Dapper проверяем прямую запись и отсутствие физического удаления.</summary>
    [Theory]
    [InlineData(ProjectAction.Close,"SET Закрыт=1")]
    [InlineData(ProjectAction.Edit,"SET БизнесПроект=@Name")]
    [InlineData(ProjectAction.Create,"INSERT dbo.БизнесПроекты")]
    [InlineData(ProjectAction.Move,"SET Parent=@Parent")]
    [InlineData(ProjectAction.Sort,"SET L=@TargetL")]
    public async Task WritesTargetBaseTable(ProjectAction action,string fragment)
    {
        var grants=Script.Rows(Script.Row(("CanBrowse",true),("CanSelect",true),("CanUpdate",true),
            ("CanInsert",true),("CanDelete",true)));
        var source=new ScriptedConnection(new([grants,Script.Scalar(10)]),false);
        using var db=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>source);
        var catalog=new ProjectDirectory(db,db);
        var row=await Get(10);
        var target=action switch { ProjectAction.Close=>null, ProjectAction.Sort=>await Get(20), _=>await Get(2) };
        var command=new ProjectChange(action,action==ProjectAction.Create?null:row,target,"Бета",await Read(ProjectRead.Branch,10));
        Assert.Equal(10,await catalog.Change(7,ProjectArea.Full,command,default));
        var sql=source.CommandLog.Last();
        Assert.Contains(fragment,sql);
        Assert.DoesNotContain("DELETE FROM",sql,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPDATE dbo.vw",sql,StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ROLLBACK TRANSACTION",sql);
        Assert.Equal(7,source.ParameterLog.Last()["Actor"]);
        Assert.Contains("BranchXml",source.ParameterLog.Last().Keys);
    }
}
