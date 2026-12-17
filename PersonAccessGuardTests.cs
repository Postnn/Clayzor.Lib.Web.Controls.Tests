using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет свежие права и отклонение устаревших ответов Persons.</summary>
public class PersonAccessGuardTests
{
    private static ScriptEntry Employee(params ScriptEntry[] roles) => Script.Rows(Script.Row(
        ("КодСотрудника", 4), ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Role(int id, int personId) => Script.Rows(Script.Row(("RoleId", id), ("PersonId", personId)));
    private static ScriptEntry Snapshot(int id, int level, bool verified = true) =>
        Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", verified)));

    private static PersonAccessGuard Guard(Queue<ScriptEntry> users, Queue<ScriptEntry> persons)
    {
        DapperColumnMapper.Initialize();
        return new PersonAccessGuard(
            new DbManager("Server=persons", null, () => new ScriptedConnection(persons, false)),
            new DbManager("Server=users", null, () => new ScriptedConnection(users, false)),
            "DOMAIN\\operator");
    }

    /// <summary>После смены лица старая модель не выполняет действие и не читает новые права повторно.</summary>
    [Fact]
    public async Task StaleGenerationCannotRun()
    {
        using var guard = Guard(
            new([Employee(), Role(11, 7), Employee(), Role(11, 8)]),
            new([Snapshot(7, 4), Snapshot(8, 0)]));
        var first = await guard.ReadAsync(7);
        var second = await guard.ReadAsync(8);
        Assert.Equal(7, first.Snapshot.PersonId);
        Assert.Equal(8, second.Snapshot.PersonId);
        var called = false;
        var allowed = await guard.RunIfCurrentAsync(first, _ => true, _ => { called = true; return Task.CompletedTask; });
        Assert.False(allowed);
        Assert.False(called);
    }

    /// <summary>Отзыв роли после открытия блокирует операцию при свежей проверке.</summary>
    [Fact]
    public async Task RevokedRoleBlocksAction()
    {
        using var guard = Guard(
            new([Employee(), Role(11, 7), Employee(), Script.Rows()]),
            new([Snapshot(7, 4), Snapshot(7, 4)]));
        var opened = await guard.ReadAsync(7);
        Assert.True(PersonAccessPolicy.CanConfirmDuplicate(opened.CurrentUser!, 7));
        var called = false;
        var allowed = await guard.RunIfCurrentAsync(opened,
            context => PersonAccessPolicy.CanConfirmDuplicate(context.CurrentUser!, 7),
            _ => { called = true; return Task.CompletedTask; });
        Assert.False(allowed);
        Assert.False(called);
    }

    /// <summary>Прямое действие с проектом повторно проверяет роли 71–76 и блокируется после их отзыва.</summary>
    [Fact]
    public async Task RevokedProjectRoleBlocksDirectAction()
    {
        using var guard = Guard(
            new([Employee(), Role(71, 7), Employee(), Script.Rows()]),
            new([Snapshot(7, 4), Snapshot(7, 4)]));
        var opened = await guard.ReadAsync(7);
        Assert.True(PersonAccessPolicy.CanSelectBusinessProject(opened.CurrentUser!));
        var called = false;
        var allowed = await guard.RunIfCurrentAsync(opened,
            context => PersonAccessPolicy.CanSelectBusinessProject(context.CurrentUser!),
            _ => { called = true; return Task.CompletedTask; });
        Assert.False(allowed);
        Assert.False(called);
    }

    /// <summary>Запоздалый ответ прежнего лица отменяется и не возвращает его модель.</summary>
    [Fact]
    public async Task LateResponseIsRejected()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new ScriptEntry { Rows = Snapshot(7, 4).Rows, Started = started, Release = release };
        using var guard = Guard(
            new([Employee(), Script.Rows(), Employee(), Script.Rows()]),
            new([delayed, Snapshot(8, 1)]));
        var first = guard.ReadAsync(7);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = await guard.ReadAsync(8);
        Assert.Equal(8, second.Snapshot.PersonId);
        await Assert.ThrowsAsync<PersonAccessChangedException>(() => first);
        release.TrySetCanceled();
    }

    /// <summary>Отсутствие лица или сотрудника закрывает досье без дополнительных полей.</summary>
    [Fact]
    public async Task MissingPersonOrEmployeeFailsClosed()
    {
        using var missingPerson = Guard(new([Employee(), Script.Rows()]), new([Script.Rows()]));
        var denied = await missingPerson.ReadAsync(999);
        Assert.False(PersonAccessPolicy.CanReadDossier(denied));
        using var missingEmployee = Guard(new([Script.Rows()]), new([]));
        denied = await missingEmployee.ReadAsync(7);
        Assert.False(PersonAccessPolicy.CanReadDossier(denied));
        Assert.Equal(PersonAccessLevel.None, denied.Snapshot.Level);
    }
}
