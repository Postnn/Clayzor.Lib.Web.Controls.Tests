using System.Data;
using System.Data.Common;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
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

/// <summary>Проверки формы P24 на подменных соединениях без реальной записи.</summary>
public sealed class NaturalPersonFormTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public NaturalPersonFormTests() => DapperColumnMapper.Initialize();

    /// <summary>Создание сохраняет назначения и связь один раз, затем возвращает ID с sectionId.</summary>
    [Fact]
    public async Task CreateUsesP28DependenciesAndReturnsNewIdOnce()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(),
            Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write(),
            LinkType(), LinkSides(), Script.Rows(), Write(), Script.Rows(Script.Row(("Id", 99)))
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&returnFormat=items&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Set(page, "_employerId", 7);
        Types(page).Initialize([5]);
        await ShowFixtureChanges(page);
        var accept = page.FindAll("button").Single(button => button.TextContent.Trim() == "OK");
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

        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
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
            Script.Rows(), Access(7, 2, true, 3), Saved(7)
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx?personID=7&act=0");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        Assert.Equal(7, card.КодЛица);
        Assert.Equal(SaveAction.РедактироватьЛицо, card.WhatDo);
        card.Примечание = "Новое примечание";
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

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
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Contains("имя или фамилию", Field<string>(page, "_error"));
        Assert.Single(persons.CommandLog);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>Ошибка связи работодателя откатывает новую карточку и назначения без ложного возврата.</summary>
    [Fact]
    public async Task EmployerFailureRollsBackAndDoesNotReturn()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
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
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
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

    /// <summary>K1: внешний Clay-вызов без items получает скалярный ID, внутренний items получает запись.</summary>
    [Fact]
    public async Task K1ExternalClayCreateReturnsScalarId()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        var returned = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(42, returned.Arguments[^1]);
        Assert.Equal(1, persons.CommittedTransactions);
    }

    /// <summary>K1: MVC и legacy без подтверждённого канала не выполняют запись.</summary>
    [Theory]
    [InlineData("http://localhost/Natural.aspx?return=1")]
    [InlineData("http://localhost/Natural.aspx?return=1&control=person")]
    public async Task K1MissingDeliveryChannelStopsBeforeSql(string address)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, address);
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        var reads = persons.CommandLog.Count;
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Equal(reads, persons.CommandLog.Count);
        Assert.Contains("канал", Field<string>(page, "_error"), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>K6: реальный ввод изменяет карточку и сохраняется при повторном рендере, включая ИНН с нулями.</summary>
    [Fact]
    public async Task K6TextInputsBindCardInsteadOfLiterals()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country()]), false);
        var persons = new ScriptedConnection(new([Forms()]), false);
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?text=Иванова%20Анна%20Петровна%20Хвост");
        WaitReady(ctx, page, users, persons);
        var lastName = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Фамилия");
        Assert.Equal("Иванова", lastName.Instance.Value);
        await lastName.Find("input").InputAsync("Петрова");
        Assert.Equal("Петрова", Field<IndividualCardForSave>(page, "_card").ФамилияРус);
        Assert.Equal("Петрова", lastName.Instance.Value);

        var inn = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "ИНН");
        await inn.Find("input").InputAsync("001");
        Assert.Equal("001", Field<IndividualCardForSave>(page, "_card").ИНН);
        var comment = page.FindComponent<ClayTextArea>();
        await comment.Find("textarea").InputAsync("Новое примечание");
        Assert.Equal("Новое примечание", Field<IndividualCardForSave>(page, "_card").Примечание);
        var middle = Field<IndividualCardForSave>(page, "_card").ОтчествоРус;
        Assert.Equal("Петровна Хвост", middle);
    }

    /// <summary>K7: потеря ACK оставляет только возврат; повтор использует ID и label первой отправки.</summary>
    [Fact]
    public async Task K7RetryDeliveryKeepsOriginalSnapshot()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&returnFormat=items&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Первоначальная подпись";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(false);
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        card.Кличка = "Изменено после отправки";
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить возврат").ClickAsync();
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        var calls = ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"];
        Assert.Equal(2, calls.Count);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(calls[^1].Arguments[^1]));
        var item = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal(42, item.GetProperty("value").GetInt32());
        Assert.Equal("Первоначальная подпись", item.GetProperty("label").GetString());
        Assert.Equal(12, item.GetProperty("sectionId").GetInt32());
    }

    /// <summary>Окно проекта не меняет уже записанное физическое лицо.</summary>
    [Fact]
    public async Task CancelProjectAfterInputNatural()
    {
        var users=new ScriptedConnection(new([Employee(),Script.Rows(Script.Row(("RoleId",71),("PersonId",7)))]),false);
        var persons=new ScriptedConnection(new([Forms()]),false){FallbackEntry=Script.Rows()};
        await using var ctx=Render(out var page,users,persons,"http://localhost/Natural.aspx");
        WaitReady(ctx,page,users,persons);
        var card=Field<IndividualCardForSave>(page,"_card");
        var select=page.FindComponents<ClaySelect<PersonFilterLookup,int?>>().Single(x=>x.Instance.Options?.Label=="Бизнес-проект");
        await ProjectWindow.CancelAndClear(ctx,select,()=>card.КодБизнесПроекта);
    }

    /// <summary>Старое окно не изменяет записанную модель.</summary>
    [Fact]
    public async Task StaleProjectAfterNaturalSave()
    {
        static ScriptEntry ProjectRole() => Script.Rows(Script.Row(("RoleId",71),("PersonId",7)));
        var users = new ScriptedConnection(new([Employee(), ProjectRole(), Employee(), ProjectRole()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&returnFormat=items&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        var select=page.FindComponents<ClaySelect<PersonFilterLookup,int?>>().Single(x=>x.Instance.Options?.Label=="Бизнес-проект");
        var pending=ProjectWindow.Open(select);
        page.WaitForAssertion(()=>Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Первоначальная подпись";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(false);
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        await ProjectWindow.Reject(ctx,pending);
        Assert.Null(card.КодБизнесПроекта);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить возврат").ClickAsync();
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        var calls = ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"];
        Assert.Equal(2, calls.Count);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(calls[^1].Arguments[^1]));
        var item = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal(42, item.GetProperty("value").GetInt32());
        Assert.Equal("Первоначальная подпись", item.GetProperty("label").GetString());
        Assert.Equal(12, item.GetProperty("sectionId").GetInt32());
    }

    /// <summary>R2.6: одновременные ОК во время доставки не создают вторую активную отправку.</summary>
    [Fact]
    public async Task R26ConcurrentAcceptSharesOneDeliveryAndRetriesSnapshot()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        var delivery = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&returnFormat=items&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12",
            delivery);
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Первый снимок";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(false);
        await ShowFixtureChanges(page);
        var accept = page.FindAll("button").Single(button => button.TextContent.Trim() == "OK");
        var first = accept.ClickAsync();
        page.WaitForAssertion(() => Assert.True(Field<bool>(page, "_deliveryPending")));
        var second = page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        delivery.SetResult(false);
        await first;
        await second;
        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        card.Кличка = "Другой снимок";
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить возврат").ClickAsync();
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"].Count);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(
            ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"][^1].Arguments[^1]));
        Assert.Equal(42, json.RootElement[0].GetProperty("value").GetInt32());
        Assert.Equal("Первый снимок", json.RootElement[0].GetProperty("label").GetString());
    }

    /// <summary>R2.6: ResetAndStay очищает сохранённый ID; новая пустая карточка не возвращает прежний результат.</summary>
    [Fact]
    public async Task R26ResetAndStayClearsSavedResult()
    {
        var users = new ScriptedConnection(new([
            Employee(), Script.Rows(), Employee(), Script.Rows(), Employee(), Script.Rows(), Country()
        ]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write(), Person(2, 42), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows(), Forms()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&returnFormat=items&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12");
        var dialogs = ctx.Render<MudDialogProvider>();
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Сохранённый ID";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(false);
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        var cancelling = page.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync();
        dialogs.WaitForAssertion(() => Assert.Contains("Несохранённые изменения", dialogs.Markup));
        await dialogs.FindAll("button").Single(button => button.TextContent.Contains("Вернуть исходные значения")).ClickAsync();
        await cancelling;
        WaitReady(ctx, page, users, persons);
        Assert.Null(Field<object?>(page, "_savedResult"));
        Assert.Equal(42, Field<IndividualCardForSave>(page, "_card").КодЛица);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
    }

    /// <summary>K7: сбой commit показывает неизвестный исход и запрещает повторную бизнес-команду.</summary>
    [Fact]
    public async Task K7UnknownCommitBlocksRetry()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false)
        {
            AllowTransactions = true,
            CommitFailure = new InvalidOperationException("commit failed")
        };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Contains("неизвест", Field<string>(page, "_error"), StringComparison.OrdinalIgnoreCase);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>K9: перечитывание делает старый ответ ответственных недействительным и сохраняет загруженный набор.</summary>
    [Fact]
    public async Task K9ReloadRejectsPendingResponsibleChoice()
    {
        var users = new ScriptedConnection(new([
            Employee(), Script.Rows(Script.Row(("RoleId", 11), ("PersonId", 7))), Employee(), Script.Rows(Script.Row(("RoleId", 11), ("PersonId", 7)))
        ]), false);
        var persons = new ScriptedConnection(new([Forms(), Forms()]), false);
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx");
        WaitReady(ctx, page, users, persons);
        var opening = page.Find("button[aria-label='Выбрать ответственных']").ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var requestId = call.Arguments[1]!.ToString()!;
        await page.InvokeAsync(() => (Task)page.Instance.GetType().GetMethod("LoadAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(page.Instance, null)!);
        WaitReady(ctx, page, users, persons);
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var value = JsonDocument.Parse("[{\"value\":9,\"label\":\"Поздний ответ\"}]").RootElement.Clone();
        Assert.Equal("Stale", await service.ApplyAsync(requestId, 1, value));
        Assert.Equal([4], Field<int[]>(page, "_responsibleIds"));

        var nextOpening = page.Find("button[aria-label='Выбрать ответственных']").ClickAsync();
        page.WaitForAssertion(() => Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"].Count));
        var nextId = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1].Arguments[1]!.ToString()!;
        Assert.NotEqual(requestId, nextId);
        var corrupt = JsonDocument.Parse("[{\"value\":\"broken\"}]").RootElement.Clone();
        Assert.Equal("Rejected", await service.ApplyAsync(nextId, 1, corrupt));
        Assert.Equal([4], Field<int[]>(page, "_responsibleIds"));
        var clear = JsonDocument.Parse("[]").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(nextId, 2, clear));
        Assert.Empty(Field<int[]>(page, "_responsibleIds"));
        await nextOpening;
        await service.CancelAsync(requestId);
        await opening;
    }

    /// <summary>K7: отложенная проверка псевдонима не позволяет подменить поля и назначения первой отправки.</summary>
    [Fact]
    public async Task K7SaveUsesFirstSubmissionSnapshot()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var nickname = new ScriptEntry { Rows = [], Started = started, Release = release, IgnoreCancellation = true };
        var users = new ScriptedConnection(new([Employee(), Script.Rows(Script.Row(("RoleId", 11), ("PersonId", 7))), Employee(), Script.Rows(Script.Row(("RoleId", 11), ("PersonId", 7)))]), false);
        var persons = new ScriptedConnection(new([
            Forms(), nickname, Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&returnFormat=items&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Первая отправка";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        await ShowFixtureChanges(page);
        var choosing = page.Find("button[aria-label='Выбрать ответственных']").ClickAsync();
        var key = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]).Arguments[1]!.ToString()!;
        var saving = page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var value = JsonDocument.Parse("[{\"value\":9,\"label\":\"Поздний ответ\"}]").RootElement.Clone();
        var decision = await service.ApplyAsync(key, 1, value);
        await service.CancelAsync(key);
        await choosing;
        card.ФамилияЛат = "Changed";
        card.Кличка = "Изменено позднее";
        Set(page, "_employerId", 99);
        release.TrySetResult();
        await saving;
        Assert.Equal("Stale", decision);
        Assert.Equal([4], Field<int[]>(page, "_responsibleIds"));
        var call = persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave);
        Assert.Equal("Первая отправка", persons.ParameterLog[call]["Кличка"]);
        Assert.Equal("Ivanova", persons.ParameterLog[call]["ФамилияЛат"]);
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonLinkWrite);
        var link = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(link.Arguments[^1]));
        Assert.Equal("Первая отправка", json.RootElement[0].GetProperty("label").GetString());
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
    }

    /// <summary>K9: reload заменяет поколение TransLit; старый запрос отклонён даже при совпадающем исходном тексте.</summary>
    [Fact]
    public async Task K9ReloadRejectsLateTranslitWithSameSource()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var translated = new ScriptEntry
        {
            Rows = [Script.Row(("Value", "Ivanova"))], Started = started, Release = release, IgnoreCancellation = true
        };
        var users = new ScriptedConnection(new([
            Employee(), Script.Rows(), translated, Employee(), Script.Rows()
        ]), false);
        var persons = new ScriptedConnection(new([Forms(), Forms()]), false);
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx?text=Иванова");
        WaitReady(ctx, page, users, persons);
        var translating = page.Find("button[aria-label='Перевести: Фамилия']").ClickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var oldSession = Field<NaturalTranslitSession>(page, "_translit");
        var oldRequest = oldSession.Begin(NaturalNameField.LastName, "Иванова");
        release.TrySetResult();
        await translating;
        await page.InvokeAsync(() => (Task)page.Instance.GetType().GetMethod("LoadAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(page.Instance, null)!);
        WaitReady(ctx, page, users, persons);
        var currentSession = Field<NaturalTranslitSession>(page, "_translit");
        Assert.NotSame(oldSession, currentSession);
        Assert.Null(currentSession.Apply(oldRequest, "Иванова", "Ivanova"));
        Assert.Null(Field<IndividualCardForSave>(page, "_card").ФамилияЛат);
    }

    /// <summary>K7: выбор существующего дубля возвращает его ID и подпись один раз без подтверждения новой записи.</summary>
    [Fact]
    public async Task K7ExistingDuplicateReturnsStableIdLabelAndSection()
    {
        var issue = Script.Row(("R", 0), ("КодЛица", 9), ("Кличка", "Существующее лицо"),
            ("Поле", "ИНН"), ("Значение", "001"), ("Доступ", true));
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), new ScriptEntry { Rows = [issue], SetReaderOutputs = ReturnId(0) }
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?return=1&returnFormat=items&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12");
        WaitReady(ctx, page, users, persons);
        var dialogs = ctx.Render<MudDialogProvider>();
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Новый редактор";
        card.Пол = 'М';
        await ShowFixtureChanges(page);
        var saving = page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        dialogs.WaitForAssertion(() => Assert.Contains("Найдены совпадения лиц", dialogs.Markup));
        await dialogs.FindAll("button").Single(button => button.TextContent.Contains("Это существующее лицо")).ClickAsync();
        await saving;
        var returned = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(returned.Arguments[^1]));
        var item = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal(9, item.GetProperty("value").GetInt32());
        Assert.Equal("Существующее лицо", item.GetProperty("label").GetString());
        Assert.Equal(12, item.GetProperty("sectionId").GetInt32());
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>R2.1: заведомо непригодный callback и ключ без control не дают InsUpd и назначений.</summary>
    [Theory]
    [InlineData("http://localhost/Natural.aspx?return=1&control=p&callbackUrl=/wrong")]
    [InlineData("http://localhost/Natural.aspx?return=1&callbackKey=k")]
    [InlineData("http://localhost/Natural.aspx?return=1&control=p&callbackUrl=DialogResult.ashx%3FcallbackKey%3D")]
    public async Task R21WrongCallbackStopsBeforeSave(string address)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, address);
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        var reads = persons.CommandLog.Count;
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.Equal(reads, persons.CommandLog.Count);
        Assert.Equal(0, persons.CommittedTransactions);
        Assert.Contains("callback", Field<string>(page, "_error"), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>R2.4: ошибочный ручной ввод в любую дату не сохраняет принятое ранее или NULL значение.</summary>
    [Theory]
    [InlineData("С")]
    [InlineData("По")]
    [InlineData("Дата рождения")]
    public async Task R24InvalidNaturalDateStopsSave(string label)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        var id = page.FindAll("label[for]").Single(item => item.TextContent.Trim() == label).GetAttribute("for");
        var input = page.FindComponents<ClayConfirmedDateInput>().Single(component => component.Instance.InputId == id);
        Assert.Equal(id, input.Find("input").Id);
        await input.Find("input").ChangeAsync("31.02.2024");
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>R2.5: снятие ОПФ исключает прежние скрытые регистрационные параметры из InsUpd.</summary>
    [Fact]
    public async Task R25RemovingFormClearsHiddenRegistrationParameters()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Forms(), Script.Rows(), Saved(42),
            Script.Rows(), Access(42, 4), AllowedType(5), Write(),
            Script.Rows(), Access(42, 4), AllowedEmployee(4), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx");
        WaitReady(ctx, page, users, persons);
        var card = Field<IndividualCardForSave>(page, "_card");
        card.КодОргПравФормы = 91;
        card.ФамилияЛат = "Ivanova";
        card.Кличка = "ИП Ivanova";
        card.Пол = 'М';
        card.ОКОНХ = "old-okonh";
        card.ОКВЭД = "old-okved";
        card.КПП = "old-kpp";
        card.КодЖД = "old-rw";
        Types(page).Initialize([5]);
        await page.InvokeAsync(() => page.Instance.GetType().GetMethod("ChangeForm",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(page.Instance, [null]));
        await ShowFixtureChanges(page);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        var call = persons.CommandLog.IndexOf(SQLQueries.SP_PersonIndividualCardSave);
        Assert.Equal("", persons.ParameterLog[call]["ОКОНХ"]);
        Assert.Equal("", persons.ParameterLog[call]["ОКВЭД"]);
        Assert.Equal("", persons.ParameterLog[call]["КПП"]);
        Assert.Equal("", persons.ParameterLog[call]["КодЖД"]);
    }

    /// <summary>K4/K5: уровень только для чтения делает форму и команду сохранения неактивными.</summary>
    [Fact]
    public async Task K4ReadOnlyLevelDisablesInputAndAccept()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([
            Person(1), Script.Rows(Script.Row(("Value", 91))), Script.Rows(Script.Row(("Id", 4))),
            Script.Rows(Script.Row(("Id", 5))), Forms()
        ]), false);
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx?personID=7&act=0");
        WaitReady(ctx, page, users, persons);
        var accept = page.FindAll("button").Single(button => button.TextContent.Trim() == "OK");
        Assert.True(accept.HasAttribute("disabled"));
        Assert.Contains(page.FindAll("div[data-clay-edit-scope]"), scope => scope.HasAttribute("inert"));
    }

    /// <summary>PE-010: штатная форма версии доступна только для чтения до явного включения изолированной записи.</summary>
    [Fact]
    public async Task R2HistoricalVersionIsReadOnlyByDefault()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country()]), false);
        var persons = new ScriptedConnection(new([Card(), Person(2), Script.Rows(Script.Row(("Value", 91))),
            Script.Rows(), Script.Rows(), Forms()]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx?id=11&personID=7");
        WaitReady(ctx, page, users, persons);
        Assert.True(page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").HasAttribute("disabled"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Удалить");
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
    }

    /// <summary>PE-010: обычная регистрация с включённым флагом не разрешает историческую запись.</summary>
    [Fact]
    public async Task R2ConfigurationFlagAloneCannotEnableHistoricalWrites()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country()]), false);
        var persons = new ScriptedConnection(new([Card(), Person(2), Script.Rows(Script.Row(("Value", 91))),
            Script.Rows(), Script.Rows(), Forms()]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?id=11&personID=7", configurationFlag: true);
        WaitReady(ctx, page, users, persons);
        Assert.True(page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").HasAttribute("disabled"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Удалить");
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonIndividualCardSave);
    }

    /// <summary>PE-011: неверный callback отклоняется до диалога и DELETE, возврата нет.</summary>
    [Fact]
    public async Task R2DeleteChecksDeliveryBeforeConfirmationAndSql()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Card(), Person(2), Script.Rows(Script.Row(("Value", 91))),
            Script.Rows(), Script.Rows(), Forms(), new ScriptEntry { AffectedRows = 1 }]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?id=11&personID=7&return=1&control=p&callbackUrl=/wrong", allowHistoricalWrites: true);
        WaitReady(ctx, page, users, persons);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.DELETE_NaturalCard);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Contains("callback", Field<string>(page, "_error"), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>Устаревший вопрос удаления не обращается к данным после смены версии.</summary>
    [Fact]
    public async Task Pe034DeleteVersionChanged()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country()]), false);
        var persons = new ScriptedConnection(new([Card(), Person(2), Script.Rows(Script.Row(("Value", 91))),
            Script.Rows(), Script.Rows(), Forms()]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx?id=11&personID=7", allowHistoricalWrites: true);
        WaitReady(ctx, page, users, persons);
        var dialogs = ctx.Render<MudDialogProvider>();
        var deleting = page.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
        dialogs.WaitForAssertion(() => Assert.Contains("Удаление версии", dialogs.Markup));
        var reads = users.CommandLog.Count;
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://localhost/Natural.aspx?id=bad");
        page.Render();
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
        await deleting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(reads, users.CommandLog.Count);
        Assert.DoesNotContain(SQLQueries.DELETE_NaturalCard, persons.CommandLog);
    }

    /// <summary>Два независимых чтения версий. Поздняя версия не меняет ни ОПФ, ни ручной ввод.</summary>
    [Fact]
    public async Task Pe002LateHistoricalVersion()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows(), Country()]), false);
        var first = new ScriptedConnection(new([
            new ScriptEntry { Rows = Card().Rows, Started = started, Release = release, IgnoreCancellation = true },
            Person(2), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows()]), false);
        await using var ctx = Render(out var page, users, first, "http://localhost/Natural.aspx?id=11&personID=7", allowHistoricalWrites: true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var old = Field<CancellationTokenSource>(page, "_pending");
        var selected = Card();
        selected.Rows![0]["CardId"] = 22;
        selected.Rows[0]["IncorporationFormId"] = 93;
        var second = new ScriptedConnection(new([selected, Person(2), Script.Rows(Script.Row(("Value", 91))),
            Script.Rows(), Script.Rows(), Forms()]), false);
        using var db = new DbManager("Server=fixture", null, () => second);
        PersonHistoricalWriteGate.RegisterIsolated(db);
        try
        {
            foreach (var (key, value) in new (string, object)[] { ("Persons", db), ("IncorporationFormData",
                new PersonFilterLookupDataSource(db, PersonFilterLookupKind.IncorporationForm)) })
                typeof(Natural).GetProperty(key, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(page.Instance, value);
            ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://localhost/Natural.aspx?id=22&personID=7");
            page.Render();
            WaitReady(ctx, page, users, second);
            var input = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options?.Label == "Фамилия (латиница)");
            Assert.False(page.Find("[data-clay-edit-scope]").HasAttribute("inert"));
            Assert.False(input.Find("input").HasAttribute("disabled"));
            await input.Find("input").InputAsync("Manual");
        }
        finally { release.SetResult(); }
        await Task.Run(() => Assert.True(SpinWait.SpinUntil(() =>
        {
            try { _ = old.Token; return false; }
            catch (ObjectDisposedException) { return true; }
        }, TimeSpan.FromSeconds(5))));
        var card = Field<IndividualCardForSave>(page, "_card");
        Assert.Equal(22, card.КодКарточки);
        Assert.Equal(93, card.КодОргПравФормы);
        Assert.Equal("Manual", card.ФамилияЛат);
        Assert.Equal("Manual", page.FindComponents<ClayTextBox>().Single(x =>
            x.Instance.Options?.Label == "Фамилия (латиница)").Instance.Value);
    }

    private static ScriptEntry Card() => Script.Rows(Script.Row(("CardId", 11), ("PersonId", 7),
        ("CardCount", 2), ("StorageFrom", new DateTime(1980, 1, 1)), ("StorageTo", new DateTime(2050, 1, 1)),
        ("IncorporationFormId", 91), ("LastNameRus", "Иванова"), ("LastNameLat", "Ivanova"),
        ("FirstNameLat", "Anna"), ("Sex", "Ж")));

    /// <summary>PE-013: редактирование версии возвращает её ID, подпись и sectionId, а не ID лица.</summary>
    [Fact]
    public async Task R2ExistingCardReturnsCardIdToClayParent()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows()]), false);
        var historical = Card();
        historical.Rows![0]["IncorporationFormId"] = 93;
        historical.Rows[0]["Okved"] = "0099";
        var persons = new ScriptedConnection(new([historical, Person(2), Script.Rows(Script.Row(("Value", 91))),
            Script.Rows(), Script.Rows(), Forms(), Script.Rows(), Access(7, 2, true, 3), Saved(7),
            Access(7, 2, true, 3), Saved(7)]), false)
            { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons,
            "http://localhost/Natural.aspx?id=11&personID=7&return=1&returnFormat=items&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=12",
            allowHistoricalWrites: true);
        WaitReady(ctx, page, users, persons);
        var address = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Адрес регистрации");
        await address.Find("input").InputAsync("Новый адрес");
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        var returned = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(returned.Arguments[^1]));
        var item = json.RootElement[0];
        Assert.Equal(11, item.GetProperty("value").GetInt32());
        Assert.Equal(12, item.GetProperty("sectionId").GetInt32());
        Assert.Equal(1, persons.CommittedTransactions);
        var writes = persons.CommandLog.Select((sql, i) => (sql, i))
            .Where(x => x.sql == SQLQueries.SP_PersonIndividualCardSave).Select(x => persons.ParameterLog[x.i]).ToArray();
        Assert.Equal(2, writes.Length);
        Assert.False(writes[0].ContainsKey("КодОргПравФормы"));
        Assert.Equal(11, writes[1]["КодКарточки"]);
        Assert.Equal(93, writes[1]["КодОргПравФормы"]);
        Assert.Equal("0099", writes[1]["ОКВЭД"]);
        Assert.Equal("Новый адрес", writes[1]["АдресЮридический"]);
    }

    private static BunitContext Render(out IRenderedComponent<Natural> page, ScriptedConnection users,
        ScriptedConnection persons, string address, TaskCompletionSource<bool>? pendingDelivery = null,
        bool allowHistoricalWrites = false, bool configurationFlag = false)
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
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["URI_bproject_search"] = "http://localhost/BProjects/Search", ["URI_user_search"] = "http://localhost/Users/search",
                ["URI_theme_search"] = "http://localhost/Themes/search",
                ["Persons:AllowHistoricalWrites"] = configurationFlag || allowHistoricalWrites ? "true" : "false"
            }).Build());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo(address);
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        var personDb = new DbManager("Server=persons", errors, () => persons);
        if (allowHistoricalWrites)
        {
            var gate = typeof(PersonCompositeSaveData).Assembly.GetType("Clayzor.Lib.Entities.Persons.PersonHistoricalWriteGate");
            gate?.GetMethod("RegisterIsolated", System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.NonPublic)?.Invoke(null, [personDb]);
        }
        var userDb = new DbManager("Server=users", errors, () => users);
        ctx.Services.AddKeyedSingleton("DS_person", personDb);
        ctx.Services.AddKeyedSingleton("DS_user", userDb);
        ctx.Services.AddSingleton(personDb);
        ctx.Services.AddKeyedSingleton("project", new PersonFilterLookupDataSource(personDb, PersonFilterLookupKind.BusinessProject));
        ctx.Services.AddKeyedSingleton("country", new PersonFilterLookupDataSource(userDb, PersonFilterLookupKind.Country));
        ctx.Services.AddKeyedSingleton("incorporationForm", new PersonFilterLookupDataSource(personDb, PersonFilterLookupKind.IncorporationForm));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<PersonTypeSelectionSession>();
        ctx.Services.AddScoped<PersonSaveOperationSession>();
        if (pendingDelivery is not null)
            ctx.Services.AddSingleton<IJSRuntime>(new PendingDeliveryJsRuntime(ctx.JSInterop.JSRuntime, pendingDelivery));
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

    // Отразить данные, которые тест задал напрямую через модель после штатной загрузки.
    private static Task ShowFixtureChanges(IRenderedComponent<Natural> page) => page.InvokeAsync(() =>
    {
        typeof(ComponentBase).GetMethod("StateHasChanged", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!.Invoke(page.Instance, null);
    });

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
    private static ScriptEntry Access(int id, int level, bool verified = false, int? businessProjectId = null) =>
        Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", verified),
            ("PersonType", 2), ("BusinessProjectId", businessProjectId)));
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
    private static ScriptEntry Person(int accessLevel = 4, int personId = 7) => Script.Rows(Script.Row(("PersonId", personId), ("Nickname", "Иванова"),
        ("BusinessProjectId", 3), ("TerritoryId", 188), ("Inn", "001"), ("Ogrn", "002"), ("Okpo", "003"),
        ("Birthday", new DateTime(2000, 1, 2)), ("Comment", "Прежнее"), ("Verified", true), ("AccessLevel", accessLevel),
        ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1))));

    private sealed class PendingDeliveryJsRuntime(IJSRuntime inner, TaskCompletionSource<bool> pending) : IJSRuntime
    {
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "claySelectAdvancedSearch.returnValue") await pending.Task;
            return await inner.InvokeAsync<TValue>(identifier, args);
        }

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "claySelectAdvancedSearch.returnValue") await pending.Task.WaitAsync(cancellationToken);
            return await inner.InvokeAsync<TValue>(identifier, cancellationToken, args);
        }
    }

    /// <summary>Применение новой записи адресует перечитывание постоянному коду лица.</summary>
    [Fact]
    public async Task Pe059CreatedPerson()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows(),
            Employee(), Script.Rows(), Country()]), false);
        var persons = new ScriptedConnection(new([Forms(), Script.Rows(), Saved(7),
            Script.Rows(), Access(7, 4), AllowedType(5), Write(),
            Script.Rows(), Access(7, 4), AllowedEmployee(4), Write(),
            Person(2), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows(), Forms()]), false)
            { AllowTransactions = true };
        const string channel = "0123456789abcdef0123456789abcdef";
        await using var ctx = Render(out var page, users, persons,
            $"http://localhost/Natural.aspx?return=1&returnFormat=items&requestId={channel}&returnOrigin=http://localhost&sectionId=12");
        WaitReady(ctx, page, users, persons);
        var toolbar = page.FindComponent<ClayEditorToolbar>();
        Assert.True(toolbar.FindAll("button").First().HasAttribute("disabled"));
        var card = Field<IndividualCardForSave>(page, "_card");
        card.Кличка = "Ivanova";
        card.Пол = 'М';
        Types(page).Initialize([5]);
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Фамилия (латиница)")
            .Find("input").InputAsync("Ivanova");
        await toolbar.FindAll("button").Single(x => x.TextContent.Trim() == "Применить").ClickAsync();
        var nav = ctx.Services.GetRequiredService<NavigationManager>();
        Assert.Contains("personID=7", nav.Uri);
        Assert.Contains(channel, nav.Uri);
        Assert.Contains("sectionId=12", nav.Uri);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Single(persons.CommandLog, x => x == SQLQueries.SP_PersonIndividualCardSave);
        page.WaitForAssertion(() => Assert.True(Field<IndividualCardForSave?>(page, "_card")?.КодЛица == 7,
            Field<string?>(page, "_error") + string.Join(" / ", persons.CommandLog.Select(x => x[..Math.Min(40, x.Length)]))));
    }

    /// <summary>Сбой перечитывания через диалог отмены сохраняет ввод до успешного повтора.</summary>
    [Fact]
    public async Task Audit059Natural()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Country(), Employee(), Script.Rows(), Employee(), Script.Rows(), Country()]), false);
        var persons = new ScriptedConnection(new([
            Person(), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows(Script.Row(("Id", 5))), Forms(),
            Script.Error(SqlExceptionFactory.Create(-2,"timeout")),
            Person(), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows(Script.Row(("Id", 5))), Forms()
        ]), false);
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx?personID=7");
        var dialogs = ctx.Render<MudDialogProvider>();
        WaitReady(ctx, page, users, persons);
        await page.Find("textarea").InputAsync("Правка");
        async Task ResetDraft()
        {
            var pending = page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
            var dialog = dialogs.WaitForComponent<ClayEditorCancelDialog>();
            await dialog.FindAll("button").Single(x => x.TextContent.Contains("загрузить из БД")).ClickAsync();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        await ResetDraft();
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить", page.Markup));
        Assert.Equal("Правка", Field<IndividualCardForSave>(page, "_card").Примечание);
        Assert.True(page.FindComponent<ClayEditorToolbar>().Instance.Modified);
        await ResetDraft();
        page.WaitForAssertion(() => Assert.False(page.FindComponent<ClayEditorToolbar>().Instance.Modified));
        Assert.NotEqual("Правка", Field<IndividualCardForSave>(page, "_card").Примечание);
        Assert.DoesNotContain("Не удалось загрузить", page.Markup);
    }

    /// <summary>Обычный сотрудник остаётся ответственным без команды изменения состава.</summary>
    [Fact]
    public async Task Audit063Natural()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Forms()]), false);
        await using var ctx = Render(out var page, users, persons, "http://localhost/Natural.aspx");
        WaitReady(ctx, page, users, persons);
        Assert.Empty(page.FindAll("button[aria-label='Выбрать ответственных'],button[aria-label='Удалить ответственного']"));
        Assert.Equal([4], Field<int[]>(page, "_responsibleIds"));
    }
}
