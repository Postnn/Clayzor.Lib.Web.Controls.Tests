using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P30: контакты, ChangedBy и актуальность после подтверждения.</summary>
public sealed class PersonContactActualTests
{
    /// <summary>Инициализирует русские сопоставления колонок.</summary>
    public PersonContactActualTests() => DapperColumnMapper.Initialize();

    /// <summary>При одинаковом уровне 1 редактирование зависит от ChangedBy; уровень 2 использует порог.</summary>
    [Fact]
    public void ChangedByDistinguishesUsersAtSameLevel()
    {
        Assert.True(PersonAccessPolicy.CanEditContact(PersonAccessLevel.CanView, true, 4, 4));
        Assert.False(PersonAccessPolicy.CanEditContact(PersonAccessLevel.CanView, true, 5, 4));
        Assert.True(PersonAccessPolicy.CanEditContact(PersonAccessLevel.ResponsibleForPerson, true, 5, 4));
        Assert.False(PersonAccessPolicy.CanEditContact(PersonAccessLevel.ResponsibleForPerson, false, 5, 4));
        Assert.False(PersonAccessPolicy.CanEditContact(PersonAccessLevel.None, true, 4, 4));
    }

    /// <summary>Подтверждение вставляет фактического автора и UTC, не меняя сами контакты.</summary>
    [Fact]
    public async Task ConfirmUsesActualAuthorAndUtc()
    {
        var connection = new ScriptedConnection(new([Access(2), Write()]), false) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        Assert.True(await ContactActualData.ConfirmAsync(db, 7, 4));
        var index = connection.CommandLog.FindIndex(sql => sql == SQLQueries.INSERT_ContactActual);
        Assert.Equal(4, connection.ParameterLog[index]["CurrentEmployeeId"]);
        Assert.Contains("GETUTCDATE()", connection.CommandLog[index]);
        Assert.DoesNotContain(",0,", connection.CommandLog[index].Replace(" ", ""));
        Assert.Equal(1, connection.CommittedTransactions);
    }

