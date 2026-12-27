using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components.Pages;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P11: матрица входа и отмена устаревшей загрузки досье.</summary>
public sealed class PersonDossierP11Tests
{
    /// <summary>Инициализирует карты сущностей Persons.</summary>
    public PersonDossierP11Tests() => DapperColumnMapper.Initialize();

    /// <summary>Доступное лицо открывается по id с согласованным заголовком.</summary>
    [Fact]
    public async Task PersonIdOpensAccessiblePerson()
    {
        using var persons = Database([Snapshot(7, 2), Person(7, "Организация", 1)]);
        using var users = Database([]);
        var entry = await PersonDossierEntryData.ResolveAsync(persons, users, 7, null, true);
        Assert.Equal(PersonDossierEntryStatus.Ready, entry.Status);
        Assert.Equal(7, entry.PersonId);
        Assert.Equal("7 Организация", entry.Title);
        Assert.Null(entry.EmployeeId);
    }

    /// <summary>employeeId имеет приоритет; совпадение допускается, разные люди отклоняются.</summary>
    [Fact]
    public async Task EmployeeIdHasPriorityAndRejectsConflict()
    {
        using var persons = Database([Snapshot(7, 2), Person(7, "Физлицо", 2)]);
        using var users = Database([Employee(4, "Сотрудник", 7), EmployeeLink(4, "Сотрудник")]);
        var entry = await PersonDossierEntryData.ResolveAsync(persons, users, 7, 4, false);
        Assert.Equal(PersonDossierEntryStatus.Ready, entry.Status);
        Assert.Equal(7, entry.PersonId);
        Assert.Equal(4, entry.EmployeeId);
        Assert.False(entry.ShowMainMenu);

        using var conflictConnection = new ScriptedConnection(new([]), false);
        using var conflictPersons = new DbManager("Server=persons", null, () => conflictConnection);
        using var conflictUsers = Database([Employee(4, "Другой сотрудник", 7)]);
        var conflict = await PersonDossierEntryData.ResolveAsync(conflictPersons, conflictUsers, 8, 4, true);
        Assert.Equal(PersonDossierEntryStatus.Conflict, conflict.Status);
        Assert.DoesNotContain("Другой сотрудник", conflict.Title);
        Assert.Empty(conflictConnection.CommandLog);
    }

    /// <summary>При двух сотрудниках одного лица явно запрошенный А не заменяется Б.</summary>
    [Fact]
    public async Task ExplicitEmployeeIsNotReplacedByAnotherEmployee()
    {
        using var persons = Database([Snapshot(7, 2), Person(7, "Физлицо", 2)]);
        var usersConnection = new ScriptedConnection(new([Employee(4, "Сотрудник А", 7), EmployeeLink(4, "Сотрудник А")]), false);
        using var users = new DbManager("Server=users", null, () => usersConnection);
        var entry = await PersonDossierEntryData.ResolveAsync(persons, users, 7, 4, true);
        Assert.Equal(PersonDossierEntryStatus.Ready, entry.Status);
        Assert.Equal(4, entry.EmployeeId);
        Assert.Equal("Сотрудник А", entry.EmployeeName);
        Assert.Contains("@EmployeeId", usersConnection.CommandLog[1]);
        Assert.Equal(4, usersConnection.ParameterLog[1]["EmployeeId"]);
    }

    /// <summary>Вход только по лицу при нескольких сотрудниках не выбирает произвольного человека.</summary>
    [Fact]
    public async Task AmbiguousEmployeesAreNotShownForPersonOnlyEntry()
    {
        using var persons = Database([Snapshot(7, 2), Person(7, "Физлицо", 2)]);
        using var users = Database([Script.Rows(EmployeeLink(4, "Сотрудник А").Rows![0], EmployeeLink(5, "Сотрудник Б").Rows![0])]);
        var entry = await PersonDossierEntryData.ResolveAsync(persons, users, 7, null, true);
        Assert.Equal(PersonDossierEntryStatus.Ready, entry.Status);
        Assert.Equal(7, entry.PersonId);
        Assert.Null(entry.EmployeeId);
        Assert.Null(entry.EmployeeName);
    }

    /// <summary>Если подтверждённая связь исчезла между чтениями, досье не подменяет её другой строкой.</summary>
    [Fact]
    public async Task LostExplicitEmployeeLinkIsConflict()
    {
        using var persons = Database([Snapshot(7, 2), Person(7, "Физлицо", 2)]);
        using var users = Database([Employee(4, "Сотрудник А", 7), Script.Rows()]);
        var entry = await PersonDossierEntryData.ResolveAsync(persons, users, 7, 4, true);
        Assert.Equal(PersonDossierEntryStatus.Conflict, entry.Status);
        Assert.Null(entry.EmployeeId);
        Assert.Null(entry.EmployeeName);
    }

    /// <summary>Сотрудник без лица и неизвестный сотрудник различаются без запроса прав лица.</summary>
    [Fact]
    public async Task EmployeeWithoutPersonAndUnknownAreDistinct()
    {
        using var connection = new ScriptedConnection(new([]), false);
        using var persons = new DbManager("Server=persons", null, () => connection);
        using var users = Database([Employee(4, "Сотрудник", null)]);
        var noPerson = await PersonDossierEntryData.ResolveAsync(persons, users, null, 4, true);
        Assert.Equal(PersonDossierEntryStatus.EmployeeWithoutPerson, noPerson.Status);
        Assert.Equal("Сотрудник", noPerson.EmployeeName);

        using var unknownUsers = Database([Script.Rows()]);
        var unknown = await PersonDossierEntryData.ResolveAsync(persons, unknownUsers, null, 999, true);
        Assert.Equal(PersonDossierEntryStatus.EmployeeNotFound, unknown.Status);
        Assert.Empty(connection.CommandLog);
    }

