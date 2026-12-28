using System.Data;
using System.Data.Common;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Persons;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components.Pages;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Компонентные проверки PE-013–PE-017 для Juridical и Requisites.</summary>
public sealed class JuridicalFormR2Tests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public JuridicalFormR2Tests() => DapperColumnMapper.Initialize();

    /// <summary>PE-016: фактический параметр Check соответствует type=0/1 до решения о совпадениях.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task Pe016RequisitesPassesOperationTypeToCheck(int type, bool expected)
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page,
            $"http://localhost/Requisites.aspx?id=11&personID=7&type={type}");
        fixture.WaitReady(page);
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Краткое название")
            .Find("input").InputAsync("ООО Версия");
        await Ok(page).ClickAsync();
        var call = fixture.Persons.CommandLog.IndexOf(SQLQueries.SP_PersonJuridicalCardSave);
        Assert.True(call >= 0, string.Join("\n", fixture.Persons.CommandLog));
        Assert.Equal(expected, fixture.Persons.ParameterLog[call]["Check"]);
    }

    /// <summary>PE-016: после Issues обе команды 1/3 сохраняют Check=type, подтверждение разрешает только повтор.</summary>
    [Theory]
    [InlineData(11, 3, 0, false)]
    [InlineData(11, 3, 1, true)]
    [InlineData(0, 1, 0, false)]
    [InlineData(0, 1, 1, true)]
    public async Task Pe016RequisitesCheckAfterIssuesFollowsOperationType(
        int cardId, int whatDo, int type, bool expectedCheck)
    {
        var fixture = new PersonsFixture { IssuesOnFirstSave = true };
        await using var ctx = fixture.RenderRequisites(out var page,
            $"http://localhost/Requisites.aspx?id={cardId}&personID=7&type={type}");
        fixture.WaitReady(page);
        {
            var name = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Краткое название");
            await name.Find("input").InputAsync("ООО Версия");
        }
        var pending = Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.Equal(1,
            fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SP_PersonJuridicalCardSave)), TimeSpan.FromSeconds(5));
        await ConfirmDuplicates(fixture);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        var calls = fixture.Persons.CommandLog.Select((sql, index) => (sql, index))
            .Where(item => item.sql == SQLQueries.SP_PersonJuridicalCardSave).Select(item => item.index).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.All(calls, index =>
        {
            Assert.Equal(expectedCheck, fixture.Persons.ParameterLog[index]["Check"]);
            Assert.Equal((byte)whatDo, fixture.Persons.ParameterLog[index]["WhatDo"]);
        });
        Assert.Equal(2, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SELECT_PersonCardAccessSnapshot));
        Assert.Equal(1, fixture.Persons.CommittedTransactions);
        Assert.Equal(1, fixture.Persons.RolledBackTransactions);
    }

    /// <summary>PE-016: отмена совпадений не создаёт вторую команду.</summary>
    [Fact]
    public async Task Pe016RequisitesCancelAfterIssuesDoesNotRunSecondCommand()
    {
        var fixture = new PersonsFixture { IssuesOnFirstSave = true };
        await using var ctx = fixture.RenderRequisites(out var page,
            "http://localhost/Requisites.aspx?id=11&personID=7&type=0");
        fixture.WaitReady(page);
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Краткое название")
            .Find("input").InputAsync("ООО Версия");
        var pending = Ok(page).ClickAsync();
        fixture.DialogProvider.WaitForAssertion(() => Assert.Contains(fixture.DialogProvider.FindAll("button"),
            button => button.TextContent.Trim() == "Вернуться к правке"), TimeSpan.FromSeconds(5));
        var cancel = fixture.DialogProvider.FindAll("button").Single(button => button.TextContent.Trim() == "Вернуться к правке");
        await fixture.DialogProvider.InvokeAsync(() => cancel.ClickAsync());
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        var call = Assert.Single(fixture.Persons.CommandLog.Select((sql, index) => (sql, index)),
            item => item.sql == SQLQueries.SP_PersonJuridicalCardSave);
        Assert.Equal(false, fixture.Persons.ParameterLog[call.index]["Check"]);
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SELECT_PersonCardAccessSnapshot));
        Assert.Equal(0, fixture.Persons.CommittedTransactions);
        Assert.Equal(1, fixture.Persons.RolledBackTransactions);
    }

    /// <summary>PE-013: локальные новые реквизиты возвращаются по Clay requestId, а не простым закрытием.</summary>
    [Fact]
    public async Task Pe013LocalRequisitesUseRequestId()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page,
            "http://localhost/Requisites.aspx?id=0&type=1&return=1&returnFormat=items" +
            "&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost");
        fixture.WaitReady(page);
        var name = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Краткое название");
        await name.Find("input").InputAsync("ООО Новое");
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        var invocation = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(invocation.Arguments[^1]));
        Assert.Equal(JsonValueKind.Array, json.RootElement.ValueKind);
        Assert.Equal(1, json.RootElement.GetArrayLength());
        Assert.Equal("ООО Новое", json.RootElement[0].GetProperty("ShortNameRus").GetString());
        Assert.DoesNotContain(SQLQueries.SP_PersonJuridicalCardSave, fixture.Persons.CommandLog);
    }

    /// <summary>PE-014: подтверждение DELETE A после перехода к B не удаляет B.</summary>
    [Fact]
    public async Task Pe014DeleteConfirmationChecksContextVersion()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page,
            "http://localhost/Requisites.aspx?id=11&personID=7&return=1&returnFormat=items" +
            "&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost");
        fixture.WaitReady(page);
        var pending = Delete(page).ClickAsync();
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(
            "http://localhost/Requisites.aspx?id=22&personID=8&return=1&returnFormat=items" +
            "&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost");
        page.Render();
        fixture.WaitReady(page);
        await ConfirmDelete(fixture);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.DELETE_JuridicalCard);
    }

    /// <summary>PE-014: повтор после потери ACK вызывает только доставку, не второй DELETE.</summary>
    [Fact]
    public async Task Pe014RequisitesSavedDeleteOnlyRedelivers()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page,
            "http://localhost/Requisites.aspx?id=11&personID=7&return=1&returnFormat=items" +
            "&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost", deliveryResult: false);
        fixture.WaitReady(page);
        var first = Delete(page).ClickAsync();
        await ConfirmDelete(fixture);
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.DELETE_JuridicalCard));
        var second = page.FindAll("button").Single(x => x.TextContent.Trim() == "Повторить возврат").ClickAsync();
        if (fixture.DialogProvider.FindComponents<ConfirmDialog>().Count > 0) await ConfirmDelete(fixture);
        await second.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.DELETE_JuridicalCard));
        Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"].Count);
    }

    /// <summary>PE-014: получение пользователя A после подтверждения не запускает DELETE реквизитов B.</summary>
    [Fact]
    public async Task Pe014RequisitesDeleteUserWaitCannotContinueOnAnotherCard()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page, RequisitesAddress(11, 7, RequestA));
        fixture.WaitReady(page);
        var pending = Delete(page).ClickAsync();
        fixture.DelayUser = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await ConfirmDelete(fixture);
        await fixture.DelayUserStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await SwitchRequisitesToB(ctx, fixture, page);
        fixture.DelayUser.SetResult();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.DELETE_JuridicalCard);
        Assert.DoesNotContain(fixture.PersonsB.CommandLog, sql => sql == SQLQueries.DELETE_JuridicalCard);
        AssertCurrentRequisitesB(ctx, page);
    }

    /// <summary>PE-014: уже отправленный DELETE A реквизитов не доставляет сохранённый результат в B.</summary>
    [Fact]
    public async Task Pe014RequisitesInflightDeleteDoesNotReturnOrBlockAnotherCard()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page, RequisitesAddress(11, 7, RequestA));
        fixture.WaitReady(page);
        var pending = Delete(page).ClickAsync();
        fixture.DelayDelete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await ConfirmDelete(fixture);
        await fixture.DelayDeleteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await SwitchRequisitesToB(ctx, fixture, page);
        fixture.DelayDelete.SetResult();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        var index = Assert.Single(fixture.Persons.CommandLog.Select((sql, index) => (sql, index)),
            item => item.sql == SQLQueries.DELETE_JuridicalCard);
        Assert.Equal(11, fixture.Persons.ParameterLog[index.index]["CardId"]);
        Assert.Equal(7, fixture.Persons.ParameterLog[index.index]["PersonId"]);
        Assert.DoesNotContain(fixture.PersonsB.CommandLog, sql => sql == SQLQueries.DELETE_JuridicalCard);
        AssertCurrentRequisitesB(ctx, page);
    }

    private const string RequestA = "0123456789abcdef0123456789abcdef";
    private const string RequestB = "fedcba9876543210fedcba9876543210";

    private static string RequisitesAddress(int id, int personId, string requestId) =>
        $"http://localhost/Requisites.aspx?id={id}&personID={personId}&return=1&returnFormat=items" +
        $"&requestId={requestId}&returnOrigin=http://localhost";

    private static async Task SwitchRequisitesToB(BunitContext ctx, PersonsFixture fixture, IRenderedComponent<Requisites> page)
    {
        var errors = ctx.Services.GetRequiredService<ClayErrorService>();
        var persons = new DbManager("Server=persons-b", errors, () => fixture.PersonsB);
        var users = new DbManager("Server=users-b", errors, () => fixture.UsersB);
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(RequisitesAddress(22, 8, RequestB));
        SetMember(page, "Persons", persons);
        SetMember(page, "Users", users);
        SetMember(page, "FormData", new PersonFilterLookupDataSource(persons, PersonFilterLookupKind.IncorporationForm));
        page.Render();
        fixture.WaitReady(page);
        await Task.CompletedTask;
    }

    private static void SetMember(IRenderedComponent<Requisites> page, string name, object value) =>
        page.Instance.GetType().GetProperty(name, System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(page.Instance, value);

    private static void AssertCurrentRequisitesB(BunitContext ctx, IRenderedComponent<Requisites> page)
    {
        Assert.Equal(22, Field<JuridicalCardForSave, Requisites>(page, "_card").КодКарточки);
        Assert.Equal(8, Field<JuridicalCardForSave, Requisites>(page, "_card").КодЛица);
        Assert.False(Field<bool, Requisites>(page, "_saveUncertain"));
        Assert.Null(Field<object?, Requisites>(page, "_savedValue"));
        Assert.False(Field<bool, Requisites>(page, "_busy"));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
    }

    /// <summary>PE-015: в настоящей паре Juridical/Requisites отмена восстанавливает исходный черновик без SQL.</summary>
    [Fact]
    public async Task Pe015ParentRestoresEmbeddedDraftOnCancel()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx");
        fixture.WaitReady(page);
        var nested = page.FindComponent<Requisites>();
        var name = nested.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Краткое название");
        await name.Find("input").InputAsync("ООО Черновик");
        await nested.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync();
        nested = page.FindComponent<Requisites>();
        name = nested.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Краткое название");
        Assert.Equal("", name.Instance.Value ?? "");
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.SP_PersonJuridicalCardSave);
    }

    /// <summary>PE-017: смена ответственных после Issues не порождает второй InsUpd с новым набором.</summary>
    [Fact]
    public async Task Pe017LateResponsibleChangeStopsRepeatedSave()
    {
        var fixture = new PersonsFixture { DelayFirstSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx");
        fixture.WaitReady(page);
        var nickname = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Псевдоним");
        await nickname.Find("input").InputAsync("Организация");
        var nestedName = page.FindComponent<Requisites>().FindComponents<ClayTextBox>()
            .Single(component => component.Instance.Options?.Label == "Краткое название");
        await nestedName.Find("input").InputAsync("ООО Организация");
        await page.FindComponent<Requisites>().FindAll("button")
            .Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        ctx.Services.GetRequiredService<PersonTypeSelectionSession>().Initialize([5]);
        var save = Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.True(fixture.FirstSaveStarted.Task.IsCompleted,
            $"Ошибка: {Field<string?, Juridical>(page, "_error")}\n{string.Join("\n", fixture.Persons.CommandLog)}"),
            TimeSpan.FromSeconds(5));
        page.Instance.GetType().GetField("_responsibleIds", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(page.Instance, Array.Empty<int>());
        fixture.DelayFirstSave.SetResult();
        await ConfirmDuplicates(fixture);
        page.WaitForAssertion(() => Assert.False(ctx.Services.GetRequiredService<PersonSaveOperationSession>().Running,
            string.Join("\n", fixture.Persons.CommandLog) + "\n" + fixture.DialogProvider.Markup),
            TimeSpan.FromSeconds(5));
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SP_PersonJuridicalCardSave));
    }

    /// <summary>PE-014: отложенная очистка банка A не переносится в команду B.</summary>
    [Fact]
    public async Task Pe014BankResetIsBoundToCurrentPerson()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?idClient=7");
        fixture.WaitReady(page);
        var checkbox = page.FindComponents<ClayCheckbox>().Single(component => component.Instance.Label == "Банк");
        var pending = checkbox.InvokeAsync(() => checkbox.Instance.StateChanged.InvokeAsync(false));
        fixture.DialogProvider.WaitForAssertion(() => Assert.Contains(fixture.DialogProvider.FindAll("button"),
            button => button.TextContent.Trim() == "Очистить"), TimeSpan.FromSeconds(5));
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://localhost/Juridical.aspx?idClient=8");
        page.Render();
        fixture.WaitReady(page);
        var dialog = fixture.DialogProvider.FindComponent<ConfirmDialog>();
        await dialog.InvokeAsync(() => dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Очистить").ClickAsync());
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        var bank = Field<JuridicalBankSession, Juridical>(page, "_bank");
        var save = bank.ForSave(Card(page));
        Assert.True(Field<bool, Juridical>(page, "_bankMode"));
        Assert.Equal("B-044525001", save.БИК);
    }

    private static async Task ConfirmDelete(PersonsFixture fixture)
    {
        var dialog = fixture.DialogProvider.WaitForComponent<ConfirmDialog>();
        await dialog.InvokeAsync(() => dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync());
    }

    private static async Task ConfirmDuplicates(PersonsFixture fixture)
    {
        fixture.DialogProvider.WaitForAssertion(() =>
            Assert.Contains(fixture.DialogProvider.FindAll("button"), button => button.TextContent.Trim() == "Подтвердить текущий набор"));
        var confirm = fixture.DialogProvider.FindAll("button").Single(button => button.TextContent.Trim() == "Подтвердить текущий набор");
        Assert.False(confirm.HasAttribute("disabled"), fixture.DialogProvider.Markup);
        await fixture.DialogProvider.InvokeAsync(() => confirm.ClickAsync());
    }

    private static IElement Ok<T>(IRenderedComponent<T> page) where T : IComponent =>
        page.FindAll("button").FirstOrDefault(button => button.TextContent.Trim() == "OK")
        ?? throw new InvalidOperationException(page.Markup);
    private static IElement Delete<T>(IRenderedComponent<T> page) where T : IComponent =>
        page.FindAll("button").FirstOrDefault(button => button.TextContent.Trim() == "Удалить")
        ?? throw new InvalidOperationException(page.Markup);
    private static JuridicalCardForSave Card(IRenderedComponent<Juridical> page) => Field<JuridicalCardForSave, Juridical>(page, "_card");
    private static TField Field<TField, TComponent>(IRenderedComponent<TComponent> component, string name) where TComponent : IComponent =>
        (TField)component.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(component.Instance)!;

    private sealed class PersonsFixture
    {
        internal int? Territory { get; init; } = 188;
        internal ScriptedConnection Users { get; }
        internal ScriptedConnection UsersB { get; }
        internal ScriptedConnection Persons { get; }
        internal ScriptedConnection PersonsB { get; }
        internal TaskCompletionSource? InitialRead;
        internal readonly TaskCompletionSource InitialStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? DelayFirstSave { get; init; }
        internal TaskCompletionSource? DelayUser { get; set; }
        internal readonly TaskCompletionSource DelayUserStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? DelayDelete { get; set; }
        internal readonly TaskCompletionSource DelayDeleteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool IssuesOnFirstSave { get; init; }
        internal readonly TaskCompletionSource FirstSaveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal IRenderedComponent<MudDialogProvider> DialogProvider { get; private set; } = null!;
        private int _saveCalls;
        private bool _userDelayed;
        private bool _deleteDelayed;

        internal PersonsFixture()
        {
            Users = new ScriptedConnection(new(), false) { Respond = UserResponse };
            UsersB = new ScriptedConnection(new(), false) { Respond = UserResponse };
            Persons = new ScriptedConnection(new(), false) { AllowTransactions = true, Respond = PersonResponse };
            PersonsB = new ScriptedConnection(new(), false) { AllowTransactions = true, Respond = PersonResponse };
        }

        internal BunitContext RenderRequisites(out IRenderedComponent<Requisites> page, string address, bool deliveryResult = true)
        {
            var ctx = CreateContext(address, deliveryResult, out var personDb, out var userDb);
            ctx.Services.AddKeyedSingleton("incorporationForm", new PersonFilterLookupDataSource(personDb, PersonFilterLookupKind.IncorporationForm));
            ctx.Services.AddScoped<PersonSaveOperationSession>();
            DialogProvider = ctx.Render<MudDialogProvider>();
            page = ctx.Render<Requisites>();
            return ctx;
        }

        internal BunitContext RenderJuridical(out IRenderedComponent<Juridical> page, string address)
        {
            var ctx = CreateContext(address, true, out var personDb, out var userDb);
            ctx.Services.AddKeyedSingleton("incorporationForm", new PersonFilterLookupDataSource(personDb, PersonFilterLookupKind.IncorporationForm));
            ctx.Services.AddKeyedSingleton("project", new PersonFilterLookupDataSource(personDb, PersonFilterLookupKind.BusinessProject));
            ctx.Services.AddKeyedSingleton("country", new PersonFilterLookupDataSource(userDb, PersonFilterLookupKind.Country));
            ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
            ctx.Services.AddScoped<PersonTypeSelectionSession>();
            ctx.Services.AddScoped<PersonSaveOperationSession>();
            DialogProvider = ctx.Render<MudDialogProvider>();
            page = ctx.Render<Juridical>();
            return ctx;
        }

        private BunitContext CreateContext(string address, bool deliveryResult, out DbManager personDb, out DbManager userDb)
        {
            var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(deliveryResult);
            ctx.Services.AddMudServices();
            ctx.Services.AddMudExtensions();
            ctx.Services.AddSingleton(new ClayAppSettings());
            var errors = new ClayErrorService();
            ctx.Services.AddSingleton(errors);
            ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
            ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["URI_bproject_search"] = "http://localhost/BProjects/Search", ["URI_user_search"] = "http://localhost/Users/Search", ["URI_theme_search"] = "http://localhost/Themes/Search", ["URI_bank_search"] = "http://localhost/Banks" }).Build());
            ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
            ctx.Services.AddScoped<ClayFormWindowService>();
            var navigation = new FakeNavigationManager();
            navigation.NavigateTo(address);
            ctx.Services.AddSingleton<NavigationManager>(navigation);
            personDb = new DbManager("Server=persons", errors, () => Persons);
            userDb = new DbManager("Server=users", errors, () => Users);
            ctx.Services.AddKeyedSingleton("DS_person", personDb);
            ctx.Services.AddSingleton(personDb);
            ctx.Services.AddKeyedSingleton("DS_user", userDb);
            return ctx;
        }

        internal void WaitReady<T>(IRenderedComponent<T> page) where T : IComponent
        {
            page.WaitForAssertion(() => Assert.True(!Field<bool, T>(page, "_busy") && Field<bool, T>(page, "_ready"),
                $"Ошибка: {Field<string?, T>(page, "_error")}\n{string.Join("\n", Persons.CommandLog)}"), TimeSpan.FromSeconds(10));
            page.Render();
        }

        private ScriptEntry UserResponse(DbCommand command)
        {
            if (command.CommandText == SQLQueries.SELECT_ТекущиеРолиДляСотрудника)
            {
                if (FailNextRolesRead || FailRolesAfterSave && _saveCalls > 0)
                {
                    FailNextRolesRead = false;
                    FailRolesAfterSave = false;
                    return Script.Error(SqlExceptionFactory.Create(-2, "timeout"));
                }
                if (AssignmentRole > 0)
                    return Script.Rows(Script.Row(("RoleId", AssignmentRole), ("PersonId", 7)));
            }
            if (command.CommandText != SQLQueries.SELECT_ТекущийСотрудникПоPrincipal) return Script.Rows();
            var row = Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"),
                ("Employee", "Operator"), ("КодЛицаЗаказчика", 1));
            if (DelayUser is { } delay && !_userDelayed)
            {
                _userDelayed = true;
                return new ScriptEntry { Rows = [row], Started = DelayUserStarted, Release = delay, IgnoreCancellation = true };
            }
            return Script.Rows(row);
        }

        internal string CurrentBik = "A-044525001";
        internal string CurrentSwift = "";
        internal string CurrentAccount = "";
        internal string CurrentRkc = "";
        internal int AssignmentRole;
        internal bool FailNextRolesRead;
        internal bool FailRolesAfterSave;
        internal bool FailNextRead;
        internal bool DenyRead;
        internal bool FailAfterSave;
        private ScriptEntry PersonResponse(DbCommand command)
        {
            if (FailNextRead)
            {
                FailNextRead = false;
                return Script.Error(SqlExceptionFactory.Create(-2, "timeout"));
            }
            if (command.CommandText == SQLQueries.SELECT_AvailablePersonTypes)
                return PersonTypeSelectionTests.TypedRows(Enumerable.Range(1, 2).Select(i =>
                    Script.Row(("Id", i), ("CatalogId", i), ("ThemeId", 7),
                        ("CatalogName", $"Каталог {i}"), ("ThemeName", "Тема"))).ToArray());
            if (command.CommandText == SQLQueries.SELECT_JuridicalCard)
            {
                if (DenyRead) return Script.Rows();
                if (FailAfterSave && _saveCalls > 0)
                {
                    FailAfterSave = false;
                    return Script.Error(SqlExceptionFactory.Create(-2, "timeout"));
                }
                var id = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "CardId").Value);
                if (InitialRead is not null)
                    return new ScriptEntry { Started = InitialStarted, Release = InitialRead, Rows = [] };
                return Script.Rows(Script.Row(("CardId", id), ("PersonId", id == 11 ? 7 : 8),
                    ("StorageFrom", new DateTime(2020, 1, 1)), ("StorageTo", new DateTime(2021, 1, 1)),
                    ("IncorporationFormId", 11), ("Kpp", "001234567"), ("ShortNameRus", "ООО Карточка"), ("FullName", "Полное название"), ("CardCount", 2)));
            }
            if (command.CommandText == SQLQueries.SELECT_JuridicalPerson)
            {
                var id = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
                return Script.Rows(Script.Row(("PersonId", id), ("Nickname", $"Организация {id}"), ("BusinessProjectId", null),
                    ("TerritoryId", Territory), ("IsStateOrganization", false), ("Bik", id == 7 ? CurrentBik : "B-044525001"),
                    ("Inn", "001"), ("Ogrn", "002"), ("Okpo", "003"), ("CorrespondentAccount", CurrentAccount),
                    ("RkcBik", CurrentRkc), ("Swift", CurrentSwift), ("Comment", ""), ("Verified", false), ("AccessLevel", 2),
                    ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1))));
            }
            if (command.CommandText == SQLQueries.SELECT_NaturalResponsibleIds) return Script.Rows(Script.Row(("Value", 4)));
            if (command.CommandText == SQLQueries.SELECT_NaturalTypeIds) return Script.Rows(Script.Row(("Value", 5)));
            if (command.CommandText == SQLQueries.SELECT_PersonFilterIncorporationForms)
                return Script.Rows(Script.Row(("Id", 11), ("Name", "ООО"), ("PersonKind", 1)));
            if (command.CommandText.Contains("SELECT p.КодЛица AS PersonId", StringComparison.Ordinal))
                return Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 4), ("Verified", false),
                    ("PersonType", 1), ("BusinessProjectId", null), ("Bik", CurrentBik),
                    ("Swift", CurrentSwift), ("CorrespondentAccount", CurrentAccount), ("RkcBik", CurrentRkc)));
            if (command.CommandText.Contains("Инвентаризация.dbo.Сотрудники e") && command.CommandText.Contains("КодСотрудника IN"))
                return Script.Rows(Script.Row(("Id", 4)));
            if (command.CommandText == SQLQueries.INSERT_ResponsibleEmployee) return new ScriptEntry { AffectedRows = 1 };
            if (command.CommandText.StartsWith("SELECT DISTINCT p.КодТипаЛица", StringComparison.Ordinal)) return Script.Rows(Script.Row(("КодТипаЛица", 5)));
            if (command.CommandText == SQLQueries.SP_PersonJuridicalCardSave)
            {
                _saveCalls++;
                if (_saveCalls == 1 && IssuesOnFirstSave)
                    return new ScriptEntry { Rows = [Issue()], SetReaderOutputs = Saved(0).SetReaderOutputs };
                if (_saveCalls == 1 && DelayFirstSave is { } delay)
                    return new ScriptEntry { Rows = [Issue()], SetReaderOutputs = Saved(0).SetReaderOutputs,
                        Started = FirstSaveStarted, Release = delay, IgnoreCancellation = true };
                return Saved(7);
            }
            if (command.CommandText == SQLQueries.DELETE_JuridicalCard && DelayDelete is { } deleteDelay && !_deleteDelayed)
            {
                _deleteDelayed = true;
                return new ScriptEntry { AffectedRows = 1, Started = DelayDeleteStarted, Release = deleteDelay, IgnoreCancellation = true };
            }
            if (command.CommandText == SQLQueries.DELETE_JuridicalCard || command.CommandText == SQLQueries.SP_PersonTypeWrite)
                return new ScriptEntry { AffectedRows = 1 };
            return Script.Rows();
        }

        private static Dictionary<string, object?> Issue() => Script.Row(("R", 1), ("КодЛица", 9),
            ("Кличка", "Похожее"), ("Поле", "ИНН"), ("Значение", "001"), ("Доступ", true));
        private static ScriptEntry Saved(int id) => new() { Rows = [], SetReaderOutputs = parameters =>
            parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id };
    }

    /// <summary>Ошибка загрузки реквизитов видна без дополнительного события.</summary>
    [Fact]
    public async Task Pe038InitialRequisitesFailure()
    {
        var fixture = new PersonsFixture { InitialRead = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var ctx = fixture.RenderRequisites(out var page, RequisitesAddress(11, 7, RequestA));
        await fixture.InitialStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.InitialRead.SetResult();
        page.WaitForAssertion(() => Assert.Contains("не найдены", page.Markup), TimeSpan.FromSeconds(3));
    }

    /// <summary>Карточка ЮЛ становится доступной после отложенной идентификации.</summary>
    [Fact]
    public async Task Pe038InitialJuridical()
    {
        var fixture = new PersonsFixture { DelayUser = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?idClient=7");
        await fixture.DelayUserStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.DelayUser.SetResult();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("input")), TimeSpan.FromSeconds(3));
    }

    /// <summary>Неполный ответ не снимает ответственных с нового ЮЛ.</summary>
    [Fact]
    public async Task Pe043DuplicateSelection()
    {
        var fixture = new PersonsFixture { AssignmentRole = 12 };
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx");
        fixture.WaitReady(page);
        var method = page.Instance.GetType().GetMethod("OpenResponsibleAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var pending = page.InvokeAsync(() => (Task)method.Invoke(page.Instance, null)!);
        page.WaitForAssertion(() => Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        var call = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
        var key = call.Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var value = System.Text.Json.JsonDocument.Parse("[{\"value\":8,\"label\":\"А\"},{\"value\":8,\"label\":\"Б\"}]").RootElement.Clone();
        var decision = await service.ApplyAsync(key, 1, value);
        await service.CancelAsync(key);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Rejected", decision);
        Assert.Equal([4], Field<int[], Juridical>(page, "_responsibleIds"));
    }

    /// <summary>Уточнение двух каталогов из реальной команды создания. При 0+2 подтверждение недоступно.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe039Clarify(bool unavailable)
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx");
        fixture.WaitReady(page);
        var pending = page.Find("button[aria-label='Добавить типы лиц']").ClickAsync();
        var key = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]).Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var json = unavailable ? "[{\"value\":7,\"label\":\"А\"},{\"value\":8,\"label\":\"Б\"}]" :
            "[{\"value\":7,\"label\":\"А\"}]";
        var apply = service.ApplyAsync(key, 1, System.Text.Json.JsonDocument.Parse(json).RootElement.Clone());
        var dialogs = fixture.DialogProvider;
        dialogs.WaitForElement(".clay-checkbox");
        await dialogs.FindAll(".clay-checkbox")[1].ClickAsync();
        var ok = dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "OK");
        Assert.Equal(unavailable, ok.HasAttribute("disabled"));
        if (unavailable)
            await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync();
        else await ok.ClickAsync();
        Assert.Equal(unavailable ? "Rejected" : "Accepted", await apply.WaitAsync(TimeSpan.FromSeconds(5)));
        if (unavailable) await service.CancelAsync(key);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        var selected = ctx.Services.GetRequiredService<PersonTypeSelectionSession>().SelectedIds;
        if (unavailable) Assert.Empty(selected);
        else Assert.Equal(2, Assert.Single(selected));
    }

    /// <summary>Requisites применяет переданный период только к новой версии.</summary>
    [Fact]
    public async Task Pe045RequisitesDates()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page,
            "http://localhost/Requisites.aspx?personID=7&type=1&from=2024-02-29&to=2024-02-29");
        fixture.WaitReady(page);
        var card = Field<JuridicalCardForSave, Requisites>(page, "_card");
        Assert.Equal(new DateTime(2024, 2, 29), card.От);
        Assert.Equal(card.От, card.До);
        Assert.Equal(new DateTime(2024, 3, 1), JuridicalPersonRules.ForSave(card, true).До);
    }

    /// <summary>При одной версии предикат удаления не находит строку и возвращает конфликт.</summary>
    [Fact]
    public async Task Pe007LastVersion()
    {
        using var persons = new ScriptedConnection(new([new ScriptEntry { AffectedRows = 0 }]), false);
        using var users = new ScriptedConnection(new([Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"),
            ("Employee", "Operator"), ("КодЛицаЗаказчика", 1))), Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", null, () => persons);
        using var actor = new DbManager("Server=fixture", null, () => users);
        var result = await JuridicalPersonData.DeleteAsync(db, actor, "DOMAIN\\operator", 11, 7);
        Assert.Equal(PersonSaveStatus.Conflict, result.Status);
        var sql = Assert.Single(persons.CommandLog);
        Assert.Contains("WITH (UPDLOCK,HOLDLOCK)", sql);
        Assert.Contains("КодЛица=@PersonId)>1", sql);
    }

    /// <summary>Создание ЮЛ через вложенные реквизиты возвращает постоянный ID и подпись в исходную секцию.</summary>
    [Fact]
    public async Task Pe008CreateCompany()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page,
            $"http://localhost/Juridical.aspx?return=1&returnFormat=items&requestId={RequestA}&sectionId=9&returnOrigin=http://localhost");
        fixture.WaitReady(page);
        var nickname = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options?.Label == "Псевдоним");
        await nickname.Find("input").InputAsync("Организация");
        var nested = page.FindComponent<Requisites>();
        await nested.FindComponents<ClayTextBox>().Single(x => x.Instance.Options?.Label == "Краткое название")
            .Find("input").InputAsync("ООО Организация");
        await nested.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        ctx.Services.GetRequiredService<PersonTypeSelectionSession>().Initialize([5]);
        await Ok(page).ClickAsync();
        Assert.True(fixture.Persons.CommittedTransactions == 1, Field<string? , Juridical>(page, "_error") +
            string.Join(" / ", fixture.Persons.CommandLog.Select(sql => sql[..Math.Min(45, sql.Length)])));
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(RequestA, call.Arguments[0]);
        var value = System.Text.Json.JsonSerializer.SerializeToElement(call.Arguments[^1])[0];
        Assert.Equal(7, value.GetProperty("value").GetInt32());
        Assert.Equal(9, value.GetProperty("sectionId").GetInt32());
        Assert.Equal("Организация", value.GetProperty("label").GetString());
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.SP_PersonJuridicalCardSave);
    }

    /// <summary>Запоздалый проект после записи юридического лица не принимается.</summary>
    [Fact]
    public async Task CancelProjectAfterInputJuridical()
    {
        var fixture=new PersonsFixture { AssignmentRole=71 };
        await using var ctx=fixture.RenderJuridical(out var page,"http://localhost/Juridical.aspx");
        fixture.WaitReady(page);
        var card=Card(page);
        var select=page.FindComponents<ClaySelect<PersonFilterLookup,int?>>().Single(x=>x.Instance.Options?.Label=="Бизнес-проект");
        await ProjectWindow.CancelAndClear(ctx,select,()=>card.КодБизнесПроекта);
    }

    /// <summary>Старое окно не изменяет записанную модель.</summary>
    [Fact]
    public async Task StaleProjectAfterJuridicalSave()
    {
        var fixture = new PersonsFixture { AssignmentRole=71 };
        await using var ctx = fixture.RenderJuridical(out var page,
            $"http://localhost/Juridical.aspx?return=1&returnFormat=items&requestId={RequestA}&sectionId=9&returnOrigin=http://localhost");
        fixture.WaitReady(page);
        var select=page.FindComponents<ClaySelect<PersonFilterLookup,int?>>().Single(x=>x.Instance.Options?.Label=="Бизнес-проект");
        var pending=ProjectWindow.Open(select);
        page.WaitForAssertion(()=>Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(false);
        var nickname = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options?.Label == "Псевдоним");
        await nickname.Find("input").InputAsync("Организация");
        var nested = page.FindComponent<Requisites>();
        await nested.FindComponents<ClayTextBox>().Single(x => x.Instance.Options?.Label == "Краткое название")
            .Find("input").InputAsync("ООО Организация");
        await nested.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        ctx.Services.GetRequiredService<PersonTypeSelectionSession>().Initialize([5]);
        await Ok(page).ClickAsync();
        Assert.True(fixture.Persons.CommittedTransactions == 1, Field<string? , Juridical>(page, "_error") +
            string.Join(" / ", fixture.Persons.CommandLog.Select(sql => sql[..Math.Min(45, sql.Length)])));
        await ProjectWindow.Reject(ctx,pending);
        Assert.Null(Card(page).КодБизнесПроекта);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        await page.FindAll("button").Single(button=>button.TextContent.Trim()=="Повторить возврат").ClickAsync();
        Assert.Equal(2,ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"].Count);
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.SP_PersonJuridicalCardSave);
    }

    /// <summary>Отключённый режим скрывает банковский ввод, повторное включение сохраняет его.</summary>
    [Fact]
    public async Task Pe046BankFields()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?idClient=7");
        fixture.WaitReady(page);
        var box = page.FindComponents<ClayCheckbox>().Single(x => x.Instance.Label == "Банк");
        var pending = box.Find("div").ClickAsync();
        var dialog = fixture.DialogProvider.WaitForComponent<ConfirmDialog>();
        await dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Очистить").ClickAsync();
        await pending;
        var labels = new[] { "БИК", "SWIFT", "Корреспондентский счёт", "БИК РКЦ" };
        Assert.DoesNotContain(page.FindComponents<ClayTextBox>(), x => labels.Contains(x.Instance.Options.Label));
        var bank = Field<JuridicalBankSession, Juridical>(page, "_bank");
        Assert.Equal("", bank.ForSave(Card(page)).БИК);
        await page.FindComponents<ClayCheckbox>().Single(x => x.Instance.Label == "Банк").Find("div").ClickAsync();
        Assert.Equal(4, page.FindComponents<ClayTextBox>().Count(x => labels.Contains(x.Instance.Options.Label)));
        Assert.Equal("A-044525001", bank.ForSave(Card(page)).БИК);
    }

    /// <summary>После локального сохранения либо отмены фокус возвращается кнопке реквизитов.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe030ReturnFocus(bool accept)
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx");
        fixture.WaitReady(page);
        var button = page.Find("button[aria-label='Перейти к реквизитам']");
        await button.ClickAsync();
        var nested = page.FindComponent<Requisites>();
        var title = nested.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Краткое название");
        await title.Find("input").InputAsync("ООО Тест");
        var before = ctx.JSInterop.Invocations.Count(x => x.Identifier.EndsWith(".focus", StringComparison.OrdinalIgnoreCase));
        await nested.FindAll("button").Single(x => x.TextContent.Trim() == (accept ? "OK" : "Отмена")).ClickAsync();
        page.WaitForAssertion(() => Assert.True(ctx.JSInterop.Invocations.Count(x =>
            x.Identifier.EndsWith(".focus", StringComparison.OrdinalIgnoreCase)) > before));
        Assert.DoesNotContain(SQLQueries.SP_PersonJuridicalCardSave, fixture.Persons.CommandLog);
        Assert.Equal(accept, Card(page).КраткоеНазваниеРус == "ООО Тест");
    }

    /// <summary>Ручной БИК имеет приоритет над ответом старого поиска.</summary>
    [Fact]
    public async Task Pe046BankLate()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?idClient=7");
        fixture.WaitReady(page);
        var pending = page.Find("button[aria-label='Выбрать банк']").ClickAsync();
        var key = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]).Arguments[1]!.ToString()!;
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "БИК").Find("input").InputAsync("00123");
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var value = System.Text.Json.JsonDocument.Parse("[{\"bik\":\"00999\",\"korschet\":\"002\"}]").RootElement.Clone();
        Assert.Equal("Stale", await service.ApplyAsync(key, 1, value));
        await service.CancelAsync(key);
        await pending;
        Assert.Equal("00123", Card(page).БИК);
    }

    /// <summary>Чистая форма не пишет. Обновление грязной формы сохраняет ввод, отмена предлагает продолжить.</summary>
    [Fact]
    public async Task Pe059Juridical()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?idClient=7");
        fixture.WaitReady(page);
        var toolbar = page.FindComponent<ClayEditorToolbar>();
        Assert.Equal(["OK", "Применить", "Обновить", "Отмена"],
            toolbar.FindAll("button").Select(x => x.TextContent.Trim()));
        Assert.True(toolbar.FindAll("button")[0].HasAttribute("disabled"));
        var field = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Псевдоним");
        var original = field.Instance.Value;
        await field.Find("input").InputAsync("Правка");
        Assert.False(toolbar.FindAll("button")[1].HasAttribute("disabled"));
        var reads = fixture.Persons.CommandLog.Count;
        await toolbar.FindAll("button")[2].ClickAsync();
        Assert.Equal(reads, fixture.Persons.CommandLog.Count);
        Assert.Equal("Правка", Card(page).Кличка);
        var pending = toolbar.FindAll("button")[3].ClickAsync();
        var dialog = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
        await dialog.FindAll("button").First(x => x.TextContent.Contains("Продолжить")).ClickAsync();
        await pending;
        Assert.Equal("Правка", Card(page).Кличка);
        await field.Find("input").InputAsync(original);
        Assert.True(toolbar.FindAll("button")[0].HasAttribute("disabled"));
        Assert.Equal(0, fixture.Persons.CommittedTransactions);
    }

    /// <summary>Изменение только даты сохраняет прочитанные реквизиты даже при отсутствии страны у лица.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(185)]
    [InlineData(840)]
    [InlineData(188)]
    public async Task RequisitesDateKeepsOriginalRegistration(int? territory)
    {
        var fixture = new PersonsFixture { Territory = territory };
        await using var ctx = fixture.RenderRequisites(out var page, RequisitesAddress(11, 7, RequestA));
        fixture.WaitReady(page);
        var toolbar = page.FindComponent<ClayEditorToolbar>();
        await page.Find("#persons-requisites-to").ChangeAsync("31.12.2026");
        await toolbar.FindAll("button").Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
        Assert.DoesNotContain("только для России", page.Markup);
        Assert.DoesNotContain(SQLQueries.SP_PersonJuridicalCardSave, fixture.Persons.CommandLog);
        await toolbar.FindAll("button").Single(x => x.TextContent.Trim() == "Применить").ClickAsync();
        var index = Assert.Single(fixture.Persons.CommandLog.Select((sql, i) => (sql, i)),
            x => x.sql == SQLQueries.SP_PersonJuridicalCardSave).i;
        var args = fixture.Persons.ParameterLog[index];
        Assert.Equal("001234567", args["КПП"]);
        Assert.Equal("Полное название", args["ПолноеНазвание"]);
        Assert.Equal(11, args["КодОргПравФормы"]);
        Assert.Equal(new DateTime(2027, 1, 1), args["До"]);
        Assert.Equal(2, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SELECT_JuridicalCard));
    }

    /// <summary>Применить перечитывает версию, не вызывает возврат и не дублирует запись.</summary>
    [Fact]
    public async Task Pe059Requisites()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page, RequisitesAddress(11, 7, RequestA));
        fixture.WaitReady(page);
        var toolbar = page.FindComponent<ClayEditorToolbar>();
        Assert.True(toolbar.FindAll("button")[0].HasAttribute("disabled"));
        var field = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Краткое название");
        await field.Find("input").InputAsync("ООО Изменено");
        await toolbar.FindAll("button").Single(x => x.TextContent.Trim() == "Применить").ClickAsync();
        Assert.Single(fixture.Persons.CommandLog, sql => sql == SQLQueries.SP_PersonJuridicalCardSave);
        Assert.Equal(2, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SELECT_JuridicalCard));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Черновик вложенных реквизитов защищён от обновления и закрытия родителем.</summary>
    [Fact]
    public async Task Pe059PendingNested()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx");
        fixture.WaitReady(page);
        var title = page.FindComponent<Requisites>().FindComponents<ClayTextBox>()
            .Single(x => x.Instance.Options.Label == "Краткое название");
        await title.Find("input").InputAsync("Не принято");
        var toolbar = page.FindComponent<ClayEditorToolbar>();
        page.WaitForAssertion(() => Assert.True(toolbar.Instance.Modified));
        Assert.True(toolbar.FindAll("button")[0].HasAttribute("disabled"));
        await toolbar.FindAll("button")[2].ClickAsync();
        Assert.Equal("Не принято", title.Instance.Value);
        var pending = toolbar.FindAll("button")[3].ClickAsync();
        var dialog = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
        await dialog.FindAll("button").First(x => x.TextContent.Contains("Продолжить")).ClickAsync();
        await pending;
        Assert.Equal("Не принято", title.Instance.Value);
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
    }

    /// <summary>Сбой перечитывания через диалог отмены сохраняет ввод до успешного повтора.</summary>
    [Fact]
    public async Task Audit059Requisites()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page, RequisitesAddress(11, 7, RequestA));
        fixture.WaitReady(page);
        fixture.FailNextRead = true;
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Краткое название").Find("input").InputAsync("Правка");
        async Task ResetDraft()
        {
            var pending = page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
            var dialog = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
            await dialog.FindAll("button").Single(x => x.TextContent.Contains("загрузить из БД")).ClickAsync();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        await ResetDraft();
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить", page.Markup));
        Assert.Equal("Правка", page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Краткое название").Instance.Value);
        Assert.True(page.FindComponent<ClayEditorToolbar>().Instance.Modified);
        await ResetDraft();
        page.WaitForAssertion(() => Assert.False(page.FindComponent<ClayEditorToolbar>().Instance.Modified));
        Assert.NotEqual("Правка", page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Краткое название").Instance.Value);
        Assert.DoesNotContain("Не удалось загрузить", page.Markup);
    }

    /// <summary>Сбой перечитывания через диалог отмены сохраняет ввод до успешного повтора.</summary>
    [Fact]
    public async Task Audit059Juridical()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?idClient=7");
        fixture.WaitReady(page);
        fixture.FailNextRead = true;
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Псевдоним").Find("input").InputAsync("Правка");
        async Task ResetDraft()
        {
            var pending = page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
            var dialog = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
            await dialog.FindAll("button").Single(x => x.TextContent.Contains("загрузить из БД")).ClickAsync();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        await ResetDraft();
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить", page.Markup));
        Assert.Equal("Правка", page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Псевдоним").Instance.Value);
        Assert.True(page.FindComponent<ClayEditorToolbar>().Instance.Modified);
        await ResetDraft();
        page.WaitForAssertion(() => Assert.False(page.FindComponent<ClayEditorToolbar>().Instance.Modified));
        Assert.NotEqual("Правка", page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Псевдоним").Instance.Value);
        Assert.DoesNotContain("Не удалось загрузить", page.Markup);
    }

    /// <summary>Таймаут ролей скрывает редактор, сохраняет черновик и позволяет восстановить его обычным обновлением.</summary>
    [Fact]
    public async Task Audit059JuridicalRolesTimeout()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?idClient=7");
        fixture.WaitReady(page);
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Псевдоним").Find("input").InputAsync("Правка");
        async Task ResetDraft()
        {
            var pending = page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
            var dialog = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
            await dialog.FindAll("button").Single(x => x.TextContent.Contains("загрузить из БД")).ClickAsync();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        fixture.FailNextRolesRead = true;
        await ResetDraft();
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить", page.Markup));
        Assert.False(fixture.FailNextRolesRead);
        Assert.False(Field<bool, Juridical>(page, "_ready"));
        Assert.Empty(page.FindComponents<ClayTextBox>());
        Assert.Equal("Правка", Card(page).Кличка);
        Assert.True(page.FindComponent<Microsoft.AspNetCore.Components.Routing.NavigationLock>().Instance.ConfirmExternalNavigation);
        Assert.True(Ok(page).HasAttribute("disabled"));
        await Ok(page).ClickAsync();
        Assert.DoesNotContain(SQLQueries.SP_PersonJuridicalCardSave, fixture.Persons.CommandLog);
        var cancel = page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
        var guard = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
        await guard.FindAll("button").Single(x => x.TextContent.Contains("Продолжить")).ClickAsync();
        await cancel.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Правка", Card(page).Кличка);
        var roleReads = fixture.Users.CommandLog.Count(x => x == SQLQueries.SELECT_ТекущиеРолиДляСотрудника);
        var personReads = fixture.Persons.CommandLog.Count(x => x == SQLQueries.SELECT_JuridicalPerson);
        await page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
        Assert.Equal(roleReads + 1, fixture.Users.CommandLog.Count(x => x == SQLQueries.SELECT_ТекущиеРолиДляСотрудника));
        Assert.Equal(personReads + 1, fixture.Persons.CommandLog.Count(x => x == SQLQueries.SELECT_JuridicalPerson));
        Assert.Equal("Правка", Card(page).Кличка);
        Assert.Equal("Правка", page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Псевдоним").Instance.Value);
        Assert.True(page.FindComponent<ClayEditorToolbar>().Instance.Modified);
        Assert.True(page.FindComponent<Microsoft.AspNetCore.Components.Routing.NavigationLock>().Instance.ConfirmExternalNavigation);
        await ResetDraft();
        Assert.NotEqual("Правка", Card(page).Кличка);
        Assert.False(page.FindComponent<ClayEditorToolbar>().Instance.Modified);
        Assert.DoesNotContain(SQLQueries.SP_PersonJuridicalCardSave, fixture.Persons.CommandLog);
    }

    /// <summary>Ошибка ролей при перечитывании после Apply не разрешает вторую запись.</summary>
    [Fact]
    public async Task Audit059JuridicalAppliedOnceAfterRolesTimeout()
    {
        var fixture = new PersonsFixture { FailRolesAfterSave = true };
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?idClient=7");
        fixture.WaitReady(page);
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Псевдоним").Find("input").InputAsync("Правка");
        await page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Применить").ClickAsync();
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить", page.Markup));
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.SP_PersonJuridicalCardSave);
        Assert.False(Field<bool, Juridical>(page, "_ready"));
        await Ok(page).ClickAsync();
        await page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
        page.WaitForAssertion(() => Assert.True(Field<bool, Juridical>(page, "_ready")));
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.SP_PersonJuridicalCardSave);
        Assert.DoesNotContain("Не удалось загрузить", page.Markup);
    }

    /// <summary>Отзыв права исключает показ старой версии после отмены.</summary>
    [Fact]
    public async Task Audit059Revoked()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderRequisites(out var page, RequisitesAddress(11, 7, RequestA));
        fixture.WaitReady(page);
        fixture.DenyRead = true;
        await page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
        Assert.Empty(page.FindComponents<ClayTextBox>());
        Assert.Contains("не найдены", page.Markup);
    }

    /// <summary>Повтор после подтверждённого Apply перечитывает без второго InsUpd.</summary>
    [Fact]
    public async Task Audit059AppliedOnce()
    {
        var fixture = new PersonsFixture { FailAfterSave = true };
        await using var ctx = fixture.RenderRequisites(out var page, RequisitesAddress(11, 7, RequestA));
        fixture.WaitReady(page);
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Краткое название").Find("input").InputAsync("Правка");
        await page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Применить").ClickAsync();
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить", page.Markup));
        var buttons = page.FindComponent<ClayEditorToolbar>().FindAll("button");
        Assert.True(buttons.Single(x => x.TextContent.Trim() == "Применить").HasAttribute("disabled"));
        Assert.DoesNotContain("Повторить возврат", page.Markup);
        await buttons.Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
        Assert.DoesNotContain("Не удалось загрузить", page.Markup);
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.SP_PersonJuridicalCardSave);
        Assert.Equal(3, fixture.Persons.CommandLog.Count(x => x == SQLQueries.SELECT_JuridicalCard));
    }

    /// <summary>Без роли нельзя снять себя даже прямым вызовом обработчика.</summary>
    [Fact]
    public async Task Audit063Juridical()
    {
        var fixture = new PersonsFixture();
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx");
        fixture.WaitReady(page);
        Assert.Empty(page.FindAll("button[aria-label='Выбрать ответственных'],button[aria-label='Удалить ответственного']"));
        await page.InvokeAsync(() => page.Instance.GetType().GetMethod("RemoveResponsible",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(page.Instance, [4]));
        Assert.Equal([4], Field<int[], Juridical>(page, "_responsibleIds"));
    }

    /// <summary>Банковская правка между чтением и сохранением примечания не теряется.</summary>
    [Theory]
    [InlineData("БИК", false)]
    [InlineData("SWIFT", false)]
    [InlineData("КорСчет", false)]
    [InlineData("БИКРКЦ", false)]
    [InlineData("БИК", true)]
    public async Task Audit066BankConflict(string field, bool retry)
    {
        var fixture = new PersonsFixture { CurrentBik = "", IssuesOnFirstSave = retry };
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?personID=7");
        fixture.WaitReady(page);
        await page.Find("textarea").InputAsync("Комментарий Б");
        void OtherWindow()
        {
            switch (field)
            {
                case "БИК": fixture.CurrentBik = "0042"; break;
                case "SWIFT": fixture.CurrentSwift = "NEW"; break;
                case "КорСчет": fixture.CurrentAccount = "000900"; break;
                case "БИКРКЦ": fixture.CurrentRkc = "0077"; break;
            }
        }
        if (!retry) OtherWindow();
        var pending = Ok(page).ClickAsync();
        if (retry)
        {
            fixture.DialogProvider.WaitForElement(".mud-dialog");
            OtherWindow();
            await ConfirmDuplicates(fixture);
        }
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        var calls = fixture.Persons.CommandLog.Select((sql, index) => (sql, index))
            .Where(x => x.sql == SQLQueries.SP_PersonJuridicalCardSave).ToArray();
        Assert.True(calls.Length == (retry ? 1 : 0), calls.Length == 0 ? "Нет первой попытки" :
            $"Лишняя команда с устаревшим полем {field} = «{fixture.Persons.ParameterLog[calls[^1].index][field]}»");
        Assert.Contains("изменились", page.Markup);
        Assert.Equal("Комментарий Б", Card(page).Примечание);
        Assert.Equal(0, fixture.Persons.CommittedTransactions);
    }

    /// <summary>Только явное подтверждение очищает реквизиты банка в параметрах процедуры.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Audit066Clear(bool clear)
    {
        var fixture = new PersonsFixture { CurrentSwift = "SWIFT", CurrentAccount = "000123", CurrentRkc = "0042" };
        await using var ctx = fixture.RenderJuridical(out var page, "http://localhost/Juridical.aspx?personID=7");
        fixture.WaitReady(page);
        await page.Find("textarea").InputAsync("Сохранить примечание");
        var toggle = page.FindComponents<ClayCheckbox>().Single(x => x.Instance.Label == "Банк").Find("div").ClickAsync();
        var dialog = fixture.DialogProvider.WaitForComponent<ConfirmDialog>();
        await dialog.FindAll("button").Single(button => button.TextContent.Trim() == (clear ? "Очистить" : "Отмена")).ClickAsync();
        await toggle;
        await Ok(page).ClickAsync();
        var call = Assert.Single(fixture.Persons.CommandLog.Select((sql, index) => (sql, index)),
            x => x.sql == SQLQueries.SP_PersonJuridicalCardSave);
        var args = fixture.Persons.ParameterLog[call.index];
        Assert.Equal(clear ? "" : "A-044525001", args["БИК"]);
        Assert.Equal(clear ? "" : "000123", args["КорСчет"]);
        Assert.Equal(clear ? "" : "0042", args["БИКРКЦ"]);
        Assert.Equal(clear ? "" : "SWIFT", args["SWIFT"]);
        Assert.False(args.ContainsKey("OriginalBank"));
    }
}
