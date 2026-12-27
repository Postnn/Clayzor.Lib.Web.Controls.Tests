using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P39-C и неизвестного исхода: гонки Б → В → очистка и запрет повтора.</summary>
public sealed class PersonDeleteSessionP39Tests
{
    private const string Procedure = "master.dbo.sp_Delete_Лицо";

    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public PersonDeleteSessionP39Tests() => DapperColumnMapper.Initialize();

    /// <summary>P39-C: поздние ответы не возвращают прежнюю замену, очистка не вызывает удаление.</summary>
    [Fact]
    public async Task LateReplacementResponsesCannotRestoreSelection()
    {
        using var source = new ScriptedConnection(new(), false) { Respond = command => PersonResponse(command) };
        Func<DbCommand, ScriptEntry> respond = null!;
        var replacements = new List<ScriptedConnection>();
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var sourceDb = Db(source);
        using var replacementDb = Db(new ScriptedConnection(new(), false));
        using var usersDb = Db(users);
        DbManager Replacement(DbManager _)
        {
            var connection = new ScriptedConnection(new(), false) { Respond = command => respond(command) };
            replacements.Add(connection);
            return Db(connection);
        }
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        using var session = new PersonDeleteSession(sourceDb, replacementDb, usersDb, replacementFactory: Replacement);
        await session.SetSourceAsync(7);
        session.SetMode(PersonDeleteMode.WithReplacement);
        var bStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        respond = command => ReplacementResponse(command, bStarted, bRelease);
        var pendingB = session.SetReplacementAsync(42);
        await bStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var pending43 = session.SetReplacementAsync(43);
        await pending43.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(43, session.ReplacementPreview?.PersonId);
        bRelease.SetResult();
        await pendingB.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(43, session.ReplacementPreview?.PersonId);
        Assert.True(session.CanExecute);
        Assert.NotNull(session.CreateConfirmation());

        var vStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var vRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        respond = command => ReplacementResponse(command, vStarted, vRelease, secondStarted, secondRelease);
        var pendingV = session.SetReplacementAsync(44);
        await vStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var pendingSecond = session.SetReplacementAsync(45);
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        secondRelease.SetResult();
        await pendingSecond.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(45, session.ReplacementPreview?.PersonId);
        await session.SetReplacementAsync(null);
        Assert.Null(session.ReplacementPreview);
        Assert.False(session.CanExecute);
        vRelease.SetResult();
        await pendingV.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(session.ReplacementPreview);
        Assert.Equal(PersonDeleteStatus.Invalid, (await session.ExecuteAsync()).Status);
        Assert.DoesNotContain(users.CommandLog, sql => sql == Procedure);
        foreach (var connection in replacements) connection.Dispose();
    }

