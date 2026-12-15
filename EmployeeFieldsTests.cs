using Kesco.App.Web.Users.Components.Pages;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Services;
using System.Security.Claims;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки редактора и внешней команды без изменения БД.</summary>
public sealed class EmployeeFieldsTests
{
    /// <summary>Кадровик может изменить только состояние.</summary>
    [Fact]
    public void MixedChangesAreRejected()
    {
        var row = new EmployeeFields { Id = 42, Status = 0 };
        var next = row with { Status = 3 };
        Assert.Null(row.Validate(next, false, true));
        Assert.NotNull(row.Validate(next, false, false));
        next.Notes = "заметка";
        Assert.NotNull(row.Validate(next, false, true));
        Assert.Null(row.Validate(next, true, false));
        Assert.Equal(["Состояние", "Примечания"], row.Changes(next).Select(x => x.Column));
        Assert.False(row.Changed(row with { Notes = "" }));
    }

    /// <summary>Проверки латиницы, группы и отсутствующего аккаунта.</summary>
    [Fact]
    public void ValidateNamesAndAccount()
    {
        var row = new EmployeeFields { Id = 42, Status = 0, Given = "Иван", Patronymic = "Петрович" };
        Assert.True(row.IsGroup);
        Assert.NotNull(row.Validate(row, true, false));
        Assert.Null(row.Validate(row with { FirstName = "Ivan" }, true, false));
        Assert.Null(row.Validate(row with { Login = "sample", AccountDisabled = true }, true, false));
        Assert.False(row.Changed(row with { AccountDisabled = true }));
        Assert.True((row with { AccountDisabled = false }).Changed(row with { AccountDisabled = true }));
        Assert.False(EmployeeAccount.CanReadOu(1, ""));
        Assert.False(EmployeeAccount.CanReadOu(2, "sample"));
        Assert.True(EmployeeAccount.CanReadOu(1, "sample"));
    }

    /// <summary>Разблокировка проверяет отдельную роль, оператора и существующий аккаунт.</summary>
    [Theory]
    [InlineData(31, false)]
    [InlineData(101, true)]
    [InlineData(102, true)]
    [InlineData(103, false)]
    public async Task UnlockRequiresFreshGrant(int role, bool permitted)
    {
        var calls = new List<int>();
        Task Execute(int id) { calls.Add(id); return Task.CompletedTask; }
        var actor = new Employee { Id = 7 };
        actor.SetRoleGrants([new EmployeeRoleGrant { RoleId = role }]);
        var target = new EmployeeFields { Id = 42, AccountDisabled = false };
        Assert.Equal(permitted, await EmployeeAccount.TryUnlockAsync(actor, 7, target, Execute));
        Assert.False(await EmployeeAccount.TryUnlockAsync(actor, 8, target, Execute));
        Assert.False(await EmployeeAccount.TryUnlockAsync(actor, 7, target with { AccountDisabled = null }, Execute));
        actor.SetRoleGrants([]);
        Assert.False(await EmployeeAccount.TryUnlockAsync(actor, 7, target, Execute));
        Assert.Equal(permitted ? new[] { 42 } : Array.Empty<int>(), calls);
    }

