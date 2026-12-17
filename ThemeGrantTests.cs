using System.Xml.Linq;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.PersonTypes;
using Clayzor.Lib.Entities.MedicalTests;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки области, версии и разности прямых назначений.</summary>
public sealed class ThemeGrantTests
{
    private static ScriptEntry Scope() => Script.Rows(
        Script.Row(("Catalog",7),("Theme",11)),Script.Row(("Catalog",7),("Theme",12)),
        Script.Row(("Catalog",7),("Theme",0)),Script.Row(("Catalog",9),("Theme",12)));
    private static ScriptEntry Before() => Script.Rows(Script.Row(("Id",51),("Catalog",7),("Theme",11),
        ("Flag",1),("Editor",4),("Stamp",new DateTime(2026,1,1))));
    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=fixture",new FakeSqlErrorHandler(),()=>connection);

    /// <summary>Собственная строка, подмена адресата и недоступное делегирование исключены.</summary>
    [Fact]
    public async Task DeniedOrUnchangedDoesNotWrite()
    {
        using var remote = new ScriptedConnection(new([Scope(),Before()]),false);
        using var db = Manager(remote);
        var actor = new Employee { Id=4 };
        await Assert.ThrowsAsync<FormatException>(()=>ThemeGrants.LoadAsync(db,actor,4,default));
        var state=await ThemeGrants.LoadAsync(db,actor,8,default);
        Assert.Equal([11],state.Initial(false,7).ToArray());
        Assert.Equal([7],state.Initial(true,11).ToArray());
        Assert.Throws<FormatException>(()=>state.Verify(new ThemeAssignment { EmployeeId=9,Id=51,CatalogId=7,ThemeId=11 }));
        await state.SaveAsync(db,db,new Dictionary<GrantScope,bool?> { [new(7,11)]=true },default);
        foreach (var key in new GrantScope[] { new(0,0),new(0,11),new(9,11),new(7,0) })
            await Assert.ThrowsAsync<FormatException>(()=>state.SaveAsync(db,db,new Dictionary<GrantScope,bool?> { [key]=false },default));
        Assert.Equal(2,remote.CommandLog.Count);
    }

    /// <summary>Добавление не сбрасывает делегирование существующей строки и не повторяется.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyChangesAreSent(bool timeout)
    {
        DapperColumnMapper.Initialize();
        using var remote = new ScriptedConnection(new([Scope(),Before(),timeout ?
            Script.Error(SqlExceptionFactory.Create(-2,"timeout")) : Script.Rows(Script.Row(("value",1)))]),false);
        using var staff = new ScriptedConnection(new([Script.Rows(Script.Row(("КодСотрудника",8),("Состояние",0)))]),false);
        using var db=Manager(remote);
        using var users=Manager(staff);
        var state=await ThemeGrants.LoadAsync(db,new Employee { Id=4 },8,default);
        var changes=new Dictionary<GrantScope,bool?> { [new(7,11)]=true,[new(9,12)]=false };
        if (timeout) await Assert.ThrowsAsync<SqlException>(()=>state.SaveAsync(db,users,changes,default));
        else await state.SaveAsync(db,users,changes,default);
        var xml=XElement.Parse((string)remote.ParameterLog.Last()["Payload"]!);
        Assert.Equal("51",xml.Element("old")!.Attribute("id")!.Value);
        var single=Assert.Single(xml.Elements("change"));
        Assert.Equal("9",single.Attribute("c")!.Value);
        Assert.Equal("0",single.Attribute("f")!.Value);
        await Assert.ThrowsAsync<FormatException>(()=>state.SaveAsync(db,users,changes,default));
        Assert.Equal(3,remote.CommandLog.Count);
        Assert.Single(staff.CommandLog);
    }
}
