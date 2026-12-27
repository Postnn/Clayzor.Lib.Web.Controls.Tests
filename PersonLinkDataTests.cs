using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P32: пары, период, ориентация, запись, удаление и падежи.</summary>
public sealed class PersonLinkDataTests
{
    /// <summary>Инициализирует сопоставления сотрудника.</summary>
    public PersonLinkDataTests() => DapperColumnMapper.Initialize();

    /// <summary>Все четыре типа принимают только фактические виды сторон; вход возможен с любой стороны.</summary>
    [Theory]
    [InlineData(1, 1, 2)]
    [InlineData(2, 1, 1)]
    [InlineData(3, 2, 2)]
    [InlineData(4, 2, 1)]
    public async Task AllPairsAcceptMatchingSidesFromEitherEntry(int type, int parentType, int childType)
    {
        using var users = Users(new([Employee()]));
        using var persons = Persons(new([Type(type, parentType, childType), Sides(7, parentType, 8, childType),
            Script.Rows(), Write(), Script.Rows(Script.Row(("Id", 55)))]));
        var result = await PersonLinkData.SaveAsync(persons, users, "DOMAIN\\operator",
            NewRequest(type, fixedParent: type % 2 == 1));
        Assert.Equal(new PersonLinkWriteResult(PersonLinkWriteStatus.Saved, 55), result);
        var write = Assert.Single(persons.CommandLog.Where(sql => sql == SQLQueries.SP_PersonLinkWrite));
        Assert.NotNull(write);
        Assert.Single(persons.CommandLog.Where(sql => sql == SQLQueries.SP_PersonLinkWrite));
        Assert.Equal(1, persons.CommittedTransactions);
    }

    /// <summary>Невалидные даты, 301 символ и параметр вне 0/1/2 отклонены до любого SQL.</summary>
    [Fact]
    public async Task InvalidInputDoesNotTouchDatabase()
    {
        using var users = Users(new());
        using var persons = Persons(new());
        var equal = NewRequest(1) with { From = new DateTime(2026, 1, 2), To = new DateTime(2026, 1, 2) };
        var overflow = NewRequest(1) with { To = DateTime.MaxValue.Date };
        Assert.Equal(PersonLinkWriteStatus.Denied, (await PersonLinkData.SaveAsync(persons, users, "DOMAIN\\operator", overflow)).Status);
        var longText = NewRequest(1) with { Description = new string('x', 301) };
        var parameter = NewRequest(1) with { Parameter = 3 };
        Assert.Equal(PersonLinkWriteStatus.Denied, (await PersonLinkData.SaveAsync(persons, users, "DOMAIN\\operator", equal)).Status);
        Assert.Equal(PersonLinkWriteStatus.Denied, (await PersonLinkData.SaveAsync(persons, users, "DOMAIN\\operator", longText)).Status);
        Assert.Equal(PersonLinkWriteStatus.Denied, (await PersonLinkData.SaveAsync(persons, users, "DOMAIN\\operator", parameter)).Status);
        Assert.Empty(users.CommandLog);
        Assert.Empty(persons.CommandLog);
    }

    /// <summary>Существующая запись допускает смену типа и переносит включительную До в исключительную границу один раз.</summary>
    [Fact]
    public async Task ExistingLinkCanChangeTypeAndStoresInclusiveToOnce()
    {
        var original = Snapshot(10, 1, 7, 8, 1, 2, new DateTime(2026, 1, 1), new DateTime(2026, 1, 2));
        var request = ExistingRequest(original) with { TypeId = (ТипыСвязейЛиц)3, ParentId = 9, Parameter = 0,
            From = new DateTime(2026, 2, 3, 18, 30, 0), To = new DateTime(2026, 2, 4, 12, 0, 0) };
        using var users = Users(new([Employee()]));
        using var persons = Persons(new([Current(original), Type(3, 2, 2), Sides(9, 2, 8, 2), Write()]));
        var result = await PersonLinkData.SaveAsync(persons, users, "DOMAIN\\operator", request);
        Assert.Equal(PersonLinkWriteStatus.Saved, result.Status);
        var index = persons.CommandLog.ToList().IndexOf(SQLQueries.SP_PersonLinkWrite);
        var values = persons.ParameterLog[index];
        Assert.Equal(1, values["WhatDo"]);
        Assert.Equal(new DateTime(2026, 2, 3), values["От"]);
        Assert.Equal(new DateTime(2026, 2, 5), values["До"]);
    }

