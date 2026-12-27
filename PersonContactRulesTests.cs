using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P34: группы контактов, email/URL, OtherContact и адресная запись.</summary>
public sealed class PersonContactRulesTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public PersonContactRulesTests() => DapperColumnMapper.Initialize();

    /// <summary>Адрес требует страну, телефон — нет; второй невалидный email и неверный URL отклонены.</summary>
    [Fact]
    public void GroupsValidateRequiredFieldsLengthsEmailAndUrl()
    {
        var address = Contact(19);
        address.CountryId = null;
        Assert.Contains(PersonContactRules.Validate(address), error => error.Contains("страну"));
        var phone = Contact(20);
        phone.CountryId = null;
        Assert.DoesNotContain(PersonContactRules.Validate(phone), error => error.Contains("страну"));
        var email = Contact(40);
        email.ContactText = "first@example.test;broken";
        Assert.Contains(PersonContactRules.Validate(email), error => error.Contains("broken"));
        email.ContactText = "first@example.test;second@example.test";
        Assert.Empty(PersonContactRules.Validate(email));
        var url = Contact(50);
        url.ContactText = "javascript:alert(1)";
        Assert.NotEmpty(PersonContactRules.Validate(url));
        var other = Contact(54);
        other.OtherContact = new string('x', 121);
        Assert.Contains(PersonContactRules.Validate(other), error => error.Contains("120"));
    }

    /// <summary>При смене группы скрытые поля исключены; 40–53 копирует ContactText, 54 сохраняет своё OtherContact.</summary>
    [Fact]
    public void SaveCommandUsesOnlyActiveGroupAndCorrectOtherContact()
    {
        var email = Contact(40);
        email.Address = "hidden";
        var save = PersonContactRules.ForSave(email);
        Assert.Equal(email.ContactText, save.OtherContact);
        Assert.Equal("", save.Address);
        Assert.Equal("", save.PhoneNumber);
        var other = PersonContactRules.ForSave(Contact(54));
        Assert.Equal("own-value", other.OtherContact);
    }

    /// <summary>Создание возвращает SCOPE_IDENTITY, передаёт OtherContact и не содержит корпоративное поле в INSERT.</summary>
    [Fact]
    public async Task CreateReturnsNewIdAndExcludesCorporative()
    {
        var persons = new ScriptedConnection(new([Script.Rows(Script.Row(("Value", 17)))]), false);
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        using var personDb = Db(persons);
        using var userDb = Db(users);
        var contact = Contact(40);
        contact.PhoneNumberCorporative = "777";
        var result = await PersonContactData.SaveAsync(personDb, userDb, "DOMAIN\\operator", 7, contact);
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        Assert.Equal(17, result.NewId);
        Assert.DoesNotContain("ТелефонКорпНомер", persons.CommandLog[0]);
        Assert.DoesNotContain("@PhoneNumberCorporative", persons.CommandLog[0]);
        Assert.Equal(contact.ContactText, persons.ParameterLog[0]["OtherContact"]);
        Assert.Equal(7, persons.ParameterLog[0]["ContextPersonId"]);
    }

    /// <summary>Конфликт исходной даты не даёт ложного успеха; удаление чужого владельца не обращается к SQL.</summary>
    [Fact]
    public async Task ConflictAndForeignOwnerAreRejected()
    {
        var persons = new ScriptedConnection(new([new ScriptEntry { AffectedRows = 0 }, new ScriptEntry { AffectedRows = 0 }]), false);
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        using var personDb = Db(persons);
        using var userDb = Db(users);
        var contact = Contact(54);
        contact.Id = 17;
        contact.ChangedAt = new DateTime(2026, 1, 1);
        var conflict = await PersonContactData.SaveAsync(personDb, userDb, "DOMAIN\\operator", 7, contact);
        Assert.Equal(PersonSaveStatus.Conflict, conflict.Status);
        var staleDelete = await PersonContactData.DeleteAsync(personDb, userDb, "DOMAIN\\operator", 7, contact);
        Assert.Equal(PersonSaveStatus.Conflict, staleDelete.Status);
        Assert.Equal(contact.ChangedAt, persons.ParameterLog[^1]["OriginalChangedAt"]);
        Assert.Contains("c.Изменено=@OriginalChangedAt", persons.CommandLog[^1]);
        var foreign = await PersonContactData.DeleteAsync(personDb, userDb, "DOMAIN\\operator", 8, contact);
        Assert.Equal(PersonSaveStatus.Denied, foreign.Status);
        Assert.Equal(2, persons.CommandLog.Count);
    }

    private static PersonContact Contact(int type) => new()
    {
        ContactTypeId = type, PersonId = 7, OwnerPersonId = 7, CountryId = 188,
        CountryPhoneCode = "7", CityPhoneCode = "495", PhoneNumber = "00123",
        ContactText = type == 50 ? "https://example.test" : "contact@example.test", OtherContact = "own-value"
    };
    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);

    /// <summary>Один недопустимый получатель отклоняет весь список.</summary>
    [Theory]
    [InlineData("bad@x..test")]
    [InlineData("bad@x,.test")]
    public void Pe054InvalidHost(string address)
    {
        var email = Contact(40);
        email.ContactText = "first@example.test;" + address;
        Assert.Contains(PersonContactRules.Validate(email), error => error.Contains(address));
    }
}