    /// <summary>P39-B: исключение после отправки запрещает второй вызов.</summary>
    [Fact]
    public async Task UnknownOutcomeBlocksSecondExecution()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = command => PersonResponse(command) };
        var sent = 0;
        using var users = new ScriptedConnection(new(), false)
        {
            Respond = command =>
            {
                if (command.CommandText != Procedure) return UserResponse(command);
                sent++;
                throw new InvalidOperationException("Потеря ответа");
            }
        };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        using var replacement = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var session = new PersonDeleteSession(personsDb, Db(replacement), usersDb, "DOMAIN\\operator");
        await session.SetSourceAsync(7);
        session.SetMode(PersonDeleteMode.WithoutReplacement);
        Assert.Equal(PersonDeleteStatus.Conflict, (await session.ExecuteAsync()).Status);
        Assert.True(session.Uncertain);
        await session.SetSourceAsync(8);
        session.SetMode(PersonDeleteMode.WithReplacement);
        Assert.True(session.Uncertain);
        Assert.Equal(PersonDeleteStatus.Invalid, (await session.ExecuteAsync()).Status);
        Assert.Equal(1, sent);
    }

    /// <summary>P39-A/B: режим без замены очищает скрытый ID и успех блокирует повтор.</summary>
    [Fact]
    public async Task WithoutReplacementClearsSelectionAndSuccessBlocksRepeat()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var replacement = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var personsDb = Db(persons);
        using var replacementDb = Db(replacement);
        using var usersDb = Db(users);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        using var session = new PersonDeleteSession(personsDb, replacementDb, usersDb, "DOMAIN\\operator", db => db);
        await session.SetSourceAsync(7);
        await session.SetReplacementAsync(42);
        session.SetMode(PersonDeleteMode.WithReplacement);
        Assert.True(session.CanExecute);
        session.SetMode(PersonDeleteMode.WithoutReplacement);
        Assert.Null(session.ReplacementId);
        Assert.True(session.CanExecute);
        Assert.Equal(PersonDeleteStatus.Ready, (await session.ExecuteAsync()).Status);
        Assert.Equal(PersonDeleteStatus.Invalid, (await session.ExecuteAsync()).Status);
        Assert.Equal(1, users.CommandLog.Count(sql => sql == Procedure));
    }

    /// <summary>P39-A: выбор замены не отменяет незавершённое чтение источника.</summary>
    [Fact]
    public async Task ReplacementDoesNotCancelSourceLoad()
    {
        var sourceStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sourceRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var source = new ScriptedConnection(new(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot
                ? new ScriptEntry { Rows = [AccessRow(7)], Started = sourceStarted, Release = sourceRelease, IgnoreCancellation = true }
                : PersonResponse(command)
        };
        using var replacement = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var session = new PersonDeleteSession(Db(source), Db(replacement), Db(users), replacementFactory: _ => Db(replacement));
        var pendingSource = session.SetSourceAsync(7);
        await sourceStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.SetReplacementAsync(42);
        Assert.Equal(42, session.ReplacementPreview?.PersonId);
        sourceRelease.SetResult();
        await pendingSource.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(7, session.SourcePreview?.PersonId);
    }

    /// <summary>Закрытие во время повторной проверки прав запрещает отправку удаления.</summary>
    [Fact]
    public async Task DisposeDuringRecheckStopsWrite()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rechecking = false;
        using var persons = new ScriptedConnection(new(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot && rechecking
                ? new ScriptEntry { Rows = [AccessRow(7)], Started = started, Release = release, IgnoreCancellation = true }
                : PersonResponse(command)
        };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var usersDb = Db(users);
        using var personsDb = Db(persons);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        using var session = new PersonDeleteSession(personsDb, personsDb, usersDb, "DOMAIN\\operator");
        await session.SetSourceAsync(7);
        session.SetMode(PersonDeleteMode.WithoutReplacement);
        rechecking = true;
        var pending = session.ExecuteAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        session.Dispose();
        release.SetResult();
        Assert.NotEqual(PersonDeleteStatus.Ready, (await pending.WaitAsync(TimeSpan.FromSeconds(5))).Status);
        Assert.DoesNotContain("master.dbo.sp_Delete_Лицо", users.CommandLog);
    }

    private static ScriptEntry ReplacementResponse(DbCommand command, TaskCompletionSource started,
        TaskCompletionSource release, TaskCompletionSource? secondStarted = null, TaskCompletionSource? secondRelease = null)
    {
        var personId = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
        if (command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot && personId is 42 or 44)
            return new ScriptEntry { Rows = [AccessRow(personId)], Started = started, Release = release, IgnoreCancellation = true };
        if (command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot && personId == 45 && secondStarted is not null)
            return new ScriptEntry { Rows = [AccessRow(personId)], Started = secondStarted, Release = secondRelease, IgnoreCancellation = true };
        return PersonResponse(command);
    }

    private static ScriptEntry PersonResponse(DbCommand command)
    {
        if (command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot)
        {
            var personId = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
            return Script.Rows(AccessRow(personId));
        }
        if (command.CommandText == SQLQueries.SELECT_PersonInfo)
        {
            var personId = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
            return Script.Rows(Script.Row(("Id", personId), ("Name", $"Лицо {personId}"), ("CardType", personId == 7 ? 1 : 2)));
        }
        if (command.CommandText == Procedure) throw new InvalidOperationException("Потеря ответа");
        return Script.Rows();
    }

    private static Dictionary<string, object?> AccessRow(int personId) => Script.Row(("PersonId", personId),
        ("AccessLevel", 3), ("Verified", false), ("PersonType", personId == 7 ? 1 : 2), ("BusinessProjectId", null));

    private static ScriptEntry UserResponse(DbCommand command) => command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
        ? Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)))
        : command.CommandText == Procedure ? new ScriptEntry { AffectedRows = 1 } : Script.Rows();

    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);

    /// <summary>Поздняя ошибка не убирает Б. Текущая ошибка разрешает повторное чтение того же ID.</summary>
    [Fact]
    public async Task Pe060LateErrorAndRetry()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var error = SqlExceptionFactory.Create(207, "fixture");
        using var source = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var sourceDb = Db(source);
        using var usersDb = Db(users);
        DbManager Factory(DbManager _)
        {
            var n = ++attempts;
            var db = new ScriptedConnection(new(), false)
            {
                Respond = command => n switch
                {
                    1 => new ScriptEntry { Started = started, Release = release, IgnoreCancellation = true, Exception = error },
                    3 => Script.Error(error),
                    _ => PersonResponse(command)
                }
            };
            return Db(db);
        }
        using var session = new PersonDeleteSession(sourceDb, sourceDb, usersDb, replacementFactory: Factory);
        await session.SetSourceAsync(7);
        session.SetMode(PersonDeleteMode.WithReplacement);
        var first = session.SetReplacementAsync(8);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try { await session.SetReplacementAsync(9); }
        finally { release.SetResult(); }
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(9, session.ReplacementPreview?.PersonId);
        await session.SetReplacementAsync(10);
        Assert.Null(session.ReplacementPreview);
        await session.SetReplacementAsync(10);
        Assert.Equal(10, session.ReplacementPreview?.PersonId);
        Assert.Empty(users.CommandLog);
    }
}