    /// <summary>Изменённая в БД ориентация и неправильная новая пара отвергаются без вызова процедуры.</summary>
    [Fact]
    public async Task StaleDirectionAndInvalidPairAreRejected()
    {
        var original = Snapshot(10, 2, 7, 8, 1, 1);
        var changed = original with { ParentId = 9 };
        using var staleUsers = Users(new([Employee()]));
        using var stale = Persons(new([Current(changed)]));
        var result = await PersonLinkData.SaveAsync(stale, staleUsers, "DOMAIN\\operator", ExistingRequest(original));
        Assert.Equal(PersonLinkWriteStatus.Conflict, result.Status);
        Assert.Empty(stale.CommandLog.Where(sql => sql == SQLQueries.SP_PersonLinkWrite));

        using var deniedUsers = Users(new([Employee()]));
        using var denied = Persons(new([Type(1, 1, 2), Sides(7, 2, 8, 2)]));
        result = await PersonLinkData.SaveAsync(denied, deniedUsers, "DOMAIN\\operator", NewRequest(1));
        Assert.Equal(PersonLinkWriteStatus.Denied, result.Status);
        Assert.Empty(denied.CommandLog.Where(sql => sql == SQLQueries.SP_PersonLinkWrite));
    }

    /// <summary>Повтор той же подтверждённой вставки возвращает существующий ID без второго вызова.</summary>
    [Fact]
    public async Task ConfirmedInsertIsIdempotent()
    {
        using var users = Users(new([Employee(), Employee()]));
        using var persons = Persons(new([
            Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(), Write(), Script.Rows(Script.Row(("Id", 55))),
            Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(Script.Row(("Id", 55)))
        ]));
        var first = await PersonLinkData.SaveAsync(persons, users, "DOMAIN\\operator", NewRequest(1));
        var second = await PersonLinkData.SaveAsync(persons, users, "DOMAIN\\operator", NewRequest(1));
        Assert.Equal(new PersonLinkWriteResult(PersonLinkWriteStatus.Saved, 55), first);
        Assert.Equal(new PersonLinkWriteResult(PersonLinkWriteStatus.NoChanges, 55), second);
        Assert.Single(persons.CommandLog.Where(sql => sql == SQLQueries.SP_PersonLinkWrite));
        Assert.Equal(2, persons.CommittedTransactions);
    }

    /// <summary>Удаление использует серверный исходный снимок; чужой ID и связь с контактом не удаляются.</summary>
    [Fact]
    public async Task DeleteChecksOriginalAndAttachedContacts()
    {
        var original = Snapshot(10, 1, 7, 8, 1, 2);
        using var deniedUsers = Users(new());
        using var denied = Persons(new());
        var wrong = await PersonLinkData.DeleteAsync(denied, deniedUsers, "DOMAIN\\operator",
            new(999, original, 8, false));
        Assert.Equal(PersonLinkWriteStatus.Denied, wrong.Status);
        Assert.Empty(denied.CommandLog);

        using var contactUsers = Users(new([Employee()]));
        using var contacts = Persons(new([Current(original), Script.Rows(Script.Row(("Value", 1)))]));
        var blocked = await PersonLinkData.DeleteAsync(contacts, contactUsers, "DOMAIN\\operator",
            new(10, original, 8, false));
        Assert.Equal(PersonLinkWriteStatus.HasContacts, blocked.Status);
        Assert.Empty(contacts.CommandLog.Where(sql => sql == SQLQueries.SP_PersonLinkWrite));

        using var users = Users(new([Employee()]));
        using var persons = Persons(new([Current(original), Script.Rows(Script.Row(("Value", 0))), Write()]));
        var deleted = await PersonLinkData.DeleteAsync(persons, users, "DOMAIN\\operator", new(10, original, 8, false));
        Assert.Equal(PersonLinkWriteStatus.Deleted, deleted.Status);
        var index = persons.CommandLog.ToList().IndexOf(SQLQueries.SP_PersonLinkWrite);
        Assert.Equal(2, persons.ParameterLog[index]["WhatDo"]);
        Assert.Equal(10, persons.ParameterLog[index]["КодСвязиЛиц"]);
    }

