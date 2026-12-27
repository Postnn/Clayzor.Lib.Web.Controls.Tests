using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Services;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P28: порядок 2→1/3, единая транзакция, откаты и одиночный UI-цикл.</summary>
public sealed class PersonCompositeSaveTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public PersonCompositeSaveTests() => DapperColumnMapper.Initialize();

    /// <summary>Natural сначала изменяет лицо, затем создаёт либо изменяет версию; повтор команды не смешивает действия.</summary>
    [Theory]
    [InlineData(SaveAction.СоздатьКарточку)]
    [InlineData(SaveAction.РедактироватьКарточку)]
    public async Task NaturalUsesTwoThenVersionAction(SaveAction action)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Access(7, 2), Saved(7), Access(7, 2), Saved(7),
            Access(7, 2), Saved(7), Access(7, 2), Saved(7)
        ]), false) { AllowTransactions = true };
        var request = Request(Individual(7, action));
        request = request with { UpdatePersonFirst = true };
        var personDb = Db(persons);
        PersonHistoricalWriteGate.RegisterIsolated(personDb);
        for (var repeat = 0; repeat < 2; repeat++)
        {
            var result = await PersonCompositeSaveData.SaveIsolatedAsync(personDb, Db(users), "DOMAIN\\operator", request,
                cancellationToken: default, allowHistoricalWrites: true);
            Assert.Equal(PersonSaveStatus.Saved, result.Status);
            Assert.Equal(7, result.NewId);
        }
        var calls = persons.CommandLog.Select((sql, index) => (sql, index))
            .Where(item => item.sql == SQLQueries.SP_PersonIndividualCardSave).ToArray();
        Assert.Equal(4, calls.Length);
        Assert.Equal(new object[] { (byte)2, (byte)(byte)action, (byte)2, (byte)(byte)action },
            calls.Select(call => persons.ParameterLog[call.index]["WhatDo"]).ToArray());
        Assert.Equal(2, persons.CommittedTransactions);
    }

    /// <summary>P25: отказ действия 1 или 3 откатывает уже выполненное действие 2 без commit и повторной записи.</summary>
    [Theory]
    [InlineData(SaveAction.РедактироватьКарточку)]
    [InlineData(SaveAction.СоздатьКарточку)]
    public async Task VersionFailureRollsBackPersonUpdate(SaveAction action)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Access(7, 2), Saved(7), Access(7, 2), Saved(0)]), false)
            { AllowTransactions = true };
        var request = Request(Individual(7, action)) with
        { UpdatePersonFirst = true, RequisitesOperation = true };
        var personDb = Db(persons);
        PersonHistoricalWriteGate.RegisterIsolated(personDb);
        var result = await PersonCompositeSaveData.SaveIsolatedAsync(personDb, Db(users), "DOMAIN\\operator", request,
            cancellationToken: default, allowHistoricalWrites: true);
        Assert.Equal(PersonSaveStatus.InvalidResult, result.Status);
        Assert.Equal(0, result.NewId);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Equal(0, persons.CommittedTransactions);
        var calls = persons.CommandLog.Select((sql, index) => (sql, index))
            .Where(item => item.sql == SQLQueries.SP_PersonIndividualCardSave).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.Equal((byte)2, persons.ParameterLog[calls[0].index]["WhatDo"]);
        Assert.Equal((byte)action, persons.ParameterLog[calls[1].index]["WhatDo"]);
        Assert.Equal(2, persons.CommandLog.Count(sql => sql == SQLQueries.SP_PersonIndividualCardSave));
    }

    /// <summary>PE-010: составная запись, прямой InsUpd и удаление версии Natural запрещены по умолчанию.</summary>
    [Fact]
    public async Task R2NaturalHistoricalWritesAreDeniedByDefault()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Access(7, 2), Saved(7), Access(7, 2), Saved(7), new ScriptEntry { AffectedRows = 1 }
        ]), false) { AllowTransactions = true };
        var card = Individual(7, SaveAction.РедактироватьКарточку);
        var composite = await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator",
            Request(card) with { UpdatePersonFirst = true });
        var direct = await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator",
            Individual(7, SaveAction.СоздатьКарточку), requisitesOperation: true);
        var deletion = await NaturalPersonData.DeleteAsync(Db(persons), Db(users), "DOMAIN\\operator", 11, 7);
        Assert.Equal(PersonSaveStatus.Denied, composite.Status);
        Assert.Equal(PersonSaveStatus.Denied, direct.Status);
        Assert.Equal(PersonSaveStatus.Denied, deletion.Status);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>Создание, типы, ответственные и работодатель выполняются в указанном порядке с одним commit.</summary>
    [Fact]
    public async Task CreateWithDependenciesUsesOneTransaction()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write(),
            LinkType(), LinkSides(), Script.Rows(), Write(), Script.Rows(Script.Row(("Id", 99)))
        ]), false) { AllowTransactions = true };
        var request = Request(Individual(0, SaveAction.СоздатьЛицо)) with
        {
            Types = new PersonTypeWriteRequest(0, 2, 0, [], [5]),
            ResponsibleEmployees = new ResponsibleMergeRequest(0, 0, [], [4]), EmployerId = 7
        };
        var result = await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", request);
        Assert.Equal(new PersonSaveOperationResult(PersonSaveStatus.Saved, 42, [], "Complete"), result);
        Assert.Equal(1, persons.CommittedTransactions);
        Assert.Equal(0, persons.RolledBackTransactions);
        var card = persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave);
        var type = persons.CommandLog.IndexOf(SQLQueries.SP_PersonTypeWrite);
        var responsible = persons.CommandLog.IndexOf(SQLQueries.INSERT_ResponsibleEmployee);
        var link = persons.CommandLog.LastIndexOf(SQLQueries.SP_PersonLinkWrite);
        Assert.True(card < type && type < responsible && responsible < link);
    }

    /// <summary>Отказ назначения откатывает уже выданный код и не запускает следующие этапы.</summary>
    [Fact]
    public async Task DependencyFailureRollsBackCard()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Saved(42), Script.Rows(), Access(42, 0)]), false)
            { AllowTransactions = true };
        var request = Request(Individual(0, SaveAction.СоздатьЛицо)) with
        {
            Types = new PersonTypeWriteRequest(0, 2, 0, [], [5]),
            ResponsibleEmployees = new ResponsibleMergeRequest(0, 0, [], [4]), EmployerId = 7
        };
        var result = await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", request);
        Assert.Equal(new PersonSaveOperationResult(PersonSaveStatus.Denied, 0, [], "Types"), result);
        Assert.Equal(0, persons.CommittedTransactions);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonLinkWrite);
    }

    /// <summary>SaveIssue останавливает составную операцию без исключения и назначений.</summary>
    [Fact]
    public async Task IssuesStopCompositeWithoutException()
    {
        var issue = Script.Row(("R", 1), ("КодЛица", 9), ("Кличка", "Похожее"),
            ("Поле", "ИНН"), ("Значение", "001"), ("Доступ", true));
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([new ScriptEntry { Rows = [issue], SetReaderOutputs = ReturnId(0) }]), false)
            { AllowTransactions = true };
        var request = Request(Individual(0, SaveAction.СоздатьЛицо)) with
        { ResponsibleEmployees = new ResponsibleMergeRequest(0, 0, [], [4]) };
        var result = await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", request);
        Assert.Equal(PersonSaveStatus.Issues, result.Status);
        Assert.Equal(9, Assert.Single(result.Issues).PersonId);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Single(persons.CommandLog);
    }

    /// <summary>SQL-ошибка карточки выбрасывается после rollback и не вызывает автоматический повтор.</summary>
    [Fact]
    public async Task SqlFailureRollsBackWithoutRetry()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            new ScriptEntry { Exception = SqlExceptionFactory.Create(50000, "failure") }
        ]), false) { AllowTransactions = true };
        await Assert.ThrowsAsync<SqlException>(() => PersonCompositeSaveData.SaveAsync(Db(persons), Db(users),
            "DOMAIN\\operator", Request(Individual(0, SaveAction.СоздатьЛицо))));
        Assert.Single(persons.CommandLog);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>Назначения при редактировании и неверный работодатель отклонены до SQL.</summary>
    [Fact]
    public async Task InvalidCompositeDoesNotTouchDatabase()
    {
        var users = new ScriptedConnection(new(), false);
        var persons = new ScriptedConnection(new(), false) { AllowTransactions = true };
        var wrong = Request(Individual(7, SaveAction.РедактироватьЛицо)) with
        { ResponsibleEmployees = new ResponsibleMergeRequest(0, 0, [], [4]) };
        var employer = Request(Individual(0, SaveAction.СоздатьЛицо)) with { EmployerId = 0 };
        var wrongKind = Request(new JuridicalCardForSave
        {
            WhatDo = SaveAction.СоздатьЛицо, Кличка = "Организация", От = new DateTime(2026, 4, 1), До = new DateTime(2026, 4, 2)
        }) with { EmployerId = 7 };
        Assert.Equal(PersonSaveStatus.Denied, (await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users),
            "DOMAIN\\operator", wrongKind)).Status);
        Assert.Equal(PersonSaveStatus.Denied, (await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users),
            "DOMAIN\\operator", wrong)).Status);
        Assert.Equal(PersonSaveStatus.Denied, (await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users),
            "DOMAIN\\operator", employer)).Status);
        Assert.Empty(users.CommandLog);
        Assert.Empty(persons.CommandLog);
    }

    /// <summary>Создание без назначений не вызывает Responsible и завершает карточку одним commit.</summary>
    [Fact]
    public async Task CreateWithoutResponsibleAssignmentsCommitsCardOnce()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Saved(42)]), false) { AllowTransactions = true };
        var result = await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator",
            Request(Individual(0, SaveAction.СоздатьЛицо)));
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        Assert.Equal(42, result.NewId);
        Assert.Equal(1, persons.CommittedTransactions);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.INSERT_ResponsibleEmployee ||
            sql == SQLQueries.DELETE_ResponsibleEmployee || sql == SQLQueries.UPDATE_ResponsiblePersonal);
    }

    /// <summary>Отказ и конфликт Responsible после NewID откатывают карточку без частичной записи.</summary>
    [Fact]
    public async Task ResponsibleDenialAndConflictRollBackNewCard()
    {
        var deniedUsers = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var deniedPersons = new ScriptedConnection(new([Saved(42), Script.Rows(), Access(42, 0)]), false)
            { AllowTransactions = true };
        var denied = await PersonCompositeSaveData.SaveAsync(Db(deniedPersons), Db(deniedUsers), "DOMAIN\\operator",
            Request(Individual(0, SaveAction.СоздатьЛицо)) with
            { ResponsibleEmployees = new ResponsibleMergeRequest(0, 0, [], [4]) });
        Assert.Equal(new PersonSaveOperationResult(PersonSaveStatus.Denied, 0, [], "ResponsibleEmployees"), denied);
        Assert.Equal(1, deniedPersons.RolledBackTransactions);
        Assert.Equal(0, deniedPersons.CommittedTransactions);
        Assert.DoesNotContain(deniedPersons.CommandLog, sql => sql == SQLQueries.INSERT_ResponsibleEmployee);

        var conflictUsers = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var conflictPersons = new ScriptedConnection(new([Saved(42),
            Script.Rows(Script.Row(("EmployeeId", 9), ("Personal", false))), Access(42, 4)]), false)
            { AllowTransactions = true };
        var conflict = await PersonCompositeSaveData.SaveAsync(Db(conflictPersons), Db(conflictUsers), "DOMAIN\\operator",
            Request(Individual(0, SaveAction.СоздатьЛицо)) with
            { ResponsibleEmployees = new ResponsibleMergeRequest(0, 0, [], [4]) });
        Assert.Equal(new PersonSaveOperationResult(PersonSaveStatus.Conflict, 0, [], "ResponsibleEmployees"), conflict);
        Assert.Equal(1, conflictPersons.RolledBackTransactions);
        Assert.Equal(0, conflictPersons.CommittedTransactions);
        Assert.DoesNotContain(conflictPersons.CommandLog, sql => sql == SQLQueries.DELETE_ResponsibleEmployee);
    }

    /// <summary>Enter и кнопка, вызванные одновременно, запускают один цикл и снимают Running после завершения.</summary>
    [Fact]
    public async Task EnterAndButtonShareOneCycle()
    {
        var session = new PersonSaveOperationSession();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        Task<PersonSaveOperationResult> Operation(CancellationToken token)
        {
            calls++;
            return release.Task.ContinueWith(_ => new PersonSaveOperationResult(PersonSaveStatus.Saved, 7, [], "Complete"),
                token, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        var enter = session.RunAsync(Operation);
        var button = await session.RunAsync(Operation);
        Assert.Null(button);
        Assert.True(session.Running);
        release.SetResult();
        Assert.Equal(7, (await enter)?.NewId);
        Assert.False(session.Running);
        Assert.Equal(1, calls);
    }

    private static PersonCompositeSaveRequest Request(PersonCardForSave card) => new(card);
    private static IndividualCardForSave Individual(int personId, SaveAction action) => new()
    {
        WhatDo = action, КодЛица = personId, КодКарточки = action == SaveAction.РедактироватьКарточку ? 11 : 0,
        Кличка = "Лицо", От = new DateTime(2026, 4, 1), До = new DateTime(2026, 4, 2)
    };
    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Access(int id, int level, bool verified = false) => Script.Rows(Script.Row(("PersonId", id),
        ("AccessLevel", level), ("Verified", verified), ("PersonType", 2), ("BusinessProjectId", null)));
    private static ScriptEntry Saved(int id) => new() { Rows = [], SetReaderOutputs = ReturnId(id) };
    private static Action<DbParameterCollection> ReturnId(int id) => parameters =>
        parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id;
    private static ScriptEntry AllowedType(int id) => Script.Rows(Script.Row(("КодТипаЛица", id)));
    private static ScriptEntry AllowedEmployee(int id) => Script.Rows(Script.Row(("Value", id)));
    private static ScriptEntry LinkType() => Script.Rows(Script.Row(("Id", 1), ("ParentType", 1), ("ChildType", 2),
        ("ParentName", "Место работы"), ("ChildName", "Работник")));
    private static ScriptEntry LinkSides() => Script.Rows(
        Script.Row(("PersonId", 7), ("Name", "Работа"), ("PersonType", 1)),
        Script.Row(("PersonId", 42), ("Name", "Работник"), ("PersonType", 2)));
    private static ScriptEntry Write() => new() { AffectedRows = 1 };
    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);

    /// <summary>Согласие из второго шага не превращается в новую команду при смене действия.</summary>
    [Fact]
    public async Task Pe042ChangedSecondStep()
    {
        var issue = new ScriptEntry
        {
            Rows = [Script.Row(("R", 1), ("КодЛица", 9), ("Кличка", "Другое"), ("Доступ", true))],
            SetReaderOutputs = Saved(0).SetReaderOutputs
        };
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Access(7, 2), Saved(7), Access(7, 2), issue,
            Access(7, 2), Saved(7), Access(7, 2), Saved(7)]), false) { AllowTransactions = true };
        var request = Request(Individual(7, SaveAction.РедактироватьКарточку)) with
        { UpdatePersonFirst = true, RequisitesOperation = true };
        var personDb = Db(persons);
        PersonHistoricalWriteGate.RegisterIsolated(personDb);
        var first = await PersonCompositeSaveData.SaveIsolatedAsync(personDb, Db(users), "DOMAIN\\operator", request,
            cancellationToken: default, allowHistoricalWrites: true);
        Assert.Equal(PersonSaveStatus.Issues, first.Status);
        Assert.Equal(1, persons.RolledBackTransactions);
        var snapshot = PersonDuplicatePolicy.Snapshot(["7"]);
        var changed = request with { Card = Individual(7, SaveAction.СоздатьКарточку),
            Confirmation = new PersonSaveConfirmation(7, snapshot, snapshot, first.Issues) };
        var second = await PersonCompositeSaveData.SaveIsolatedAsync(personDb, Db(users), "DOMAIN\\operator", changed,
            cancellationToken: default, allowHistoricalWrites: true);
        Assert.Equal(PersonSaveStatus.Denied, second.Status);
        Assert.Equal(2, persons.CommandLog.Count(x => x == SQLQueries.SP_PersonIndividualCardSave));
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>Состав при создании проверяется по свежим ролям до первой записи обоих видов лиц.</summary>
    [Theory]
    [InlineData(true,0, "4", true)]
    [InlineData(true,0, "9", false)]
    [InlineData(true,0, "4,9", false)]
    [InlineData(true,0, "", false)]
    [InlineData(true,11, "9", true)]
    [InlineData(true,12, "9", true)]
    [InlineData(true,12, "", false)]
    [InlineData(true,11, "9,9", false)]
    [InlineData(false,0, "4", true)]
    [InlineData(false,0, "9", false)]
    [InlineData(false,0, "4,9", false)]
    [InlineData(false,0, "", false)]
    [InlineData(false,11, "9", true)]
    [InlineData(false,12, "9", true)]
    public async Task Audit063Responsible(bool natural, int role, string ids, bool allowed)
    {
        var desired = ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        var users = new ScriptedConnection(new([Employee(), role == 0 ? Script.Rows() :
            Script.Rows(Script.Row(("RoleId", role), ("PersonId", 7)))]), false);
        var persons = new ScriptedConnection(new([Saved(42), Script.Rows(), Access(42, 4),
            AllowedEmployee(desired.FirstOrDefault()), Write()]), false) { AllowTransactions = true };
        PersonCardForSave card = natural ? Individual(0, SaveAction.СоздатьЛицо)
            : new JuridicalCardForSave { WhatDo = SaveAction.СоздатьЛицо, Кличка = "Лицо", КодТерритории = 188, От = new DateTime(2026, 4, 1), До = new DateTime(2026, 4, 2) };
        var request = Request(card) with { ResponsibleEmployees = new(0, 999, [], desired) };
        var result = await PersonCompositeSaveData.SaveAsync(Db(persons), Db(users), "operator", request);
        if (!allowed)
        {
            Assert.Empty(persons.CommandLog);
            Assert.Equal(PersonSaveStatus.Denied, result.Status);
        }
        else
        {
            Assert.Equal(PersonSaveStatus.Saved, result.Status);
            Assert.Single(persons.CommandLog, x => x == SQLQueries.INSERT_ResponsibleEmployee);
            Assert.Equal(1, persons.CommittedTransactions);
        }
    }

    /// <summary>Полученное ранее разрешение не заменяет чтение ролей перед записью.</summary>
    [Fact]
    public async Task Audit063RoleRevoked()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(Script.Row(("RoleId", 12), ("PersonId", 0))),
            Employee(), Script.Rows()]), false);
        var userDb = Db(users);
        var actor = await Clayzor.Lib.Entities.Inventory.Employee.GetCurrentWithRolesAsync(userDb, "operator", default);
        Assert.True(PersonAccessPolicy.CanAssignOnCreate(actor));
        var persons = new ScriptedConnection(new(), false);
        var result = await PersonCompositeSaveData.SaveAsync(Db(persons), userDb, "operator",
            new(Individual(0, SaveAction.СоздатьЛицо)) { ResponsibleEmployees = new(0, 4, [], [9]) });
        Assert.Equal(PersonSaveStatus.Denied, result.Status);
        Assert.Empty(persons.CommandLog);
    }
}
