using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Resources;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки независимых прав ресурса на тестовых ответах SQL.</summary>
public class ResourceAccessTests
{
    /// <summary>Роли 65, 66, 68 по конкретному лицу дают экспорт без права редактировать.</summary>
    [Theory]
    [InlineData(65, true)]
    [InlineData(66, true)]
    [InlineData(68, true)]
    [InlineData(43, false)]
    public void AccountingRole(int role, bool expected)
    {
        var employee = new Employee { Id = 13 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = role, PersonId = 717 }]);
        Assert.Equal(expected, ResourceAccess.HasAccountingRole(employee));
    }

    /// <summary>Получатель без записи видит права. Администрирование определяет только процедура.</summary>
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)]
    [InlineData(1, true, true)]
    public async Task EditAndDelegation(int editable, bool admin, bool inherited)
    {
        var employee = new Employee { Id = 27 };
        var grants = Script.Rows(
            Script.Row(("КодСотрудника", 27), ("МожетДаватьПрава", (byte)0), ("Наследуется", 0)),
            Script.Row(("КодСотрудника", 27), ("МожетДаватьПрава", (byte)(admin ? 1 : 0)), ("Наследуется", 1)),
            Script.Row(("КодСотрудника", 5), ("МожетДаватьПрава", (byte)1), ("Наследуется", 0)));
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("value", editable))), grants]), false);
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        using var people = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory);
        var access = await ResourceAccess.ReadAsync(db, people, employee, 15, default);
        Assert.NotNull(access);
        Assert.Equal(2, access.Grants.Count);
        Assert.Equal(inherited, access.Grants.Single(x => x.EmployeeId == 27).Inherited);
        Assert.Equal(admin, access.Adminable);
        Assert.Equal(editable == 1, access.Editable);
        Assert.False(access.CanExport);
        Assert.True(access.MenuAccess);
        Assert.Equal(27, Assert.Single(directory.ParameterLog)["Actor"]);
        Assert.Equal("dbo.sp_СотрудникиРесурсы", remote.CommandLog.Last());
    }
}
