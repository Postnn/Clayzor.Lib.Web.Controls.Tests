using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P10: зависимые справочники, проект, сотрудники и PersonAllBProject.</summary>
public sealed class PersonSearchP10Tests
{
    /// <summary>Инициализирует сопоставление русских имён колонок.</summary>
    public PersonSearchP10Tests() => Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();

    /// <summary>ОПФ меняется только при точном виде лица, существующее значение не теряется.</summary>
    [Fact]
    public async Task LegalFormsFollowExactPersonKind()
    {
        await using var ctx = PersonSearchFormTests.RenderPage("http://localhost/Persons/Search?Search=Тест", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        var filters = page.FindComponent<PersonSearchFilters>();
        page.WaitForAssertion(() => Assert.Equal(2, PrivateForms(filters, "_forms").Count));
        filters.FindAll("button").Single(button => button.TextContent.Trim() == "Убрать ограничения на поиск").Click();
        async Task Toggle(string label)
        {
            var checkbox = page.FindComponents<ClayCheckbox>().Single(item => item.Instance.Label == label);
            await checkbox.InvokeAsync(() => checkbox.Find("div").Click());
        }
        await Toggle("Показывать только");
        await Toggle("Организационно-правовая форма");
        await Toggle("организации");
        await Toggle("физические лица");
        await Toggle("организации");
        await Toggle("банки");

        var legal = filters.FindComponent<ClayDropDownList<PersonFilterLookup, int?>>();
        Assert.Equal(2, PrivateForms(filters, "_forms").Count);
        Assert.Equal(["ООО"], PrivateForms(filters, "_visibleLegalForms").Select(item => item.Name));
        Assert.Equal(["ООО"], legal.Instance.Items.Select(item => item.Name));
        Assert.Equal(1, filters.Instance.Search.Query.PersonType);
        await Toggle("физические лица");
        Assert.Equal(2, legal.Instance.Items.Count());
    }

    /// <summary>Без ролей проект закрыт, любая из 71–76 открывает его.</summary>
    [Theory]
    [InlineData(71)]
    [InlineData(72)]
    [InlineData(73)]
    [InlineData(74)]
    [InlineData(75)]
    [InlineData(76)]
    public void ProjectRequiresDedicatedRole(int roleId)
    {
        var employee = new Employee { Id = 4 };
        Assert.False(PersonAccessPolicy.CanSelectBusinessProject(employee));
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = roleId, PersonId = 7 }]);
        Assert.True(PersonAccessPolicy.CanSelectBusinessProject(employee));
    }

    /// <summary>Без ролей 71–76 форма не показывает редактор проекта.</summary>
    [Fact]
    public async Task ProjectEditorIsHiddenWithoutRole()
    {
        await using var ctx = PersonSearchFormTests.RenderPage("http://localhost/Persons/Search?Search=Тест", out var page, out _);
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#persons-search-grid tbody a")));
        var filters = page.FindComponent<PersonSearchFilters>();
        Assert.False(PersonAccessPolicy.CanSelectBusinessProject(filters.Instance.CurrentUser));
        Assert.Empty(filters.FindAll(".clay-filter-section[aria-label='Бизнес-проект']"));
    }

    /// <summary>0 и 1 различаются, навязанный проект блокируется и сохраняется после сброса.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AllBusinessProjectPreservesValueAndLock(int value)
    {
        var request = PersonSearchRequest.Parse(new Uri($"http://localhost/Search?PersonAllBProject={value}&PersonBProject=20"));
        Assert.Equal(value, request.Query.AllBusinessProject);
        Assert.True(request.Query.ProjectLocked);
        var reset = request.Query.ResetEditable();
        Assert.Equal(value, reset.AllBusinessProject);
        Assert.Equal(20, reset.BusinessProject);
        Assert.True(reset.ProjectLocked);
        Assert.Throws<FormatException>(() => PersonSearchRequest.Parse(new Uri("http://localhost/Search?PersonAllBProject=bad")));
    }

    private static IReadOnlyList<PersonFilterLookup> PrivateForms(IRenderedComponent<PersonSearchFilters> filters, string name) =>
        (IReadOnlyList<PersonFilterLookup>)filters.Instance.GetType().GetField(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(filters.Instance)!;

    /// <summary>Формат регистрационных номеров читается через DS_person по территории.</summary>
    [Fact]
    public async Task RegistrationFormatUsesTerritory()
    {
        var connection = new ScriptedConnection(new([
            Script.Rows(Script.Row(("КодТерритории", 7), ("НазваниеОГРН", "ОГРН"),
                ("НазваниеИНН", "ИНН"), ("НазваниеИНН2", "ИНН2"), ("НазваниеОКПО", "ОКПО"),
                ("ФорматОГРН", "#############"), ("ДлинаИНН1", 12), ("ДлинаИНН2", 0),
                ("ДлинаОКПО1", 8), ("ДлинаОКПО2", 0)))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var format = await PersonRegistrationFormatData.GetByTerritoryAsync(db, 7);
        Assert.Equal("ИНН", format?.InnName);
        Assert.Equal(12, format?.InnLength1);
        Assert.Equal(7, connection.ParameterLog[0]["TerritoryId"]);
        Assert.Null(await PersonRegistrationFormatData.GetByTerritoryAsync(db, 0));
    }
}
