using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Табличная матрица уровней, проверенности и областей ролей Persons.</summary>
public class PersonAccessPolicyTests
{
    /// <summary>Все пять уровней проверяются на обоих статусах и порогах 2 и 4.</summary>
    public static TheoryData<int, bool, int, int, bool> SectionMatrix
    {
        get
        {
            var data = new TheoryData<int, bool, int, int, bool>();
            for (var level = 0; level <= 4; level++)
            foreach (var verified in new[] { false, true })
            foreach (var threshold in new[] { 2, 4 })
                data.Add(level, verified, threshold, threshold, level > 0 && level >= threshold);
            return data;
        }
    }

    /// <summary>Порог зависит от Verified, а уровень 0 не получает раздел.</summary>
    [Theory]
    [MemberData(nameof(SectionMatrix))]
    public void SectionUsesVerifiedThreshold(int level, bool verified, int checkedThreshold, int notCheckedThreshold, bool expected) =>
        Assert.Equal(expected, PersonAccessPolicy.CanUseSection(
            (PersonAccessLevel)level, verified, checkedThreshold, notCheckedThreshold));

    /// <summary>Даже нулевой порог не открывает досье при уровне 0.</summary>
    [Fact]
    public void NoneCannotReadDossierOrZeroThresholdSection()
    {
        Assert.False(PersonAccessPolicy.CanUseSection(PersonAccessLevel.None, false, 0, 0));
        var context = new PersonAccessContext(new Employee { Id = 4 }, new(7, PersonAccessLevel.None, false), 1);
        Assert.False(PersonAccessPolicy.CanReadDossier(context));
    }

    /// <summary>Карандаш контакта различает порог, автора и неизвестного сотрудника.</summary>
    [Fact]
    public void ContactUsesThresholdOrActualAuthor()
    {
        Assert.True(PersonAccessPolicy.CanEditContact(PersonAccessLevel.ResponsibleForPerson, true, null, 4));
        Assert.True(PersonAccessPolicy.CanEditContact(PersonAccessLevel.CanView, false, 4, 4));
        Assert.False(PersonAccessPolicy.CanEditContact(PersonAccessLevel.CanView, false, 5, 4));
        Assert.False(PersonAccessPolicy.CanEditContact(PersonAccessLevel.CanView, false, 0, 0));
        Assert.False(PersonAccessPolicy.CanEditContact(PersonAccessLevel.ResponsibleForPerson, false, null, 4));
    }

    /// <summary>Проверка и удаление используют разные условия уровня и Verified.</summary>
    [Fact]
    public void CheckAndDeleteKeepLegacyBoundaries()
    {
        Assert.True(PersonAccessPolicy.CanCheckPerson(PersonAccessLevel.Administrator));
        Assert.False(PersonAccessPolicy.CanCheckPerson(PersonAccessLevel.Secretary));
        Assert.True(PersonAccessPolicy.CanDeletePerson(PersonAccessLevel.Administrator, true));
        Assert.True(PersonAccessPolicy.CanDeletePerson(PersonAccessLevel.Secretary, false));
        Assert.False(PersonAccessPolicy.CanDeletePerson(PersonAccessLevel.Secretary, true));
        Assert.False(PersonAccessPolicy.CanDeletePerson(PersonAccessLevel.ResponsibleForPerson, false));
    }

    /// <summary>Роль одного лица не действует на другое; global работает, уровень 2 не подменяет роль 2.</summary>
    [Fact]
    public void MenuRolesArePersonScopedAndIndependentFromAccessLevel()
    {
        var local = new Employee { Id = 4 };
        local.SetRoleGrants([new EmployeeRoleGrant { RoleId = 11, PersonId = 7 }]);
        Assert.True(PersonAccessPolicy.HasMenuRole(local, [11], 7));
        Assert.False(PersonAccessPolicy.HasMenuRole(local, [11], 8));
        Assert.False(PersonAccessPolicy.CanConfirmDuplicate(local, 8));
        Assert.True(PersonAccessPolicy.CanUseSection(PersonAccessLevel.ResponsibleForPerson, true, 2, 2));
        Assert.False(PersonAccessPolicy.HasMenuRole(local, [2], 7));

        var global = new Employee { Id = 5 };
        global.SetRoleGrants([new EmployeeRoleGrant { RoleId = 12, PersonId = 0 }]);
        Assert.True(PersonAccessPolicy.CanConfirmDuplicate(global, 8));
    }

    /// <summary>Роли проекта 71–76 проверяются отдельно от администраторов лица.</summary>
    [Fact]
    public void ProjectRolesUseTheirOwnSet()
    {
        var employee = new Employee { Id = 4 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = 71, PersonId = 7 }]);
        Assert.True(PersonAccessPolicy.CanSelectBusinessProject(employee));
        Assert.False(PersonAccessPolicy.CanConfirmDuplicate(employee, 7));
    }
}
