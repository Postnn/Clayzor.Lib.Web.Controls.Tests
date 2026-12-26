using System.Data;
using System.Data.Common;
using System.Reflection;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.DBSelect.Persons;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки оставшихся серверных дефектов PE-016–PE-027 на изолированном транспорте.</summary>
public sealed class Issue159R2FollowupTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public Issue159R2FollowupTests() => DapperColumnMapper.Initialize();

    /// <summary>PE-016: type задаёт Check, а подтверждение отдельно разрешает повтор с теми же данными.</summary>
    [Fact]
    public void Pe016OperationTypeAndConfirmationAreIndependent()
    {
        var card = new JuridicalCardForSave
        {
            WhatDo = SaveAction.РедактироватьКарточку, КодЛица = 7, КодКарточки = 11, Кличка = "Организация"
        };
        var employee = new Employee { Id = 4 };
        Assert.False(PersonCardSavePolicy.Check(card, employee, true, null, false));
        Assert.True(PersonCardSavePolicy.Check(card, employee, true, null, true));
        var confirmation = new PersonSaveConfirmation(7, "expected", "expected", []);
        Assert.False(PersonCardSavePolicy.Check(card, employee, true, confirmation, false));
        Assert.True(PersonCardSavePolicy.Check(card, employee, true, confirmation, true));
        card.WhatDo = SaveAction.СоздатьКарточку;
        Assert.False(PersonCardSavePolicy.Check(card, employee, true, confirmation, false));
        Assert.True(PersonCardSavePolicy.Check(card, employee, true, confirmation, true));
    }

    /// <summary>PE-017: существующее ЮЛ без ответственных отклоняется до InsUpd.</summary>
    [Fact]
    public void Pe017ExistingJuridicalRequiresResponsibleEmployee()
    {
        var card = new JuridicalCardForSave
        {
            WhatDo = SaveAction.РедактироватьЛицо, КодЛица = 7, КодТерритории = 188, Кличка = "Организация"
        };
        Assert.Contains(JuridicalBankSession.Validate(card, false, 1, 0), error => error.Contains("ответственного"));
        Assert.DoesNotContain(JuridicalBankSession.Validate(card, false, 1, 1), error => error.Contains("ответственного"));
    }

    /// <summary>PE-019: первое действие 2 берёт изменённые другим окном скрытые поля и проект под блокировкой.</summary>
    [Fact]
    public async Task Pe019HistoricalAddressEditDoesNotRestoreHiddenPersonFields()
    {
        using var users = new ScriptedConnection(new(), false) { Respond = command => UserResponse(command, projectRole: true) };
        using var persons = new ScriptedConnection(new(), false) { AllowTransactions = true, Respond = PersonResponse };
        var card = new IndividualCardForSave
        {
            WhatDo = SaveAction.РедактироватьКарточку, КодЛица = 7, КодКарточки = 11,
            Кличка = "Иванова", КодБизнесПроекта = 3, Проверено = false,
            Примечание = "Старая версия", АдресЮридический = "Новый адрес",
            От = new DateTime(2020, 1, 1), До = new DateTime(2021, 1, 1)
        };
        var personDb = Db(persons);
        PersonHistoricalWriteGate.RegisterIsolated(personDb);
        var result = await PersonCompositeSaveData.SaveIsolatedAsync(personDb, Db(users), "DOMAIN\\operator",
            new PersonCompositeSaveRequest(card) { UpdatePersonFirst = true }, cancellationToken: default, allowHistoricalWrites: true);

        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        var calls = persons.CommandLog.Select((sql, index) => (sql, index))
            .Where(item => item.sql == SQLQueries.SP_PersonIndividualCardSave).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.Equal("Другое окно", persons.ParameterLog[calls[0].index]["Примечание"]);
        Assert.Equal("Старая версия", persons.ParameterLog[calls[1].index]["Примечание"]);
        Assert.Equal(4, persons.ParameterLog[calls[0].index]["КодБизнесПроекта"]);
        Assert.Equal(3, persons.ParameterLog[calls[1].index]["КодБизнесПроекта"]);
        Assert.False(persons.ParameterLog[calls[0].index].ContainsKey("АдресЮридический"));
        Assert.Equal("Новый адрес", persons.ParameterLog[calls[1].index]["АдресЮридический"]);
        Assert.Equal(false, persons.ParameterLog[calls[0].index]["Проверено"]);
    }

    /// <summary>PE-019 и PE-010: прежние публичные CLR-контракты сохранены, публичного флага исторической записи нет.</summary>
    [Fact]
    public void Pe019PreviousPublicContractsRemainAvailable()
    {
        var failures = new List<string>();
        Check(typeof(PersonCardSaveData), nameof(PersonCardSaveData.SaveAsync),
            [typeof(DbManager), typeof(DbManager), typeof(string), typeof(IndividualCardForSave),
                typeof(PersonSaveConfirmation), typeof(bool), typeof(CancellationToken)], failures);
        Check(typeof(PersonCardSaveData), nameof(PersonCardSaveData.SaveAsync),
            [typeof(DbManager), typeof(DbManager), typeof(string), typeof(JuridicalCardForSave),
                typeof(PersonSaveConfirmation), typeof(bool), typeof(CancellationToken)], failures);
        Check(typeof(PersonCompositeSaveData), nameof(PersonCompositeSaveData.SaveAsync),
            [typeof(DbManager), typeof(DbManager), typeof(string), typeof(PersonCompositeSaveRequest),
                typeof(CancellationToken)], failures);
        Check(typeof(NaturalPersonData), nameof(NaturalPersonData.DeleteAsync),
            [typeof(DbManager), typeof(DbManager), typeof(string), typeof(int), typeof(int), typeof(CancellationToken)], failures);
        Check(typeof(PersonVerificationData), nameof(PersonVerificationData.SaveAsync),
            [typeof(DbManager), typeof(DbManager), typeof(string), typeof(int), typeof(int), typeof(bool), typeof(bool),
                typeof(CancellationToken)], failures);
        Check(typeof(PersonLookupSelectionData), nameof(PersonLookupSelectionData.GetContactByIdAsync),
            [typeof(DbManager), typeof(int), typeof(IReadOnlyList<int>), typeof(int), typeof(CancellationToken)], failures);
        CheckConstructor<PersonAccessSnapshot>([typeof(int), typeof(PersonAccessLevel), typeof(bool)], failures);
        CheckConstructor<JuridicalBankSelection>([typeof(string), typeof(string), typeof(string), typeof(bool)], failures);
        CheckDeconstruct<PersonAccessSnapshot>([typeof(int).MakeByRefType(), typeof(PersonAccessLevel).MakeByRefType(),
            typeof(bool).MakeByRefType()], failures);
        CheckDeconstruct<JuridicalBankSelection>([typeof(string).MakeByRefType(), typeof(string).MakeByRefType(),
            typeof(string).MakeByRefType(), typeof(bool).MakeByRefType()], failures);
        if (SQLQueries.SELECT_PersonAccessSnapshot.Contains("@CardId", StringComparison.Ordinal))
            failures.Add("SELECT_PersonAccessSnapshot требует новый CardId");
        foreach (var type in new[] { typeof(PersonCardSaveData), typeof(PersonCompositeSaveData), typeof(NaturalPersonData) })
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (method.GetParameters().Any(parameter => parameter.Name == "allowHistoricalWrites"))
                    failures.Add($"{type.Name}.{method.Name} содержит публичный allowHistoricalWrites");
        Assert.Empty(failures);
    }

    /// <summary>PE-022: контакт связи ЮЛ 7 → ФЛ 42 перечитывается в контексте 42, чужая связь и тип 2 отклонены.</summary>
    [Fact]
    public async Task Pe022LinkedNaturalContactUsesSameOwnerTypeForReadAndWrite()
    {
        using var connection = new ScriptedConnection(new(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_PersonContact
                ? RelationalContactResponse(command)
                : Script.Rows()
        };
        var contact = await PersonContactData.ReadAsync(Db(connection), 13, 42);
        Assert.NotNull(contact);
        Assert.Equal(42, contact.OwnerPersonId);
        Assert.Equal(2, contact.OwnerPersonType);
        Assert.Equal(5, contact.PersonLinkId);
        var sql = Assert.Single(connection.CommandLog);
        Assert.Contains("КодТипаСвязиЛиц=1", sql);
        Assert.Contains("КодЛицаПотомка=@ContextPersonId", sql);
        Assert.DoesNotContain("WHEN parent.ТипЛица=1 THEN l.КодЛицаРодителя", sql);
    }

    /// <summary>PE-023: при пустом ответе справочника раздельные коды не склеиваются повторно с номером.</summary>
    [Fact]
    public async Task Pe023UnmatchedPhoneKeepsSeparateCodesAndLocalNumber()
    {
        using var connection = new ScriptedConnection(new([Script.Rows()]), false);
        var result = await PersonPhoneData.NormalizeAsync(Db(connection), new("7", "495", "0012345") { Extension = "009" });
        Assert.Equal("7", result.CountryCode);
        Assert.Equal("495", result.CityCode);
        Assert.Equal("0012345", result.Number);
        Assert.Equal("009", result.Extension);
    }

    /// <summary>PE-025: уровень 1 сверяет фактического автора строки, а не OriginalChangedBy из модели.</summary>
    [Theory]
    [InlineData(4, 4, PersonSaveStatus.Conflict)]
    [InlineData(91, 91, PersonSaveStatus.Saved)]
    public async Task Pe025UpdateAuthorizesDatabaseAuthor(int employeeId, int modelAuthor, PersonSaveStatus expected)
    {
        using var users = new ScriptedConnection(new(), false) { Respond = command => UserResponse(command, employeeId) };
        using var persons = new ScriptedConnection(new(), false)
        {
            Respond = command => new ScriptEntry
            {
                AffectedRows = command.CommandText.Contains("c.Изменил=@CurrentEmployeeId", StringComparison.Ordinal)
                    ? employeeId == 91 ? 1 : 0
                    : modelAuthor == employeeId ? 1 : 0
            }
        };
        var contact = new PersonContact
        {
            Id = 13, PersonId = 42, OwnerPersonId = 42, OwnerPersonType = 2, ContactTypeId = 54,
            OtherContact = "value", AccessLevel = 1, ChangedBy = modelAuthor, ChangedAt = new DateTime(2026, 1, 1)
        };
        var result = await PersonContactData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", 42, contact);
        Assert.Equal(expected, result.Status);
        Assert.Contains("c.Изменил=@CurrentEmployeeId", Assert.Single(persons.CommandLog));
    }

    /// <summary>PE-027: полный UPDATE с WorkplaceSnapshot принимается грамматикой SQL Server 2008 R2.</summary>
    [Fact]
    public void Pe027FullWorkplaceUpdatePassesScriptDom()
    {
        using var reader = new StringReader(SQLQueries.UPDATE_WorkplaceState);
        _ = new TSql100Parser(initialQuotedIdentifiers: true).Parse(reader, out var errors);
        Assert.Empty(errors);
        Assert.Contains("r.КодРоли IN (31,43,32)", SQLQueries.UPDATE_WorkplaceState);
        Assert.Contains("fn_КомпанииСотрудника", SQLQueries.UPDATE_WorkplaceState);
    }

    /// <summary>PE-010: internal перегрузка с флагом без регистрации gate не выполняет историческую запись.</summary>
    [Fact]
    public async Task Pe010HistoricalFlagWithoutGateIsDenied()
    {
        using var users = new ScriptedConnection(new(), false) { Respond = command => UserResponse(command) };
        using var persons = new ScriptedConnection(new(), false) { AllowTransactions = true };
        var card = new IndividualCardForSave
        {
            WhatDo = SaveAction.РедактироватьКарточку, КодЛица = 7, КодКарточки = 11,
            Кличка = "Иванова", От = new DateTime(2020, 1, 1), До = new DateTime(2021, 1, 1)
        };
        var result = await PersonCompositeSaveData.SaveIsolatedAsync(Db(persons), Db(users), "DOMAIN\\operator",
            new PersonCompositeSaveRequest(card) { UpdatePersonFirst = true }, cancellationToken: default, allowHistoricalWrites: true);
        Assert.Equal(PersonSaveStatus.Denied, result.Status);
        Assert.Empty(persons.CommandLog);
        Assert.Empty(users.CommandLog);
    }

    /// <summary>PE-028: отказ HasAccessAsync не читает историю, несовпадение ActorId отклоняется до SQL доступа.</summary>
    [Fact]
    public async Task Pe028ReplacementHistoryAuthorizationGuardsNotes()
    {
        var historyRow = Script.Row(("Id", 1), ("EmployeeId", 42), ("EmployeeName", "Замещаемый"),
            ("DeputyId", 7), ("DeputyName", "Замещающий"), ("StartDate", new DateTime(2026, 1, 1)),
            ("ReturnDate", new DateTime(2026, 1, 2)), ("Notes", "Секрет"), ("ChangedAt", new DateTime(2025, 12, 31)));
        using var deniedConnection = new ScriptedConnection(new(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
                ? Employee(4)
                : command.CommandText.Contains("CanAccess", StringComparison.Ordinal)
                    ? Script.Rows(Script.Row(("Value", 0))) : Script.Rows(historyRow)
        };
        using var deniedDb = Db(deniedConnection);
        Assert.False(await EmployeeReplacementHistory.HasAccessAsync(deniedDb, "DOMAIN\\operator", 7, 42));
        Assert.DoesNotContain(deniedConnection.CommandLog, sql => sql.Contains("CanAccess", StringComparison.Ordinal));
        Assert.Empty(await EmployeeReplacementHistory.ReadAuthorizedAsync(deniedDb, "DOMAIN\\operator", 4, 42));
        Assert.DoesNotContain(deniedConnection.CommandLog, sql => sql == SQLQueries.SELECT_EmployeeReplacementHistory);

        using var allowedConnection = new ScriptedConnection(new(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
                ? Employee(4)
                : command.CommandText.Contains("CanAccess", StringComparison.Ordinal)
                    ? Script.Rows(Script.Row(("Value", 1))) : Script.Rows(historyRow)
        };
        using var allowedDb = Db(allowedConnection);
        Assert.True(await EmployeeReplacementHistory.HasAccessAsync(allowedDb, "DOMAIN\\operator", 4, 42));
        var rows = await EmployeeReplacementHistory.ReadAuthorizedAsync(allowedDb, "DOMAIN\\operator", 4, 42);
        Assert.Equal("Секрет", Assert.Single(rows).Notes);
    }

    private static ScriptEntry RelationalContactResponse(DbCommand command)
    {
        var sql = command.CommandText;
        var acceptsChildContext = sql.Contains("КодЛицаПотомка=@ContextPersonId", StringComparison.Ordinal) &&
            !sql.Contains("WHEN parent.ТипЛица=1 THEN l.КодЛицаРодителя", StringComparison.Ordinal);
        if (!acceptsChildContext || !sql.Contains("КодТипаСвязиЛиц=1", StringComparison.Ordinal)) return Script.Rows();
        return Script.Rows(Script.Row(("Id", 13), ("PersonId", null), ("PersonLinkId", 5), ("ContactTypeId", 20),
            ("ContactText", "74950012345"), ("ContactTextRL", ""), ("CountryId", null), ("Zip", ""), ("Region", ""),
            ("CityName", ""), ("CityNameRus", ""), ("Address", ""), ("CountryPhoneCode", "7"),
            ("CityPhoneCode", "495"), ("PhoneNumber", "0012345"), ("PhoneNumberAdd", ""), ("PhoneNumberCorporative", ""),
            ("OtherContact", ""), ("Comment", ""), ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1)),
            ("OwnerPersonId", 42), ("OwnerPersonType", 2), ("AccessLevel", 2)));
    }

    private static ScriptEntry PersonResponse(DbCommand command)
    {
        if (command.CommandText == SQLQueries.SP_PersonIndividualCardSave) return Saved(7);
        if (command.CommandText.Contains("SELECT p.КодЛица AS PersonId", StringComparison.Ordinal))
            return Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", false), ("PersonType", 2),
                ("BusinessProjectId", 4), ("Nickname", "Иванова"), ("TerritoryId", 188), ("Inn", "001"),
                ("Ogrn", "002"), ("Okpo", "003"), ("Birthday", new DateTime(2000, 1, 2)),
                ("Comment", "Другое окно"), ("IsStateOrganization", false), ("Bik", ""), ("CorrespondentAccount", ""),
                ("RkcBik", ""), ("Swift", "")));
        return Script.Rows();
    }

    private static ScriptEntry UserResponse(DbCommand command, int employeeId = 4, bool projectRole = false) =>
        command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
            ? Employee(employeeId)
            : projectRole && command.CommandText == SQLQueries.SELECT_ТекущиеРолиДляСотрудника
                ? Script.Rows(Script.Row(("RoleId", 71), ("PersonId", 0)))
                : Script.Rows();

    private static void Check(Type owner, string name, Type[] signature, ICollection<string> failures)
    {
        if (owner.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, signature, null) is null)
            failures.Add($"{owner.Name}.{name}({string.Join(", ", signature.Select(type => type.Name))})");
    }

    private static void CheckConstructor<T>(Type[] signature, ICollection<string> failures)
    {
        if (typeof(T).GetConstructor(signature) is null) failures.Add($"Конструктор {typeof(T).Name}");
    }

    private static void CheckDeconstruct<T>(Type[] signature, ICollection<string> failures)
    {
        if (typeof(T).GetMethod("Deconstruct", BindingFlags.Public | BindingFlags.Instance, null, signature, null) is null)
            failures.Add($"Deconstruct {typeof(T).Name}");
    }

    private static ScriptEntry Employee(int id) => Script.Rows(Script.Row(("КодСотрудника", id),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Saved(int id) => new() { Rows = [], SetReaderOutputs = parameters =>
        parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id };
    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);
}