    /// <summary>Проверяет узкое обновление, отсутствие записи при запрете и конфликт.</summary>
    [Theory]
    [InlineData(true, false, 1, true)]
    [InlineData(true, false, 0, false)]
    [InlineData(true, true, 1, false)]
    [InlineData(false, false, 1, false)]
    public async Task ApplyChecksActorAndOriginalStatus(bool personnel, bool mixed, int affected, bool success)
    {
        DapperColumnMapper.Initialize();
        var commands = new Queue<ScriptEntry>();
        commands.Enqueue(Script.Rows(Script.Row(("КодСотрудника", 7), ("Сотрудник", "Оператор"))));
        commands.Enqueue(Script.Rows(Script.Row(("RoleId", personnel ? 31 : 103), ("PersonId", 0))));
        commands.Enqueue(Script.Scalar(affected));
        var connection = new ScriptedConnection(commands, emulateEquipmentIdentity: false);
        using var db = new DbManager("Server=test", new ClayErrorService(), () => connection);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "operator")], "test"));
        var row = new EmployeeFields { Id = 42, Status = 0 };
        var next = row with { Status = 3, Notes = mixed ? "запрещено" : null };
        var error = await row.ApplyAsync(db, next, user, 7);
        Assert.Equal(success, error == null);
        var writes = connection.CommandLog.Where(sql => sql.Contains("UPDATE dbo.Сотрудники")).ToArray();
        if (personnel && !mixed)
        {
            var sql = Assert.Single(writes);
            Assert.Contains("[Состояние]=@old0", sql);
            Assert.DoesNotContain("Примечания", sql);
        }
        else Assert.Empty(writes);
    }

    /// <summary>Обычный оператор не читает OU. Повторная пустая выдача очищает сведения.</summary>
    [Fact]
    public async Task StatusIsFreshAndOuIsRestricted()
    {
        var features = Script.Rows(Script.Row(("StatusProc", 1), ("UnlockProc", 2), ("DirectoryView", 3)));
        var commands = new Queue<ScriptEntry>();
        commands.Enqueue(features);
        commands.Enqueue(Script.Rows(Script.Row(("IsAccountLocked", 1), ("PwdExpires", new DateTime(2020, 1, 1)))));
        commands.Enqueue(features);
        commands.Enqueue(Script.Rows());
        commands.Enqueue(features);
        commands.Enqueue(Script.Rows(Script.Row(("Path", "CN=Sample,OU=Test,OU=Support,DC=example"))));
        commands.Enqueue(Script.Rows());
        var connection = new ScriptedConnection(commands);
        using var db = new DbManager("Server=test", new ClayErrorService(), () => connection);
        var accounts = new EmployeeAccount(db);
        var row = new EmployeeFields { Id = 42, AccountDisabled = false, Login = "sample" };
        var actor = new Employee { Id = 2 };
        var first = await accounts.ReadAsync(row, actor);
        Assert.Equal(1, first.Status?.IsAccountLocked);
        Assert.Equal(new DateTime(2020, 1, 1), first.Status?.PwdExpires);
        Assert.Null(first.Status?.PwdLastSet);
        Assert.False(first.CanUnlock);
        Assert.Null(first.Ou);
        Assert.Null((await accounts.ReadAsync(row, actor)).Status);
        var directory = await accounts.ReadAsync(row, new Employee { Id = 1 });
        Assert.Equal("OU=Test, OU=Support", directory.Ou);
        Assert.Single(connection.CommandLog.Where(x => x.Contains("FROM dbo.vwADSI_AllUsers")));
        Assert.Empty(commands);
        Assert.Null((await accounts.ReadAsync(row with { AccountDisabled = null }, actor)).Status);
    }

    /// <summary>Граница истечения, разные сезонные смещения и порядок строк V4.</summary>
    [Fact]
    public async Task AccountNotificationsKeepOrderAndUtcBoundary()
    {
        var now = new DateTimeOffset(2026, 12, 15, 20, 0, 0, TimeSpan.Zero);
        var row = new EmployeeFields { AccountDisabled = false, AccountExpires = now.UtcDateTime };
        var status = new EmployeeAccountStatus
        {
            IsAccountLocked = 1, PwdLastSet = new DateTime(2026, 7, 1, 21, 0, 0), PwdExpires = now.UtcDateTime.AddSeconds(1)
        };
        static ValueTask<int> Offset(DateTime utc) => ValueTask.FromResult(utc.Month == 7 ? 180 : 120);
        var lines = await EmployeeNotifications.AccountAsync(row, status, now, Offset);
        Assert.Collection(lines,
            x => Assert.Equal(("учетная запись заблокирована", true), x),
            x => Assert.Equal(("действует до: 15.12.26 22:00:00", true), x),
            x => Assert.Equal(("пароль был изменён: 02.07.26 00:00:00", false), x),
            x => Assert.Equal(("срок действия пароля истекает: 15.12.26 22:00:01", false), x));
        var expired = await EmployeeNotifications.AccountAsync(row, status, now.AddSeconds(1), Offset);
        Assert.Equal(("срок действия пароля истек: 15.12.26 22:00:01", true), expired[^1]);
        var onlyAccount = await EmployeeNotifications.AccountAsync(row, null, now.AddSeconds(-1), Offset);
        Assert.Equal(("действует до: 15.12.26 22:00:00", false), Assert.Single(onlyAccount));
        Assert.Empty(await EmployeeNotifications.AccountAsync(row with { AccountDisabled = null }, status, now, Offset));
        Assert.Empty(await EmployeeNotifications.AccountAsync(row with { AccountExpires = null }, null, now, Offset));
    }

    /// <summary>Обязательность и сообщения зависят от полномочий, статуса и отключения аккаунта.</summary>
    [Fact]
    public void ValidationPreservesLegacyMessagePriority()
    {
        var row = new EmployeeFields { Id = 42, Surname = "Иванов", Given = "Иван", Status = 0, AccountDisabled = false };
        Assert.Equal(EmployeeFields.MissingLastName, row.Validate(row, true, true));
        Assert.Equal(EmployeeFields.MissingFirstName, row.Validate(row with { LastName = "Ivanov" }, true, true));
        Assert.Null(row.Validate(row with { AccountDisabled = true }, true, false));
        Assert.Equal("Нет прав на изменение данных", row.Validate(row with { Notes = "правка" }, false, true));
        Assert.Equal("Вы можете менять только состояние сотрудника",
            row.Validate(row with { Notes = "правка", Status = 3 }, false, true));
    }
}