    /// <summary>Отказ и отсутствие записи не раскрывают название и не вызывают следующий запрос.</summary>
    [Fact]
    public async Task DeniedAndMissingDoNotReadName()
    {
        using var deniedConnection = new ScriptedConnection(new([Snapshot(7, 0)]), false);
        using var deniedPersons = new DbManager("Server=persons", null, () => deniedConnection);
        using var users = Database([]);
        var denied = await PersonDossierEntryData.ResolveAsync(deniedPersons, users, 7, null, true);
        Assert.Equal(PersonDossierEntryStatus.AccessDenied, denied.Status);
        Assert.Single(deniedConnection.CommandLog);

        using var missingConnection = new ScriptedConnection(new([Script.Rows()]), false);
        using var missingPersons = new DbManager("Server=persons", null, () => missingConnection);
        var missing = await PersonDossierEntryData.ResolveAsync(missingPersons, users, 999, null, true);
        Assert.Equal(PersonDossierEntryStatus.PersonNotFound, missing.Status);
        Assert.Single(missingConnection.CommandLog);
    }

    /// <summary>Ключи и режимы разбираются без учёта регистра, посторонние параметры игнорируются.</summary>
    [Fact]
    public void RequestParsingIsStrictAndCaseInsensitive()
    {
        var request = PersonDossierRequest.Parse(new Uri(
            "http://localhost/Dossier.aspx?ID=7&EMPLOYEEID=4&personmainmenu=false&HIDEOLDVER=true&CLID=20&Unknown=1&unknown=2"));
        Assert.Equal(7, request.PersonId);
        Assert.Equal(4, request.EmployeeId);
        Assert.False(request.ShowMainMenu);
        Assert.True(request.HideOldVersion);
        Assert.Equal(20, request.Clid);
        Assert.Equal(0, PersonDossierRequest.Parse(new Uri("http://localhost/Dossier.aspx?id=1&clid=")).Clid);
        Assert.Throws<FormatException>(() => PersonDossierRequest.Parse(new Uri("http://localhost/Dossier.aspx?id=1&id=2")));
        Assert.Throws<FormatException>(() => PersonDossierRequest.Parse(new Uri("http://localhost/Dossier.aspx?id=bad")));
        Assert.Throws<FormatException>(() => PersonDossierRequest.Parse(new Uri("http://localhost/Dossier.aspx?id=1&clid=-1")));
        Assert.Throws<FormatException>(() => PersonDossierRequest.Parse(new Uri("http://localhost/Dossier.aspx?id=1&clid=bad")));
    }

    /// <summary>Смена id отменяет прежний запрос, очищает DOM и не принимает поздний ответ.</summary>
    [Fact]
    public async Task NavigationChangeDropsStalePerson()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = new ScriptEntry { Rows = Person(7, "Прежнее лицо", 1).Rows, Started = started, Release = release };
        using var personsConnection = new ScriptedConnection(new([
            Snapshot(7, 2), delayed, Snapshot(8, 2), Person(8, "Новое лицо", 1), Snapshot(8, 2), Script.Rows()
        ]), false);
        using var usersConnection = new ScriptedConnection(new([
            Script.Rows(Script.Row(("КодСотрудника", 3), ("Сотрудник", "Оператор"))), Script.Rows(), Script.Rows(),
            Script.Rows(Script.Row(("КодСотрудника", 3), ("Сотрудник", "Оператор"))), Script.Rows(), Script.Rows()
        ]), false);
        var errors = new ClayErrorService();
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => personsConnection));
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => usersConnection));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/Dossier.aspx?id=7&PersonMainMenu=false");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        var head = ctx.Render<Microsoft.AspNetCore.Components.Web.HeadOutlet>();
        var page = ctx.Render<Dossier>();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Dossier.aspx?id=8&PersonMainMenu=false"));
        head.WaitForAssertion(() => Assert.Contains("Новое лицо", head.Find("title").TextContent));
        Assert.DoesNotContain("Прежнее лицо", head.Markup);
        Assert.Empty(page.FindAll("h1, .clay-page-title"));
        Assert.DoesNotContain("Прежнее лицо", page.Markup);
        release.TrySetCanceled();
        await page.InvokeAsync(() => navigation.NavigateTo("http://localhost/Dossier.aspx?id=bad"));
        page.WaitForAssertion(() => Assert.Contains("Неверный параметр id.", page.Markup));
        Assert.DoesNotContain("Новое лицо", page.Markup);
        head.WaitForAssertion(() => Assert.DoesNotContain("Новое лицо", head.Markup));
        await ctx.DisposeAsync();
    }

    private static DbManager Database(ScriptEntry[] entries)
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>(entries), false);
        return new DbManager("Server=fixture", null, () => connection);
    }

    private static ScriptEntry Snapshot(int id, int level) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static ScriptEntry Person(int id, string name, int kind) => Script.Rows(Script.Row(("Id", id), ("Name", name), ("CardType", kind)));
    private static ScriptEntry Employee(int id, string name, int? personId) => Script.Rows(Script.Row(("Id", id), ("Name", name), ("PersonId", personId)));
    private static ScriptEntry EmployeeLink(int id, string name) => Script.Rows(Script.Row(("Id", id), ("Name", name)));
}
