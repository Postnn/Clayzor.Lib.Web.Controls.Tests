using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки согласованности стороны связи при восстановлении, чтении и командах контакта.</summary>
public sealed class Issue159R2ContactRemainingTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public Issue159R2ContactRemainingTests() => DapperColumnMapper.Initialize();

    /// <summary>PE-022: обе разрешённые ориентации дают одинаковый результат во всех пяти командах, обратная сторона отклоняется.</summary>
    [Theory]
    [InlineData(7, 42, 7, 1, 1, true)]
    [InlineData(7, 42, 42, 2, 1, true)]
    [InlineData(42, 7, 7, 1, 1, false)]
    [InlineData(42, 7, 42, 2, 1, false)]
    [InlineData(7, 42, 7, 1, 2, false)]
    public async Task Pe022BothLinkOrientationsUseSameReadAndWriteSide(
        int parentId, int childId, int contextId, int ownerType, int linkType, bool expectedAllowed)
    {
        using var persons = new ScriptedConnection(new(), false)
        {
            Respond = command => ContactResponse(command, parentId, childId, linkType, access: 2)
        };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        var failures = new List<string>();

        var lookup = await PersonLookupSelectionData.GetContactByIdAsync(personsDb, contextId, [54], 13, ownerType);
        if ((lookup is not null) != expectedAllowed) failures.Add($"GetById: {Describe(lookup is not null)}");
        var contact = await PersonContactData.ReadAsync(personsDb, 13, contextId);
        if ((contact is not null) != expectedAllowed) failures.Add($"Read: {Describe(contact is not null)}");
        if (contact is not null && (contact.OwnerPersonId != contextId || contact.OwnerPersonType != ownerType))
            failures.Add($"Read owner: {contact.OwnerPersonId}/{contact.OwnerPersonType}");

        var write = new PersonContact
        {
            Id = 13, PersonId = null, PersonLinkId = 5, ContactTypeId = 54, OtherContact = "Значение",
            OwnerPersonId = contextId, OwnerPersonType = ownerType, AccessLevel = 2,
            ChangedBy = 4, ChangedAt = new DateTime(2026, 12, 1)
        };
        var updated = await PersonContactData.SaveAsync(personsDb, usersDb, "DOMAIN\\operator", contextId, write);
        var expectedWrite = expectedAllowed ? PersonSaveStatus.Saved : PersonSaveStatus.Conflict;
        if (updated.Status != expectedWrite) failures.Add($"UPDATE: {updated.Status}");
        var deleted = await PersonContactData.DeleteAsync(personsDb, usersDb, "DOMAIN\\operator", contextId, write);
        if (deleted.Status != expectedWrite) failures.Add($"DELETE: {deleted.Status}");
        var inserted = await PersonContactData.SaveAsync(personsDb, usersDb, "DOMAIN\\operator", contextId,
            write with { Id = 0, ChangedAt = null });
        var expectedInsert = expectedAllowed ? PersonSaveStatus.Saved : PersonSaveStatus.Denied;
        if (inserted.Status != expectedInsert) failures.Add($"INSERT: {inserted.Status}");

        foreach (var sql in new[] { SQLQueries.SELECT_PersonContactLookupById, SQLQueries.SELECT_PersonContact,
                     SQLQueries.INSERT_PersonContact, SQLQueries.UPDATE_PersonContact, SQLQueries.DELETE_PersonContact })
            if (persons.CommandLog.Count(item => item == sql) != 1) failures.Add($"Число команд: {sql}");
        Assert.Empty(failures);
    }

    /// <summary>Изменённые SELECT контактов и замещения соответствуют грамматике SQL Server 2008 R2.</summary>
    [Fact]
    public void Pe022AndPe028ChangedSqlPassesScriptDom()
    {
        foreach (var sql in new[] { SQLQueries.SELECT_PersonContactLookupById, SQLQueries.SELECT_PersonContact,
                     SQLQueries.UPDATE_PersonContact, SQLQueries.DELETE_PersonContact, SQLQueries.SELECT_EmployeeReplacement })
        {
            using var reader = new StringReader(sql);
            _ = new TSql100Parser(initialQuotedIdentifiers: true).Parse(reader, out var errors);
            Assert.Empty(errors);
        }
    }

    private static string Describe(bool found) => found ? "строка" : "0 строк";

    private static ScriptEntry ContactResponse(DbCommand command, int parentId, int childId, int linkType, int access)
    {
        var sql = command.CommandText;
        if (sql == SQLQueries.SELECT_PersonContactLookupById)
        {
            var personId = Parameter(command, "PersonId");
            var ownerType = Parameter(command, "OwnerType");
            var linked = sql.Contains("@OwnerType=2 AND l.КодЛицаПотомка=@PersonId", StringComparison.Ordinal) &&
                sql.Contains("@OwnerType=1 AND l.КодЛицаРодителя=@PersonId", StringComparison.Ordinal);
            var found = linkType == 1 && access > 0 && (linked
                ? ownerType == 2 && childId == personId || ownerType == 1 && parentId == personId ||
                    ownerType == 0 && (childId == personId || parentId == personId)
                : childId == personId || parentId == personId);
            return found ? Script.Rows(Script.Row(("Id", 13), ("PersonId", 0), ("TypeId", 54),
                ("LinkId", 5), ("Name", "Контакт"))) : Script.Rows();
        }
        if (sql == SQLQueries.SELECT_PersonContact)
        {
            var contextId = Parameter(command, "ContextPersonId");
            var ownerType = contextId == 7 ? 1 : 2;
            var linked = sql.Contains("l.КодЛицаПотомка=@ContextPersonId AND owner.ТипЛица=2", StringComparison.Ordinal) &&
                sql.Contains("l.КодЛицаРодителя=@ContextPersonId AND owner.ТипЛица=1", StringComparison.Ordinal);
            var found = linkType == 1 && access > 0 && (linked
                ? childId == contextId && ownerType == 2 || parentId == contextId && ownerType == 1
                : childId == contextId || parentId == contextId);
            return found ? Script.Rows(ContactRow(contextId, ownerType, access)) : Script.Rows();
        }
        if (sql is SQLQueries.INSERT_PersonContact or SQLQueries.UPDATE_PersonContact or SQLQueries.DELETE_PersonContact)
        {
            var contextId = Parameter(command, "ContextPersonId");
            var ownerType = Parameter(command, "OwnerType");
            var allowed = linkType == 1 && access >= 2 &&
                (ownerType == 2 && childId == contextId || ownerType != 2 && parentId == contextId);
            return sql == SQLQueries.INSERT_PersonContact
                ? Script.Rows(Script.Row(("Value", allowed ? 13 : null)))
                : new ScriptEntry { AffectedRows = allowed ? 1 : 0 };
        }
        return Script.Rows();
    }

    private static Dictionary<string, object?> ContactRow(int contextId, int ownerType, int access) =>
        Script.Row(("Id", 13), ("PersonId", null), ("PersonLinkId", 5), ("ContactTypeId", 54),
            ("ContactText", "Контакт"), ("ContactTextRL", ""), ("CountryId", null), ("Zip", ""),
            ("Region", ""), ("CityName", ""), ("CityNameRus", ""), ("Address", ""),
            ("CountryPhoneCode", ""), ("CityPhoneCode", ""), ("PhoneNumber", ""), ("PhoneNumberAdd", ""),
            ("PhoneNumberCorporative", ""), ("OtherContact", "Значение"), ("Comment", ""),
            ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 12, 1)),
            ("OwnerPersonId", contextId), ("OwnerPersonType", ownerType), ("AccessLevel", access));

    private static int Parameter(DbCommand command, string name) => Convert.ToInt32(command.Parameters
        .Cast<DbParameter>().Single(parameter => parameter.ParameterName.TrimStart('@') == name).Value);

    private static ScriptEntry UserResponse(DbCommand command) =>
        command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
            ? Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"),
                ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)))
            : Script.Rows();

    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);

    /// <summary>Та же версия строки после отзыва прав. Модель проверяет параметры и защиту самой SQL-команды.</summary>
    [Theory]
    [InlineData(3, false, 9, true)]
    [InlineData(2, false, 9, false)]
    [InlineData(3, true, 9, false)]
    [InlineData(4, true, 9, true)]
    [InlineData(1, true, 4, true)]
    [InlineData(0, false, 4, false)]
    public async Task Audit064Threshold(int level, bool verified, int author, bool allowed)
    {
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var persons = new ScriptedConnection(new(), false)
        {
            Respond = command =>
            {
                Assert.Equal(SQLQueries.UPDATE_PersonContact, command.CommandText);
                Assert.Equal(42, Parameter(command, "ContextPersonId"));
                Assert.Equal(4, Parameter(command, "CurrentEmployeeId"));
                var guarded = command.CommandText.Contains("ПунктыМенюЛиц") &&
                    command.CommandText.Contains("MinДоступ_Проверено") && command.CommandText.Contains("MinДоступ_НеПроверено") &&
                    command.CommandText.Contains("owner.Проверено") && command.CommandText.Contains("c.Изменил=@CurrentEmployeeId");
                var granted = !guarded || level >= (verified ? 4 : 3);
                var pass = level >= 2 && granted || level > 0 && author == 4;
                return new ScriptEntry { AffectedRows = pass ? 1 : 0 };
            }
        };
        var model = new PersonContact { Id = 13, ContactTypeId = 54, PersonId = 42, OwnerPersonId = 42, OwnerPersonType = 2,
            OtherContact = "Правка", ChangedBy = 4, ChangedAt = new DateTime(2026, 12, 1), AccessLevel = 3 };
        var result = await PersonContactData.SaveAsync(Db(persons), Db(users), "operator", 42, model);
        Assert.Equal(allowed, result.Status == PersonSaveStatus.Saved);
        Assert.Contains("ПунктыМенюЛиц", SQLQueries.SELECT_PersonContact);
        Assert.Contains("ПунктыМенюЛиц", SQLQueries.DELETE_PersonContact);
        Assert.DoesNotContain("c.Изменил=@CurrentEmployeeId", SQLQueries.DELETE_PersonContact);
    }
}