    /// <summary>После исчезновения последнего контакта условная вставка затрагивает ноль строк.</summary>
    [Fact]
    public async Task LastContactGoneDoesNotCommit()
    {
        using var connection = new ScriptedConnection(new([Access(2), new ScriptEntry { AffectedRows = 0 }]), false)
            { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        Assert.False(await ContactActualData.ConfirmAsync(db, 7, 4));
        var sql = connection.CommandLog.Last();
        Assert.Contains("WHERE EXISTS", sql);
        Assert.Contains("dbo.vwКонтакты", sql);
        Assert.Contains("КодЛицаРодителя=@PersonId", sql);
        Assert.Contains("КодЛицаПотомка=@PersonId", sql);
        Assert.Equal(0, connection.CommittedTransactions);
        Assert.Equal(1, connection.RolledBackTransactions);
    }

    /// <summary>Ошибка вставки откатывает транзакцию и не может быть принята как успех.</summary>
    [Fact]
    public async Task InsertFailureRollsBackWithoutSuccess()
    {
        var connection = new ScriptedConnection(new([Access(2), Script.Error(SqlExceptionFactory.Create(50000, "insert"))]), false)
        { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", null, () => connection);
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => ContactActualData.ConfirmAsync(db, 7, 4));
        Assert.Equal(0, connection.CommittedTransactions);
        Assert.Equal(1, connection.RolledBackTransactions);
    }

    /// <summary>Карандаш передаёт локальному редактору код контакта и владельца, отмена сохраняет раздел.</summary>
    [Fact]
    public async Task EditContactUsesRowAndOwner()
    {
        await using var ctx = Render(out var page, out var db, out _,
            Access(2), Script.Rows(Section(13)), Script.Rows(Row(20, 13, "Контакт", 4)), Access(2), Script.Rows());
        var edit = page.WaitForElement("button[aria-label='Изменить контакт']");
        var reads = db.CommandLog.Count;
        var pending = edit.ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var url = new Uri(call.Arguments[0]!.ToString()!);
        Assert.EndsWith("/Contact.aspx", url.AbsolutePath);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("20", query["id"].ToString());
        Assert.Equal("7", query["idclient"].ToString());
        Assert.Equal("13", query["sectionId"].ToString());
        await ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>().CancelAsync(call.Arguments[1]!.ToString()!);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(reads, db.CommandLog.Count);
        Assert.Single(page.FindAll("button[aria-label='Изменить контакт']"));
    }

    /// <summary>Старая отметка без самих контактов не даёт нового подтверждения.</summary>
    [Fact]
    public async Task EmptyContactsRejectConfirmation()
    {
        await using var ctx = Render(out var page, out var db, out var dialogs,
            Access(2), Script.Rows(Section(13)), Script.Rows(), Access(2), Script.Rows(Actual(4, DateTime.UtcNow)));
        page.WaitForAssertion(() => Assert.NotNull(StateData(page).ActualContact));
        Assert.Empty(page.FindAll("[data-section-id='13']"));
        var reads = db.CommandLog.Count;
        var pending = await Start(page);
        Assert.Empty(dialogs.FindAll(".mud-dialog"));
        await pending.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(reads, db.CommandLog.Count);
    }

    /// <summary>Отмена не создаёт запись и не запускает обновление секции.</summary>
    [Fact]
    public async Task CancelDoesNotInsertOrRefresh()
    {
        await using var ctx = Render(out var page, out var connection, out var provider,
            Access(2), Script.Rows(Section(13)), Script.Rows(Row(20, 13, "Контакт", 4)), Access(2), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Актуальность проверена", page.Markup));
        var before = connection.CommandLog.Count;
        var pending = await Start(page);
        provider.WaitForElement(".mud-dialog");
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Отмена")).ClickAsync();
        await pending;
        Assert.Equal(before, connection.CommandLog.Count);
        Assert.Empty(connection.CommandLog.Where(sql => sql == SQLQueries.INSERT_ContactActual));
    }

    /// <summary>До подтверждения SQL нет; повторный вызов не открывает вторую операцию; успех даёт одну вставку и refresh.</summary>
    [Fact]
    public async Task ConfirmationIsSingleAndRefreshesCurrentSection()
    {
        await using var ctx = Render(out var page, out var connection, out var provider,
            Access(2), Script.Rows(Section(13)), Script.Rows(Row(20, 13, "Телефон 101\u001F+100", 20)), Access(2), Script.Rows(),
            Script.Rows(), Access(2), Write(),
            Access(2), Script.Rows(Section(13)), Script.Rows(Row(20, 13, "Телефон 101\u001F+100", 20)), Access(2),
            Script.Rows(Actual(4, new DateTime(2026, 12, 20, 10, 0, 0))));
        page.WaitForAssertion(() => Assert.Contains("Телефон 101", page.Markup));
        Assert.Contains("+100", page.Markup);
        var before = connection.CommandLog.Count;
        var pending = await Start(page);
        var duplicate = await Start(page);
        await duplicate;
        provider.WaitForElement(".mud-dialog");
        Assert.Equal(before, connection.CommandLog.Count);
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Подтвердить")).ClickAsync();
        await pending;
        Assert.Equal(1, connection.CommandLog.Count(sql => sql == SQLQueries.INSERT_ContactActual));
        Assert.Contains("Автор", page.Markup);
        Assert.Equal(0, page.FindAll(".mud-alert").Count);
    }

    private static async Task<Task> Start(IRenderedComponent<PersonDossierSections> page)
    {
        var method = page.Instance.GetType().GetMethod("ConfirmActualAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Task? pending = null;
        await page.InvokeAsync(() => { pending = (Task)method.Invoke(page.Instance, [StateData(page).Definition])!; });
        return pending;
    }

    /// <summary>P44. Досье отделяет подпись от фактического номера и передаёт владельца.</summary>
    [Fact]
    public async Task P44DossierCommand()
    {
        var client = new PersonContactP44Tests.Client();
        client.Ready.SetResult("+710002");
        ScriptEntry Current() => Script.Rows(Script.Row(("Id", 20), ("OwnerPersonId", 7), ("AccessLevel", 2),
            ("ContactTypeId", 20), ("ContactText", "101"), ("CountryPhoneCode", "7"),
            ("CityPhoneCode", "10"), ("PhoneNumber", "002")));
        await using var ctx = RenderWithClient(client, out var page, out _, out _,
            Access(2), Script.Rows(Section(13)), Script.Rows(Row(20, 13, "101\u001F+710002", 20)),
            Access(2), Script.Rows(), Current(), Current());
        Assert.Empty(client.Calls);
        await page.Find("button[aria-label='Позвонить']").ClickAsync();
        var result = Assert.Single(client.Calls);
        Assert.Equal(20, result.Target.ContactId);
        Assert.Equal(7, result.Target.PersonId);
        Assert.Equal("101", result.Target.Text);
        Assert.Equal("+710002", result.Address);
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, out IRenderedComponent<MudDialogProvider> provider, params ScriptEntry[] scripts) =>
        RenderWithClient(null, out page, out connection, out provider, scripts);

    private static BunitContext RenderWithClient(Kesco.App.Web.Persons.Services.IPersonContactClient? client,
        out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, out IRenderedComponent<MudDialogProvider> provider, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), true) { AllowTransactions = true };
        var scripted = connection;
        var errors = new ClayErrorService();
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_Buh", new DbManager("Server=fixture", errors,
            () => new ScriptedConnection(new(), false) { Respond = _ => Script.Rows() }));
        if (client is not null) ctx.Services.AddSingleton(client);
        provider = ctx.Render<MudDialogProvider>();
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, 1)
            .Add(component => component.CurrentUser, new Employee { Id = 4, Language = "ru" })
            .Add(component => component.ShowMainMenu, false));
        return ctx;
    }

    private static PersonDossierSectionData StateData(IRenderedComponent<PersonDossierSections> page)
    {
        var states = (System.Collections.IEnumerable)page.Instance.GetType().GetField("_states",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
        var state = states.Cast<object>().Single();
        return (PersonDossierSectionData)state.GetType().GetProperty("Data")!.GetValue(state)!;
    }

    private static ScriptEntry Access(int level) => Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", level), ("Verified", true)));
    private static Dictionary<string, object?> Section(int id) => Script.Row(("Id", id), ("PersonType", 1),
        ("ViewName", "Contacts"), ("Caption", "Контакты"), ("MinLevelChecked", 0), ("MinLevelNotChecked", 0));
    private static Dictionary<string, object?> Row(int order, int tab, string text, int changedBy) => Script.Row(
        ("Код", 20), ("Надпись", "Телефон"), ("Поле", ""), ("КодВкладки", tab), ("Порядок", order),
        ("ТекстСсылки", text), ("КодСотрудникаКтоИзменил", changedBy));
    private static Dictionary<string, object?> Actual(int author, DateTime date) => Script.Row(("PersonId", 7),
        ("ChangedBy", author), ("ChangedAt", date), ("ChangedByName", "Автор"));
    private static ScriptEntry Write() => new() { AffectedRows = 1 };

    /// <summary>Обновление с исчезновением секции аннулирует уже показанное подтверждение.</summary>
    [Fact]
    public async Task Pe047SectionGone()
    {
        await using var ctx = Render(out var page, out var db, out var dialogs,
            Access(2), Script.Rows(Section(13)), Script.Rows(Row(20, 13, "Контакт", 4)), Access(2), Script.Rows(),
            Access(2), Script.Rows(), Script.Rows(), Access(2), Write(), Access(2), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Контакт", page.Markup));
        var pending = await Start(page);
        dialogs.WaitForElement(".mud-dialog");
        await page.Find("button[aria-label='Обновить раздел']").ClickAsync();
        await dialogs.FindAll("button").Single(button => button.TextContent.Contains("Подтвердить")).ClickAsync();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(SQLQueries.INSERT_ContactActual, db.CommandLog);
        Assert.Equal(0, db.CommittedTransactions);
    }

    /// <summary>JS07. Пока INSERT не завершился, обновления нет. Повторная команда не пишет дважды.</summary>
    [Fact]
    public async Task Pe047WaitForInsert()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var ctx = Render(out var page, out var db, out var dialogs,
            Access(2), Script.Rows(Section(13)), Script.Rows(Row(20, 13, "Контакт", 4)), Access(2), Script.Rows(),
            Script.Rows(), Access(2), new ScriptEntry { AffectedRows = 1, Started = started, Release = release },
            Access(2), Script.Rows(Section(13)), Script.Rows(Row(20, 13, "Новый", 4)), Access(2),
            Script.Rows(Actual(4, new DateTime(2026, 12, 20))));
        page.WaitForAssertion(() => Assert.Contains("Контакт", page.Markup));
        var pending = page.Find("button[aria-label='Подтвердить актуальность контактов']").ClickAsync();
        dialogs.WaitForElement(".mud-dialog");
        var confirming = dialogs.FindAll("button").Single(b => b.TextContent.Contains("Подтвердить")).ClickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await (await Start(page)).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(SQLQueries.INSERT_ContactActual, db.CommandLog.Last());
            Assert.Contains("не проверялась", page.Markup);
        }
        finally { release.SetResult(); }
        await Task.WhenAll(pending, confirming).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("Новый", page.Markup);
        Assert.Contains("Автор", page.Markup);
        Assert.Single(db.CommandLog, sql => sql == SQLQueries.INSERT_ContactActual);
    }
}
