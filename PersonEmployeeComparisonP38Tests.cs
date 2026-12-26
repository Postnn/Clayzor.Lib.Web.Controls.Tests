using System.Data.Common;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P38: направление сотрудник → лицо, связь, права и отсутствие записи.</summary>
public sealed class PersonEmployeeComparisonP38Tests
{
    /// <summary>P38-A: регистр должности и лишняя строка лица не создают различий, отсутствующая работа сотрудника создаёт.</summary>
    [Fact]
    public void CompareUsesEmployeeAsSourceAndIgnoresPersonOnlyRows()
    {
        var employee = new PersonEmployeeDetails("Сотрудник", "Иванов", "Иван", "Иванович", 'М', 7);
        var card = new PersonEmployeeCard("Иванов", "Иван", "Иванович", 'М');
        var snapshot = new PersonEmployeeSnapshot("Сотрудник", card, employee,
            [new PersonWorkplace(1, "Организация", "Manager")],
            [new PersonWorkplace(1, "Организация", "manager"), new PersonWorkplace(3, "Только у лица", "Дополнительная")]);
        Assert.False(PersonEmployeeComparison.Compare(snapshot).HasDifferences);

        var missing = snapshot with
        {
            EmployeePositions = [new PersonWorkplace(2, "Другая организация", "Manager")]
        };
        var workplace = Assert.Single(PersonEmployeeComparison.Compare(missing).Workplaces);
        Assert.Equal(2, workplace.OrganizationId);
        Assert.Equal("Другая организация", workplace.Organization);

        var wrongName = snapshot with { Employee = employee with { FirstName = "Другое" } };
        var field = Assert.Single(PersonEmployeeComparison.Compare(wrongName).Fields);
        Assert.Equal("Имя", field.Field);
        Assert.Equal("Другое", field.Source);
        Assert.Equal("Иван", field.Target);
    }

    /// <summary>P38-B: несвязанная пара не читает карточку и должности.</summary>
    [Fact]
    public async Task NotLinkedStopsBeforeSensitiveReads()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = command => Respond(command, linked: false) };
        using var users = new ScriptedConnection(new(), false) { Respond = command => Respond(command, linked: false) };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        var result = await PersonEmployeeComparisonData.ReadAsync(personsDb, usersDb, 7, 42);
        Assert.Equal(PersonComparisonReadStatus.NotLinked, result.Status);
        Assert.Equal(2, persons.CommandLog.Count + users.CommandLog.Count);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SELECT_PersonEmployeeCurrentCard);
        Assert.DoesNotContain(users.CommandLog, sql => sql == SQLQueries.SELECT_PersonEmployeePositions);
    }

    /// <summary>P38-B: уровень 0 останавливает чтение сотрудника.</summary>
    [Fact]
    public async Task AccessDeniedStopsBeforeEmployeeRead()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = command => Respond(command, allowed: false) };
        using var users = new ScriptedConnection(new(), false) { Respond = command => Respond(command, allowed: false) };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        var result = await PersonEmployeeComparisonData.ReadAsync(personsDb, usersDb, 7, 42);
        Assert.Equal(PersonComparisonReadStatus.AccessDenied, result.Status);
        Assert.Equal(SQLQueries.SELECT_PersonAccessSnapshot, Assert.Single(persons.CommandLog));
        Assert.Empty(users.CommandLog);
    }

    /// <summary>P38-A/B: пустая карточка объяснена, команды синхронизации отсутствуют.</summary>
    [Fact]
    public async Task RenderedComparisonHasNoWriteAction()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = command => Respond(command) };
        using var users = new ScriptedConnection(new(), false) { Respond = command => Respond(command) };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        await using var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(personsDb);
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/Synchronize?idPerson=7&idEmployee=42");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        var page = ctx.Render<Synchronize>();
        page.WaitForAssertion(() => Assert.Contains("Различий не найдено", page.Markup), TimeSpan.FromSeconds(10));
        Assert.Contains("Действующей карточки физлица нет", page.Markup);
        Assert.DoesNotContain("Синхронизировать", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Сохранить", page.Markup, StringComparison.OrdinalIgnoreCase);
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Synchronize?idPerson=8&idEmployee=42"));
        page.WaitForAssertion(() => Assert.DoesNotContain("Различий не найдено", page.Markup));
        Assert.Contains("связан с другим лицом", page.Markup);
        Assert.DoesNotContain(persons.CommandLog, sql => sql.Contains("InsUpd", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(users.CommandLog, sql => sql.Contains("InsUpd", StringComparison.OrdinalIgnoreCase));
    }

    private static ScriptEntry Respond(DbCommand command, bool allowed = true, bool linked = true)
    {
        if (command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot)
            return Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", allowed ? 1 : 0), ("Verified", true)));
        if (command.CommandText == SQLQueries.SELECT_PersonEmployeeComparison)
            return Script.Rows(Script.Row(("EmployeeId", 42), ("FullName", "Сотрудник"), ("LastName", "Иванов"),
                ("FirstName", "Иван"), ("MiddleName", "Иванович"), ("Gender", "М"), ("PersonId", linked ? 7 : 99)));
        if (command.CommandText == SQLQueries.SELECT_PersonEmployeeCurrentCard) return Script.Rows();
        if (command.CommandText == SQLQueries.SELECT_PersonEmployeePositions)
            return Script.Rows(Script.Row(("OrganizationId", 1), ("Position", "Manager")));
        if (command.CommandText == SQLQueries.SELECT_PersonOrganizationNames)
            return Script.Rows(Script.Row(("OrganizationId", 1), ("Organization", "Организация")));
        if (command.CommandText == SQLQueries.SELECT_PersonCurrentPositions)
            return Script.Rows(Script.Row(("OrganizationId", 1), ("Organization", "Организация"), ("Position", "manager")));
        if (command.CommandText == SQLQueries.SELECT_PersonInfo)
            return Script.Rows(Script.Row(("Id", 7), ("Name", "Сотрудник"), ("CardType", 2)));
        return Script.Rows();
    }

    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);

    /// <summary>Отзыв права или отсутствие организации в доступном наборе не раскрывает должность.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe037Restricted(bool revoked)
    {
        var access = 0;
        using var persons = new ScriptedConnection(new(), false)
        {
            Respond = cmd => cmd.CommandText == SQLQueries.SELECT_PersonOrganizationNames ||
                cmd.CommandText == SQLQueries.SELECT_PersonCurrentPositions
                    ? Script.Rows() : Respond(cmd, !revoked || cmd.CommandText != SQLQueries.SELECT_PersonAccessSnapshot || ++access == 1)
        };
        using var users = new ScriptedConnection(new(), false) { Respond = cmd => Respond(cmd) };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        var result = await PersonEmployeeComparisonData.ReadAsync(personsDb, usersDb, 7, 42);
        if (revoked) Assert.Null(result.Snapshot);
        else Assert.Empty(Assert.IsType<PersonEmployeeSnapshot>(result.Snapshot).EmployeePositions);
    }
}
