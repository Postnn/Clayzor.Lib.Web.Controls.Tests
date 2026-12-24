using System.Data;
using System.Data.Common;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Persons;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components.Pages;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки формы P24 на подменных соединениях без реальной записи.</summary>
public sealed class NaturalPersonFormTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public NaturalPersonFormTests() => DapperColumnMapper.Initialize();

    /// <summary>Создание сохраняет назначения и связь один раз, затем возвращает ID с sectionId.</summary>
    [Fact]
    public async Task CreateUsesP28DependenciesAndReturnsNewIdOnce()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(),
            Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write(),
            LinkType(), LinkSides(), Script.Rows(), Write(), Script.Rows(Script.Row(("Id", 99)))
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Set(page, "_employerId", 7);
        Types(page).Initialize([5]);
        var accept = page.FindAll("button").Single(button => button.TextContent.Trim() == "ОК");
        await accept.ClickAsync();

        Assert.True(persons.CommittedTransactions == 1,
            $"Ошибка сохранения: {Field<string?>(page, "_error")}\n{string.Join("\n", persons.CommandLog)}");
        Assert.Equal(0, persons.RolledBackTransactions);
        var cardCall = persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave);
        var typeCall = persons.CommandLog.IndexOf(SQLQueries.SP_PersonTypeWrite);
        var responsibleCall = persons.CommandLog.IndexOf(SQLQueries.INSERT_ResponsibleEmployee);
        var linkCall = persons.CommandLog.LastIndexOf(SQLQueries.SP_PersonLinkWrite);
        Assert.True(cardCall >= 0 && cardCall < typeCall && typeCall < responsibleCall && responsibleCall < linkCall);
        Assert.Equal((byte)SaveAction.СоздатьЛицо, persons.ParameterLog[cardCall]["WhatDo"]);
        Assert.Equal(7, persons.ParameterLog[linkCall]["КодЛицаРодителя"]);
        Assert.Equal(42, persons.ParameterLog[linkCall]["КодЛицаПотомка"]);
        Assert.Equal(1, persons.ParameterLog[linkCall]["КодТипаСвязиЛиц"]);
        Assert.Equal(0, persons.ParameterLog[linkCall]["Параметр"]);
        var returned = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(returned.Arguments[^1]));
        var item = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal(42, item.GetProperty("value").GetInt32());
        Assert.Equal("Ivanova", item.GetProperty("label").GetString());
        Assert.Equal(12, item.GetProperty("sectionId").GetInt32());

        await page.FindAll("button").Single(button => button.TextContent.Trim() == "ОК").ClickAsync();
        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
    }

    /// <summary>Обычная правка использует действие 2 и не пересохраняет типы, ответственных или связи.</summary>
    [Fact]
    public async Task EditPersonDoesNotRewriteAssignments()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Person(), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows(Script.Row(("Id", 5))), Forms(),
            Script.Rows(), Access(7, 2), Saved(7)
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx?personID=7&act=0");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        Assert.Equal(7, card.КодЛица);
        Assert.Equal(SaveAction.РедактироватьЛицо, card.WhatDo);
        card.Примечание = "Новое примечание";
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "ОК").ClickAsync();

        var cardCall = persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave);
        Assert.True(cardCall >= 0,
            $"Ошибка сохранения: {Field<string?>(page, "_error")}\nUsers: {string.Join("\n", users.CommandLog)}\nPersons: {string.Join("\n", persons.CommandLog)}");
        Assert.Equal((byte)SaveAction.РедактироватьЛицо, persons.ParameterLog[cardCall]["WhatDo"]);
        Assert.Equal("Новое примечание", persons.ParameterLog[cardCall]["Примечание"]);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonTypeWrite ||
            sql == SQLQueries.INSERT_ResponsibleEmployee || sql == SQLQueries.DELETE_ResponsibleEmployee ||
            sql == SQLQueries.UPDATE_ResponsiblePersonal || sql == SQLQueries.SP_PersonLinkWrite);
        Assert.Equal(1, persons.CommittedTransactions);
        Assert.Equal("http://localhost/Dossier.aspx?id=7", ctx.Services.GetRequiredService<NavigationManager>().Uri);
    }

    /// <summary>Только отчество не запускает запись и не возвращает результат.</summary>
    [Fact]
    public async Task MiddleNameOnlyStopsBeforeSave()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country()]), false);
        var persons = new ScriptedConnection(new([Forms()]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ОтчествоРус = "Иванович";
        card.Кличка = "Тест";
        card.Пол = 'М';
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "ОК").ClickAsync();
        Assert.Contains("имя или фамилию", Field<string>(page, "_error"));
        Assert.Single(persons.CommandLog);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>Ошибка связи работодателя откатывает новую карточку и назначения без ложного возврата.</summary>
    [Fact]
    public async Task EmployerFailureRollsBackAndDoesNotReturn()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write(),
            LinkType(), LinkSides(), Script.Rows(), Script.Error(SqlExceptionFactory.Create(50000, "link failed"))
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Set(page, "_employerId", 7);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "ОК").ClickAsync();
        Assert.Contains("Не удалось сохранить", Field<string>(page, "_error"));
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Equal(0, persons.CommittedTransactions);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(SQLQueries.SP_PersonLinkWrite, persons.CommandLog[^1]);
    }

    /// <summary>Отмена видит изменения карточки, типов, ответственных и работодателя.</summary>
    [Fact]
    public async Task CardAndAssignmentsAffectModifiedState()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country()]), false);
        var persons = new ScriptedConnection(new([
            Person(), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows(Script.Row(("Id", 5))), Forms()
        ]), false);
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx?personID=7");
        WaitReady(ctx, page, users, persons);
        Assert.False(Modified(page));
        Field<IndividualCardForSave>(page, "_card").Примечание = "Изменено";
        Assert.True(Modified(page));
        Field<IndividualCardForSave>(page, "_card").Примечание = "Прежнее";
        Assert.False(Modified(page));
        Types(page).Remove(5);
        Assert.True(Modified(page));
        Types(page).Initialize([5]);
        Assert.False(Modified(page));
        Set(page, "_responsibleIds", new[] { 4 });
        Assert.True(Modified(page));
        Set(page, "_responsibleIds", Array.Empty<int>());
        Assert.False(Modified(page));
        Set(page, "_employerId", 7);
        Assert.True(Modified(page));
    }

    private static BunitContext Render(out IRenderedComponent<Natural> page, ScriptedConnection users,
        ScriptedConnection persons, string address)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(new ClayAppSettings());
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo(address);
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        var personDb = new DbManager("Server=persons", errors, () => persons);
        var userDb = new DbManager("Server=users", errors, () => users);
        ctx.Services.AddKeyedSingleton("DS_person", personDb);
        ctx.Services.AddKeyedSingleton("DS_user", userDb);
        ctx.Services.AddSingleton(personDb);
        ctx.Services.AddKeyedSingleton("project", new PersonFilterLookupDataSource(personDb, PersonFilterLookupKind.BusinessProject));
        ctx.Services.AddKeyedSingleton("country", new PersonFilterLookupDataSource(userDb, PersonFilterLookupKind.Country));
        ctx.Services.AddKeyedSingleton("incorporationForm", new PersonFilterLookupDataSource(personDb, PersonFilterLookupKind.IncorporationForm));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddScoped<PersonTypeSelectionSession>();
        ctx.Services.AddScoped<PersonSaveOperationSession>();
        ctx.Render<MudPopoverProvider>();
        page = ctx.Render<Natural>();
        return ctx;
    }

    private static void WaitReady(BunitContext ctx, IRenderedComponent<Natural> page, ScriptedConnection users,
        ScriptedConnection persons)
    {
        page.WaitForAssertion(() => Assert.False(Field<bool>(page, "_busy")));
        Assert.True(Field<bool>(page, "_ready"),
            $"Ошибка загрузки: {Field<string?>(page, "_error")}\n{ctx.Services.GetRequiredService<ClayErrorService>().ExceptionDetails}\nUsers: {string.Join("\n", users.CommandLog)}\nPersons: {string.Join("\n", persons.CommandLog)}");
    }

    private static bool Modified(IRenderedComponent<Natural> page) =>
        (bool)page.Instance.GetType().GetProperty("Modified",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;

    private static void Set(IRenderedComponent<Natural> page, string name, object? value) =>
        page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(page.Instance, value);

    private static T Field<T>(IRenderedComponent<Natural> page, string name) =>
        (T)page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(page.Instance)!;

    private static PersonTypeSelectionSession Types(IRenderedComponent<Natural> page) =>
        page.Services.GetRequiredService<PersonTypeSelectionSession>();

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Forms() => Script.Rows(Script.Row(("Id", 91), ("Name", "ИП"), ("PersonKind", 2)));
    private static ScriptEntry Country() => Script.Rows(Script.Row(("Id", 188), ("Name", "Россия")));
    private static ScriptEntry Employer() => Script.Rows(Script.Row(("PersonId", 7), ("Name", "Работа"), ("PersonType", 1)));
    private static ScriptEntry Access(int id, int level) => Script.Rows(Script.Row(("PersonId", id),
        ("AccessLevel", level), ("Verified", true)));
    private static ScriptEntry Saved(int id) => new() { Rows = [], SetReaderOutputs = ReturnId(id) };
    private static Action<DbParameterCollection> ReturnId(int id) => parameters =>
        parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id;
    private static ScriptEntry AllowedType(int id) => Script.Rows(Script.Row(("КодТипаЛица", id)));
    private static ScriptEntry AllowedEmployee(int id) => Script.Rows(Script.Row(("Value", id)));
    private static ScriptEntry LinkType() => Script.Rows(Script.Row(("Id", 1), ("ParentType", 1), ("ChildType", 2),
        ("ParentName", "Место работы"), ("ChildName", "Работник")));
    private static ScriptEntry LinkSides() => Script.Rows(Employer().Rows[0],
        Script.Row(("PersonId", 42), ("Name", "Работник"), ("PersonType", 2)));
    private static ScriptEntry Write() => new() { AffectedRows = 1 };
    private static ScriptEntry Person() => Script.Rows(Script.Row(("PersonId", 7), ("Nickname", "Иванова"),
        ("BusinessProjectId", 3), ("TerritoryId", 188), ("Inn", "001"), ("Ogrn", "002"), ("Okpo", "003"),
        ("Birthday", new DateTime(2000, 1, 2)), ("Comment", "Прежнее"), ("Verified", true), ("AccessLevel", 4),
        ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1))));
}
