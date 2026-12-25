using System.Data;
using System.Data.Common;
using AngleSharp.Dom;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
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
        await Ok(page).ClickAsync();
        var call = fixture.Persons.CommandLog.IndexOf(SQLQueries.SP_PersonJuridicalCardSave);
        Assert.True(call >= 0, string.Join("\n", fixture.Persons.CommandLog));
        Assert.Equal(expected, fixture.Persons.ParameterLog[call]["Check"]);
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
        await Ok(page).ClickAsync();
        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Empty(fixture.Persons.CommandLog.Where(sql => sql == SQLQueries.SP_PersonJuridicalCardSave));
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
        var second = Delete(page).ClickAsync();
        if (fixture.DialogProvider.FindComponents<ConfirmDialog>().Count > 0) await ConfirmDelete(fixture);
        await second.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.DELETE_JuridicalCard));
        Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"].Count);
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
            .Single(button => button.TextContent.Trim() == "ОК").ClickAsync();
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
        var bank = Field<JuridicalBankSession, Juridical>(page, "_bank");
        bank.SetMode(Card(page), false, true);
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://localhost/Juridical.aspx?idClient=8");
        page.Render();
        fixture.WaitReady(page);
        bank = Field<JuridicalBankSession, Juridical>(page, "_bank");
        var save = bank.ForSave(Card(page));
        Assert.Equal("B-044525001", save.БИК);
    }

    private static async Task ConfirmDelete(PersonsFixture fixture)
    {
        var dialog = fixture.DialogProvider.FindComponent<ConfirmDialog>();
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
        page.FindAll("button").FirstOrDefault(button => button.TextContent.Trim() == "ОК")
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
        internal ScriptedConnection Users { get; } = new(new(), false);
        internal ScriptedConnection Persons { get; }
        internal TaskCompletionSource? DelayFirstSave { get; init; }
        internal readonly TaskCompletionSource FirstSaveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal IRenderedComponent<MudDialogProvider> DialogProvider { get; private set; } = null!;
        private int _saveCalls;

        internal PersonsFixture()
        {
            Users = new ScriptedConnection(new(), false)
            {
                Respond = command => command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
                    ? Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"),
                        ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)))
                    : Script.Rows()
            };
            Persons = new ScriptedConnection(new(), false) { AllowTransactions = true, Respond = PersonResponse };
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
            ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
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

        private ScriptEntry PersonResponse(DbCommand command)
        {
            if (command.CommandText == SQLQueries.SELECT_JuridicalCard)
            {
                var id = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "CardId").Value);
                return Script.Rows(Script.Row(("CardId", id), ("PersonId", id == 11 ? 7 : 8),
                    ("StorageFrom", new DateTime(2020, 1, 1)), ("StorageTo", new DateTime(2021, 1, 1)),
                    ("IncorporationFormId", 11), ("ShortNameRus", "ООО Карточка"), ("FullName", "Полное название"), ("CardCount", 2)));
            }
            if (command.CommandText == SQLQueries.SELECT_JuridicalPerson)
            {
                var id = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
                return Script.Rows(Script.Row(("PersonId", id), ("Nickname", $"Организация {id}"), ("BusinessProjectId", null),
                    ("TerritoryId", 188), ("IsStateOrganization", false), ("Bik", id == 7 ? "A-044525001" : "B-044525001"),
                    ("Inn", "001"), ("Ogrn", "002"), ("Okpo", "003"), ("CorrespondentAccount", ""),
                    ("RkcBik", ""), ("Swift", ""), ("Comment", ""), ("Verified", false), ("AccessLevel", 2),
                    ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1))));
            }
            if (command.CommandText == SQLQueries.SELECT_NaturalResponsibleIds) return Script.Rows(Script.Row(("Value", 4)));
            if (command.CommandText == SQLQueries.SELECT_NaturalTypeIds) return Script.Rows(Script.Row(("Value", 5)));
            if (command.CommandText == SQLQueries.SELECT_PersonFilterIncorporationForms)
                return Script.Rows(Script.Row(("Id", 11), ("Name", "ООО"), ("PersonKind", 1)));
            if (command.CommandText.Contains("SELECT p.КодЛица AS PersonId", StringComparison.Ordinal))
                return Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 4), ("Verified", false),
                    ("PersonType", 1), ("BusinessProjectId", null)));
            if (command.CommandText == SQLQueries.SELECT_PersonTypeWriteAllowed) return Script.Rows(Script.Row(("КодТипаЛица", 5)));
            if (command.CommandText == SQLQueries.SP_PersonJuridicalCardSave)
            {
                _saveCalls++;
                if (_saveCalls == 1 && DelayFirstSave is { } delay)
                    return new ScriptEntry { Rows = [Issue()], SetReaderOutputs = Saved(0).SetReaderOutputs,
                        Started = FirstSaveStarted, Release = delay, IgnoreCancellation = true };
                return Saved(7);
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
}