    /// <summary>Неизвестное слово не читает Падежи повторно и не меняет связь.</summary>
    [Fact]
    public async Task UnknownWordDoesNotWriteOrReadCases()
    {
        using var users = Users(new([Script.Rows()]));
        using var persons = Persons(new());
        var rows = await PersonCaseData.ReadAsync(persons, users, "неизвестное");
        Assert.Empty(rows);
        Assert.Single(users.CommandLog);
        Assert.Empty(persons.CommandLog);
    }

    private static PersonLinkWriteRequest NewRequest(int type, bool fixedParent = true) => new(0,
        (ТипыСвязейЛиц)type, 7, 8, null, null, "Должность", type == 1 ? 2 : 0, fixedParent ? 7 : 8, fixedParent, null);

    private static PersonLinkWriteRequest ExistingRequest(PersonLinkSnapshot original) => new(original.Id,
        original.TypeId, original.ParentId, original.ChildId, original.From, original.To, original.Description,
        original.Parameter, original.ChildId, false, original);

    private static PersonLinkSnapshot Snapshot(int id, int type, int parent, int child, int parentType, int childType,
        DateTime? from = null, DateTime? to = null) => new(id, (ТипыСвязейЛиц)type, parent, child,
        "Родитель", "Потомок", parentType, childType, from, to, "Описание", type == 1 ? 1 : 0, 4,
        new DateTime(2026, 1, 1, 10, 0, 0));

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));

    private static ScriptEntry Type(int id, int parent, int child) => Script.Rows(Script.Row(("Id", id),
        ("ParentType", parent), ("ChildType", child), ("ParentName", "Родитель"), ("ChildName", "Потомок")));

    private static ScriptEntry Sides(int parent, int parentType, int child, int childType) => Script.Rows(
        Script.Row(("PersonId", parent), ("Name", "Родитель"), ("PersonType", parentType)),
        Script.Row(("PersonId", child), ("Name", "Потомок"), ("PersonType", childType)));

    private static ScriptEntry Current(PersonLinkSnapshot value) => Script.Rows(Script.Row(
        ("Id", value.Id), ("TypeId", (int)value.TypeId), ("ParentId", value.ParentId), ("ChildId", value.ChildId),
        ("StorageFrom", value.From ?? new DateTime(1980, 1, 1)),
        ("StorageTo", value.To?.AddDays(1) ?? new DateTime(2050, 1, 1)),
        ("Description", value.Description), ("Parameter", value.Parameter), ("ChangedBy", value.ChangedBy),
        ("ChangedAt", value.ChangedAt), ("ParentName", value.ParentName), ("ChildName", value.ChildName),
        ("ParentType", value.ParentType), ("ChildType", value.ChildType)));

    private static ScriptEntry Write() => new() { AffectedRows = 1 };

    private static TestDatabase Users(Queue<ScriptEntry> scripts) => new("Server=users",
        new ScriptedConnection(scripts, false));

    private static TestDatabase Persons(Queue<ScriptEntry> scripts) => new("Server=persons",
        new ScriptedConnection(scripts, false) { AllowTransactions = true });

    private sealed class TestDatabase : IDisposable
    {
        private readonly ScriptedConnection _connection;
        private readonly DbManager _db;

        public TestDatabase(string connectionString, ScriptedConnection connection)
        {
            _connection = connection;
            _db = new DbManager(connectionString, null, () => connection);
        }

        public List<string> CommandLog => _connection.CommandLog;
        public List<Dictionary<string, object?>> ParameterLog => _connection.ParameterLog;
        public int CommittedTransactions => _connection.CommittedTransactions;
        public static implicit operator DbManager(TestDatabase fixture) => fixture._db;
        public void Dispose() => _db.Dispose();
    }
}
