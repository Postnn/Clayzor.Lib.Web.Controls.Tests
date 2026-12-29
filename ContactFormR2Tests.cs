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
using Clayzor.Lib.Web.Settings;
using Clayzor.Lib.Web.DBSelect.Persons;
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

/// <summary>Компонентные проверки PE-013, PE-014, PE-023 и PE-024 на форме Contact.</summary>
public sealed class ContactFormR2Tests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public ContactFormR2Tests() => DapperColumnMapper.Initialize();

    /// <summary>PE-013: несовместимый callback отклоняется до Preview и UPDATE.</summary>
    [Fact]
    public async Task Pe013InvalidCallbackStopsSaveBeforeDml()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=13&idClient=42&return=1&control=p&callbackUrl=/wrong&personContactType=54");
        fixture.WaitReady(page);
        await page.Find("textarea").InputAsync("Правка");
        var previews = fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SELECT_PersonContactText);
        await Ok(page).ClickAsync();
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
        Assert.Equal(previews, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SELECT_PersonContactText));
        Assert.Contains("callback", Field<string>(page, "_error"), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>PE-013: обычный и DocView-результаты идут по requestId; sectionId сохраняется.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pe013SavedResultUsesRequestIdAndSection(bool docView)
    {
        var fixture = new ContactFixture();
        var suffix = docView ? "&docview=yes" : "";
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=13&idClient=42&return=1&returnFormat=items" +
            "&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&sectionId=9&personContactType=54" + suffix);
        fixture.WaitReady(page);
        await page.Find("textarea").InputAsync("Правка");
        await Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.NotNull(Field<object?>(page, "_savedValue")));
        var invocation = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal("0123456789abcdef0123456789abcdef", invocation.Arguments[0]);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(invocation.Arguments[^1]));
        Assert.Equal(JsonValueKind.Array, json.RootElement.ValueKind);
        Assert.Equal(1, json.RootElement.GetArrayLength());
        if (docView)
        {
            Assert.Contains("\u001f", json.RootElement[0].GetString());
        }
        else
        {
            Assert.Equal(9, json.RootElement[0].GetProperty("sectionId").GetInt32());
            Assert.Equal(13, json.RootElement[0].GetProperty("value").GetInt32());
        }
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.UPDATE_PersonContact));
    }

    /// <summary>PE-014: ответ A после завершённой загрузки B не заменяет модель B.</summary>
    [Fact]
    public async Task Pe014LateLoadDoesNotReplaceCurrentContact()
    {
        var fixture = new ContactFixture { DelayFirstLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=1&idClient=41&personContactType=54");
        await fixture.DelayFirstLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(
            "http://localhost/Contact.aspx?id=2&idClient=42&personContactType=54");
        var errors = ctx.Services.GetRequiredService<ClayErrorService>();
        page.Instance.GetType().GetProperty("Persons", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(page.Instance,
            new DbManager("Server=persons-b", errors, () => fixture.PersonsB));
        page.Render();
        page.WaitForAssertion(() => Assert.Equal(42, Model(page).OwnerPersonId));
        fixture.DelayFirstLoad.SetResult();
        await page.InvokeAsync(() => Task.Delay(100));
        Assert.Equal(42, Model(page).OwnerPersonId);
        Assert.Equal(2, Model(page).Id);
    }

    /// <summary>PE-014: после DELETE повторяется только доставка сохранённого результата, даже при потере ACK.</summary>
    [Fact]
    public async Task Pe014SavedDeleteOnlyRedelivers()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=13&idClient=42&return=1&returnFormat=items" +
            "&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http://localhost&personContactType=54", deliveryResult: false);
        fixture.WaitReady(page);
        var firstDelete = Delete(page).ClickAsync();
        await ConfirmDelete(fixture);
        await firstDelete.WaitAsync(TimeSpan.FromSeconds(5));
        page.WaitForAssertion(() => Assert.NotNull(Field<object?>(page, "_savedValue")));
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.DELETE_PersonContact));
        var secondDelete = page.FindAll("button").Single(x => x.TextContent.Trim() == "Повторить возврат").ClickAsync();
        if (fixture.DialogProvider.FindComponents<ConfirmDialog>().Count > 0) await ConfirmDelete(fixture);
        await secondDelete.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.DELETE_PersonContact));
        Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"].Count);
    }

    /// <summary>PE-014: получение пользователя A после подтверждения не запускает DELETE и не применяет результат к B.</summary>
    [Fact]
    public async Task Pe014DeleteUserWaitCannotContinueOnAnotherContact()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        var pending = Delete(page).ClickAsync();
        fixture.DelayUser = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await ConfirmDelete(fixture);
        await fixture.DelayUserStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await SwitchContactToB(ctx, fixture, page);
        fixture.DelayUser.SetResult();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.DELETE_PersonContact);
        Assert.DoesNotContain(fixture.PersonsB.CommandLog, sql => sql == SQLQueries.DELETE_PersonContact);
        AssertCurrentB(ctx, page, 14, 43);
    }

    /// <summary>PE-014: уже отправленный DELETE A завершается один раз без возврата или блокировки B.</summary>
    [Fact]
    public async Task Pe014InflightDeleteDoesNotReturnOrBlockAnotherContact()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        var pending = Delete(page).ClickAsync();
        fixture.DelayDelete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await ConfirmDelete(fixture);
        await fixture.DelayDeleteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await SwitchContactToB(ctx, fixture, page);
        fixture.DelayDelete.SetResult();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        var index = Assert.Single(fixture.Persons.CommandLog.Select((sql, index) => (sql, index)),
            item => item.sql == SQLQueries.DELETE_PersonContact);
        Assert.Equal(13, fixture.Persons.ParameterLog[index.index]["Id"]);
        Assert.Equal(42, fixture.Persons.ParameterLog[index.index]["ContextPersonId"]);
        Assert.DoesNotContain(fixture.PersonsB.CommandLog, sql => sql == SQLQueries.DELETE_PersonContact);
        AssertCurrentB(ctx, page, 14, 43);
    }

    /// <summary>PE-014: позднее подтверждающее чтение A не блокирует сохранение B.</summary>
    [Fact]
    public async Task Pe014LateConfirmationReadDoesNotBlockAnotherContact()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        await page.Find("textarea").InputAsync("Правка");
        fixture.DelayRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = Ok(page).ClickAsync();
        await fixture.DelayReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await SwitchContactToB(ctx, fixture, page);
        fixture.DelayRead.SetResult();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.UPDATE_PersonContact));
        Assert.DoesNotContain(fixture.PersonsB.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
        AssertCurrentB(ctx, page, 14, 43);
    }

    private const string RequestA = "0123456789abcdef0123456789abcdef";
    private const string RequestB = "fedcba9876543210fedcba9876543210";

    private static string ContactAddress(int id, int owner, string requestId) =>
        $"http://localhost/Contact.aspx?id={id}&idClient={owner}&return=1&returnFormat=items" +
        $"&requestId={requestId}&returnOrigin=http://localhost&personContactType=54";

    private static async Task SwitchContactToB(BunitContext ctx, ContactFixture fixture, IRenderedComponent<Contact> page)
    {
        var errors = ctx.Services.GetRequiredService<ClayErrorService>();
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(ContactAddress(14, 43, RequestB));
        SetConnection(page, "Persons", new DbManager("Server=persons-b", errors, () => fixture.PersonsB));
        SetConnection(page, "Users", new DbManager("Server=users-b", errors, () => fixture.UsersB));
        page.Render();
        fixture.WaitReady(page);
        await Task.CompletedTask;
    }

    private static void SetConnection(IRenderedComponent<Contact> page, string name, DbManager db) =>
        page.Instance.GetType().GetProperty(name, System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.SetValue(page.Instance, db);

    private static void AssertCurrentB(BunitContext ctx, IRenderedComponent<Contact> page, int id, int owner)
    {
        Assert.Equal(id, Model(page).Id);
        Assert.Equal(owner, Model(page).OwnerPersonId);
        Assert.False(Field<bool>(page, "_saveUncertain"));
        Assert.Null(Field<object?>(page, "_savedValue"));
        Assert.False(Field<bool>(page, "_busy"));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
    }

    /// <summary>PE-023: изменение телефона во время нормализации запрещает запись прежнего расчёта.</summary>
    [Fact]
    public async Task Pe023PhoneEditDuringNormalizationStopsSave()
    {
        var fixture = new ContactFixture { Type = 20 };
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=13&idClient=42&personContactType=20");
        fixture.WaitReady(page);
        await page.Find("textarea").InputAsync("Правка");
        fixture.DelayPhone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = Ok(page).ClickAsync();
        await fixture.DelayPhoneStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var number = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Номер");
        await number.Find("input").InputAsync("999000");
        fixture.DelayPhone.SetResult();
        await save;
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
        Assert.Contains("изменился", Field<string>(page, "_error"));
    }

    /// <summary>PE-024: поздний предпросмотр A не применяется после ввода B в том же типе 54.</summary>
    [Fact]
    public async Task Pe024LatePreviewDoesNotOverwriteNewInput()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=13&idClient=42&personContactType=54");
        fixture.WaitReady(page);
        Model(page).ContactText = "initial";
        fixture.DelayPreview = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var previewButton = page.FindComponents<ClayButton>().Single(component => component.Instance.Text == "Обновить текст контакта");
        var preview = previewButton.Find("button").ClickAsync();
        await fixture.DelayPreviewStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var other = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Другой контакт");
        await other.Find("input").InputAsync("B");
        fixture.DelayPreview.SetResult();
        await preview;
        Assert.Equal("B", Model(page).OtherContact);
        Assert.NotEqual("A", Model(page).ContactText);
    }

    /// <summary>B04-03 R5: предпросмотр после 20→54 использует текущий тип и не возвращает телефон.</summary>
    [Fact]
    public async Task B0403PreviewUsesCurrentTypeAfterDelayedPhoneToTextChange()
    {
        var fixture = new ContactFixture { Type = 20, TypeIds = [20, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        Assert.Equal("74950012345", Model(page).ContactText);
        fixture.DelayPreview = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        var transition = page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        await fixture.DelayPreviewStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(54, Model(page).ContactTypeId);
        page.WaitForAssertion(() => Assert.Contains("Другой контакт", page.Markup), TimeSpan.FromSeconds(3));
        var other = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Другой контакт");
        await other.Find("input").InputAsync("новый контакт");
        fixture.DelayPreview.SetResult();
        await transition;
        Assert.Equal("новый контакт", Model(page).OtherContact);
        Assert.DoesNotContain("74950012345", Model(page).ContactText);
        var previewButton = page.FindComponents<ClayButton>().Single(component => component.Instance.Text == "Обновить текст контакта");
        await previewButton.Find("button").ClickAsync();
        Assert.Equal("новый контакт", Model(page).ContactText);
        Assert.DoesNotContain("74950012345", Model(page).ContactText);
    }

    private static async Task ConfirmDelete(ContactFixture fixture)
    {
        var dialog = fixture.DialogProvider.FindComponent<ConfirmDialog>();
        await dialog.InvokeAsync(() => dialog.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync());
    }

    private static IElement Ok(IRenderedComponent<Contact> page) =>
        page.FindAll("button").FirstOrDefault(button => button.TextContent.Trim() == "OK")
        ?? throw new InvalidOperationException(page.Markup);
    private static IElement Delete(IRenderedComponent<Contact> page) =>
        page.FindAll("button").FirstOrDefault(button => button.TextContent.Trim() == "Удалить")
        ?? throw new InvalidOperationException(page.Markup);
    private static PersonContact Model(IRenderedComponent<Contact> page) => Field<PersonContact>(page, "_model");
    private static bool CanWrite(IRenderedComponent<Contact> page) =>
        (bool)page.Instance.GetType().GetProperty("CanWrite", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
    private static T Field<T>(IRenderedComponent<Contact> page, string name) =>
        (T)page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(page.Instance)!;

    /// <summary>B04-03: пустой справочник не создаёт адрес типа 0 и не допускает запись или вычисление.</summary>
    [Fact]
    public async Task B0403EmptyTypesBlockAddressPreviewAndSave()
    {
        var fixture = new ContactFixture { TypeIds = [] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=0&idClient=42&personContactType=54");
        fixture.WaitReady(page);
        Assert.Contains("Нет доступных типов контакта", page.Markup);
        Assert.DoesNotContain("Индекс", page.Markup);
        Assert.DoesNotContain("Другой контакт", page.Markup);
        Assert.True(Field<ClayDropDownListOptions>(page, "_typeOptions").Disabled);
        await Call(page, "SaveAsync");
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql is SQLQueries.INSERT_PersonContact or SQLQueries.UPDATE_PersonContact);
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.SELECT_PersonContactText);
    }

    /// <summary>B04-03: недоступный прежний тип не затирает реквизиты, а выбор разрешённого восстанавливает состояние.</summary>
    [Fact]
    public async Task B0403UnavailablePreviousTypePreservesRequisitesUntilExplicitChoice()
    {
        var fixture = new ContactFixture { Type = 20, TypeIds = [54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42&personContactType=20");
        fixture.WaitReady(page);
        Assert.Equal(20, Model(page).ContactTypeId);
        Assert.Equal("0012345", Model(page).PhoneNumber);
        Assert.Equal("009", Model(page).PhoneNumberAdd);
        Assert.Contains("Текущий тип контакта недоступен", page.Markup);
        await Call(page, "SaveAsync");
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
        Assert.Equal("0012345", Model(page).PhoneNumber);
        Assert.Equal("009", Model(page).PhoneNumberAdd);
        await Call(page, "ChangeType", 54);
        Assert.Equal(54, Model(page).ContactTypeId);
        Assert.True((bool)page.Instance.GetType().GetProperty("HasSelectableType", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!);
    }

    /// <summary>B04-03: один тип выбирается автоматически только для новой записи, несколько требуют явного выбора.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(54)]
    public async Task B0403SingleTypeIsSelectedWithoutFictitiousAddress(int type)
    {
        var fixture = new ContactFixture { TypeIds = [type] };
        await using var ctx = fixture.Render(out var page, $"http://localhost/Contact.aspx?id=0&idClient=42&personContactType={type}");
        fixture.WaitReady(page);
        Assert.Equal(type, Model(page).ContactTypeId);
        Assert.DoesNotContain("Индекс", page.Markup);
        Assert.Contains(type == 20 ? "Код страны" : "Другой контакт", page.Markup);
    }

    /// <summary>B04-03: несколько типов оставляют тип невыбранным и закрывают запись до явного решения.</summary>
    [Fact]
    public async Task B0403MultipleTypesRequireExplicitChoice()
    {
        var fixture = new ContactFixture { TypeIds = [20, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=0&idClient=42");
        fixture.WaitReady(page);
        Assert.Equal(0, Model(page).ContactTypeId);
        Assert.Contains("Выберите тип контакта", page.Markup);
        Assert.DoesNotContain("Индекс", page.Markup);
        await Call(page, "SaveAsync");
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql == SQLQueries.INSERT_PersonContact);
    }

    /// <summary>B04-03: поздний список типов A не заменяет уже готовый B.</summary>
    [Fact]
    public async Task B0403LateTypesDoNotReplaceCurrentContact()
    {
        var fixture = new ContactFixture { TypeIds = [20], DelayTypes = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=1&idClient=41&personContactType=20");
        await fixture.DelayTypesStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.TypeIds = [54];
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://localhost/Contact.aspx?id=2&idClient=42&personContactType=54");
        var errors = ctx.Services.GetRequiredService<ClayErrorService>();
        SetConnection(page, "Persons", new DbManager("Server=persons-b", errors, () => fixture.PersonsB));
        SetConnection(page, "Users", new DbManager("Server=users-b", errors, () => fixture.UsersB));
        page.Render();
        fixture.WaitReady(page);
        fixture.DelayTypes.SetResult();
        await page.InvokeAsync(() => Task.Delay(100));
        Assert.Equal(2, Model(page).Id);
        Assert.Equal(54, Model(page).ContactTypeId);
        Assert.Equal([54], Field<IReadOnlyList<PersonContactType>>(page, "_types").Select(item => item.Id));
    }

    /// <summary>B04-03: ошибка чтения типов не подменяется пустым справочником.</summary>
    [Fact]
    public async Task B0403TypeReadFailureIsNotEmptyOptions()
    {
        var fixture = new ContactFixture { FailTypes = true };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42&personContactType=54");
        page.WaitForAssertion(() => Assert.False(Field<bool>(page, "_busy")), TimeSpan.FromSeconds(10));
        Assert.False(Field<bool>(page, "_ready"));
        Assert.Contains("Не удалось загрузить контакт", Field<string>(page, "_error"));
        Assert.DoesNotContain("Нет доступных типов контакта", page.Markup);
        Assert.DoesNotContain(fixture.Persons.CommandLog, sql => sql is SQLQueries.INSERT_PersonContact or SQLQueries.UPDATE_PersonContact);
    }

    /// <summary>B04-03: первый выбор типа не стирает исходный personcontacttext.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(54)]
    public async Task B0403InitialTextSurvivesFirstTypeChoice(int type)
    {
        var fixture = new ContactFixture { TypeIds = [20, 54] };
        await using var ctx = fixture.Render(out var page,
            $"http://localhost/Contact.aspx?id=0&idClient=42&personcontacttext=initial%40example.test");
        fixture.WaitReady(page);
        await Call(page, "ChangeType", type);
        if (type == 20) Assert.Equal("initial@example.test", Model(page).PhoneNumber);
        else Assert.Equal("initial@example.test", Model(page).OtherContact);
    }

    /// <summary>B04-03: смена адреса на текстовый контакт не переносит старое значение до явного ввода.</summary>
    [Theory]
    [InlineData(41, "Текст контакта")]
    [InlineData(54, "Другой контакт")]
    public async Task B0403AddressChangeDoesNotWritePreviousTypeValue(int target, string label)
    {
        var fixture = new ContactFixture { Type = 1, TypeIds = [1, 41, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(target));
        Assert.Equal(target, Model(page).ContactTypeId);
        Assert.Equal("", target == 41 ? Model(page).ContactText : Model(page).OtherContact);
        await Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.False(Field<bool>(page, "_busy")), TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
        page.WaitForAssertion(() => Assert.True(page.Markup.Contains(label, StringComparison.Ordinal), page.Markup), TimeSpan.FromSeconds(3));
        var input = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == label);
        await input.Find("input").InputAsync("typed-value");
        await Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        Assert.True(index >= 0);
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(target, parameters["ContactTypeId"]);
        Assert.Equal("typed-value", parameters["OtherContact"]);
        Assert.Equal("", parameters["Address"]);
        Assert.Equal(0, parameters["CountryId"]);
        Assert.Equal("", parameters["PhoneNumber"]);
        Assert.Single(fixture.Persons.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
    }

    /// <summary>B04-03: возврат к типу восстанавливает собственный черновик без чужих значений.</summary>
    [Fact]
    public async Task B0403GroupRoundTripRestoresOwnDraft()
    {
        var fixture = new ContactFixture { Type = 54, TypeIds = [41, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        IElement Input(string label) => page.FindComponents<ClayTextBox>()
            .Single(component => component.Instance.Options?.Label == label).Find("input");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        await Input("Текст контакта").InputAsync("draft-41");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        Assert.Equal("A", Model(page).OtherContact);
        await Input("Другой контакт").InputAsync("draft-54");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        Assert.Equal("draft-41", Model(page).ContactText);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        Assert.Equal("draft-54", Model(page).OtherContact);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        await Input("Текст контакта").InputAsync("");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        Assert.Equal("", Model(page).ContactText);
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
    }

    /// <summary>B04-03: восстановленный черновик записывает только активную группу.</summary>
    [Fact]
    public async Task B0403RestoredDraftWritesOnlyActiveGroup()
    {
        var fixture = new ContactFixture { Type = 54, TypeIds = [41, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        IElement Input(string label) => page.FindComponents<ClayTextBox>()
            .Single(component => component.Instance.Options?.Label == label).Find("input");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        await Input("Текст контакта").InputAsync("draft-41");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        await Input("Другой контакт").InputAsync("draft-54");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        Assert.Equal("draft-41", Model(page).ContactText);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        Assert.Equal("draft-54", Model(page).OtherContact);
        await Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(54, parameters["ContactTypeId"]);
        Assert.Equal("draft-54", parameters["OtherContact"]);
        Assert.Equal("", parameters["Address"]);
        Assert.Equal("", parameters["Zip"]);
        Assert.Equal("", parameters["Region"]);
        Assert.Equal("", parameters["CityName"]);
        Assert.Equal("", parameters["CityNameRus"]);
        Assert.Equal(0, parameters["CountryId"]);
        Assert.Equal("", parameters["CountryPhoneCode"]);
        Assert.Equal("", parameters["CityPhoneCode"]);
        Assert.Equal("", parameters["PhoneNumber"]);
        Assert.Equal("", parameters["PhoneNumberAdd"]);
        Assert.Single(fixture.Persons.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
    }

    /// <summary>B04-03: телефон и текстовый контакт восстанавливают свои поля независимо.</summary>
    [Fact]
    public async Task B0403PhoneAndTextRoundTripsRestoreOwnFields()
    {
        var fixture = new ContactFixture { Type = 20, TypeIds = [20, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        const string country = "7", city = "921", number = "1234567", extension = "018";
        foreach (var (label, value) in new[]
        {
            ("Код страны", country), ("Код города", city), ("Номер", number), ("Добавочный", extension)
        })
            await page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == label)
                .Find("input").InputAsync(value);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        Assert.Equal("", Model(page).CountryPhoneCode);
        var other = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Другой контакт");
        await other.Find("input").InputAsync("draft-54");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(20));
        Assert.Equal(country, Model(page).CountryPhoneCode);
        Assert.Equal(city, Model(page).CityPhoneCode);
        Assert.Equal(number, Model(page).PhoneNumber);
        Assert.Equal(extension, Model(page).PhoneNumberAdd);
        await Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(20, parameters["ContactTypeId"]);
        Assert.Equal(country, parameters["CountryPhoneCode"]);
        Assert.Equal(city, parameters["CityPhoneCode"]);
        Assert.Equal(number, parameters["PhoneNumber"]);
        Assert.Equal(extension, parameters["PhoneNumberAdd"]);
        Assert.Equal("", parameters["OtherContact"]);
        Assert.Equal("", parameters["Address"]);
        Assert.Equal(0, parameters["CountryId"]);
        Assert.Single(fixture.Persons.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
    }

    /// <summary>B04-03 R5: типы одной текстовой группы не разделяют черновики.</summary>
    [Fact]
    public async Task B0403SameTextGroupRestoresOnlySelectedTypeDraft()
    {
        var fixture = new ContactFixture { Type = 54, TypeIds = [40, 41, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        IElement Input() => page.FindComponents<ClayTextBox>()
            .Single(component => component.Instance.Options?.Label == "Текст контакта").Find("input");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(40));
        await Input().InputAsync("a@example.test");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        Assert.Equal("", Model(page).ContactText);
        Assert.False(Ok(page).HasAttribute("disabled"));
        await Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.False(Field<bool>(page, "_busy")), TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
        await Input().InputAsync("b@example.test");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(40));
        Assert.Equal("a@example.test", Model(page).ContactText);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        Assert.Equal("b@example.test", Model(page).ContactText);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(40));
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Применить").ClickAsync();
        page.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(40, parameters["ContactTypeId"]);
        Assert.Equal("a@example.test", parameters["OtherContact"]);
        var secondFixture = new ContactFixture { Type = 54, TypeIds = [40, 41, 54] };
        await using var secondCtx = secondFixture.Render(out var secondPage, "http://localhost/Contact.aspx?id=13&idClient=42");
        secondFixture.WaitReady(secondPage);
        var secondSelector = secondPage.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        await secondPage.InvokeAsync(() => secondSelector.Instance.ValueChanged.InvokeAsync(41));
        await secondPage.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Текст контакта")
            .Find("input").InputAsync("b@example.test");
        await secondPage.FindAll("button").Single(button => button.TextContent.Trim() == "Применить").ClickAsync();
        secondPage.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, secondFixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var secondIndex = secondFixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        parameters = secondFixture.Persons.ParameterLog[secondIndex];
        Assert.Equal(41, parameters["ContactTypeId"]);
        Assert.Equal("b@example.test", parameters["OtherContact"]);
        Assert.Single(secondFixture.Persons.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
    }

    /// <summary>B04-03 R5: типы телефона восстанавливают только собственные поля.</summary>
    [Fact]
    public async Task B0403SamePhoneGroupRestoresOnlySelectedTypeDraft()
    {
        var fixture = new ContactFixture { Type = 54, TypeIds = [20, 21, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        async Task Fill(string label, string value) => await page.FindComponents<ClayTextBox>()
            .Single(component => component.Instance.Options?.Label == label).Find("input").InputAsync(value);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(20));
        await Fill("Код страны", "7");
        await Fill("Код города", "921");
        await Fill("Номер", "1234567");
        await Fill("Добавочный", "018");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(21));
        Assert.Equal("", Model(page).CountryPhoneCode);
        Assert.Equal("", Model(page).CityPhoneCode);
        Assert.Equal("", Model(page).PhoneNumber);
        Assert.False(Ok(page).HasAttribute("disabled"));
        await Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.False(Field<bool>(page, "_busy")), TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
        await Fill("Код страны", "7");
        await Fill("Код города", "812");
        await Fill("Номер", "7654321");
        await Fill("Добавочный", "019");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(20));
        Assert.Equal("921", Model(page).CityPhoneCode);
        Assert.Equal("1234567", Model(page).PhoneNumber);
        Assert.Equal("018", Model(page).PhoneNumberAdd);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(21));
        Assert.Equal("812", Model(page).CityPhoneCode);
        Assert.Equal("7654321", Model(page).PhoneNumber);
        Assert.Equal("019", Model(page).PhoneNumberAdd);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Применить").ClickAsync();
        page.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(21, parameters["ContactTypeId"]);
        Assert.Equal("812", parameters["CityPhoneCode"]);
        Assert.Equal("7654321", parameters["PhoneNumber"]);
        Assert.Equal("019", parameters["PhoneNumberAdd"]);
        var secondFixture = new ContactFixture { Type = 54, TypeIds = [20, 21, 54] };
        await using var secondCtx = secondFixture.Render(out var secondPage, "http://localhost/Contact.aspx?id=13&idClient=42");
        secondFixture.WaitReady(secondPage);
        var secondSelector = secondPage.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        await secondPage.InvokeAsync(() => secondSelector.Instance.ValueChanged.InvokeAsync(20));
        async Task FillSecond(string label, string value) => await secondPage.FindComponents<ClayTextBox>()
            .Single(component => component.Instance.Options?.Label == label).Find("input").InputAsync(value);
        await FillSecond("Код страны", "7");
        await FillSecond("Код города", "921");
        await FillSecond("Номер", "1234567");
        await FillSecond("Добавочный", "018");
        await secondPage.FindAll("button").Single(button => button.TextContent.Trim() == "Применить").ClickAsync();
        secondPage.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, secondFixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var secondIndex = secondFixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        parameters = secondFixture.Persons.ParameterLog[secondIndex];
        Assert.Equal(20, parameters["ContactTypeId"]);
        Assert.Equal("921", parameters["CityPhoneCode"]);
        Assert.Equal("1234567", parameters["PhoneNumber"]);
        Assert.Equal("018", parameters["PhoneNumberAdd"]);
        Assert.Single(secondFixture.Persons.CommandLog, sql => sql == SQLQueries.UPDATE_PersonContact);
    }

    /// <summary>B04-03 R6: разрешённые адресные типы хранят независимые черновики.</summary>
    [Fact]
    public async Task B0403AddressTypesRestoreOwnDrafts()
    {
        var fixture = new ContactFixture { Type = 54, TypeIds = [1, 13, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        async Task Fill(string label, string value) => await page.FindComponents<ClayTextBox>()
            .Single(component => component.Instance.Options?.Label == label).Find("input").InputAsync(value);
        async Task FillAddress(string suffix) {
            var country = page.FindComponents<ClaySelect<PersonFilterLookup, int?>>()
                .Single(component => component.Instance.Options?.Label == "Страна");
            await page.InvokeAsync(() => country.Instance.ValueChanged.InvokeAsync(1));
            await Fill("Индекс", $"19000{suffix}");
            await Fill("Регион", $"Регион {suffix}");
            await Fill("Город", $"Город {suffix}");
            await Fill("Город на русском", $"Город RU {suffix}");
            await Fill("Адрес", $"Адрес {suffix}");
        }
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(1));
        await FillAddress("A");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(13));
        Assert.Equal("", Model(page).Zip);
        Assert.Equal("", Model(page).Region);
        Assert.Equal("", Model(page).CityName);
        Assert.Equal("", Model(page).Address);
        Assert.Null(Model(page).CountryId);
        await FillAddress("B");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(1));
        Assert.Equal("19000A", Model(page).Zip);
        Assert.Equal("Регион A", Model(page).Region);
        Assert.Equal("Город A", Model(page).CityName);
        Assert.Equal("Город RU A", Model(page).CityNameRus);
        Assert.Equal("Адрес A", Model(page).Address);
        Assert.Equal(1, Model(page).CountryId);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Применить").ClickAsync();
        page.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(1, parameters["ContactTypeId"]);
        Assert.Equal(1, parameters["CountryId"]);
        Assert.Equal("19000A", parameters["Zip"]);
        Assert.Equal("Регион A", parameters["Region"]);
        Assert.Equal("Город A", parameters["CityName"]);
        Assert.Equal("Город RU A", parameters["CityNameRus"]);
        Assert.Equal("Адрес A", parameters["Address"]);
    }

    /// <summary>B04-03 R6: телефонный предпросмотр типа 21 форматирует текущий номер.</summary>
    [Fact]
    public async Task B0403PhoneType21PreviewUsesPhoneFormatting()
    {
        var fixture = new ContactFixture { Type = 54, TypeIds = [21, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idClient=42");
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(21));
        Assert.Equal("", Model(page).ContactText);
        async Task Fill(string label, string value) => await page.FindComponents<ClayTextBox>()
            .Single(component => component.Instance.Options?.Label == label).Find("input").InputAsync(value);
        await Fill("Код страны", "7");
        await Fill("Код города", "495");
        await Fill("Номер", "12345");
        var preview = page.FindComponents<ClayButton>().Single(component => component.Instance.Text == "Обновить текст контакта");
        await preview.Find("button").ClickAsync();
        Assert.Equal("749512345", Model(page).ContactText);
        Assert.Equal("12345", Model(page).PhoneNumber);
        Assert.Equal(21, Model(page).ContactTypeId);
        page.WaitForAssertion(() => Assert.Contains("749512345", page.Markup), TimeSpan.FromSeconds(3));
        var index = fixture.Persons.CommandLog.LastIndexOf(SQLQueries.SELECT_PersonContactText);
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(21, parameters["ContactTypeId"]);
        Assert.Equal("7", parameters["CountryPhoneCode"]);
        Assert.Equal("495", parameters["CityPhoneCode"]);
        Assert.Equal("12345", parameters["PhoneNumber"]);
    }

    /// <summary>B04-03: Обновить при невыбранном типе не требует страну скрытого адреса и сохраняет ввод.</summary>
    [Fact]
    public async Task B0403RefreshWithoutTypeSkipsHiddenAddressValidation()
    {
        var fixture = new ContactFixture { TypeIds = [20, 54] };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=0&idClient=42");
        fixture.WaitReady(page);
        await page.Find("textarea").InputAsync("черновик");
        var reads = fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SELECT_PersonContact);
        var toolbar = page.FindComponent<ClayEditorToolbar>();
        await toolbar.FindAll("button").Single(button => button.TextContent.Trim() == "Обновить").ClickAsync();
        Assert.Contains("Укажите тип контакта", Field<string>(page, "_error"));
        Assert.DoesNotContain("страну", Field<string>(page, "_error"));
        Assert.Equal("черновик", Model(page).Comment);
        Assert.Equal(reads, fixture.Persons.CommandLog.Count(sql => sql == SQLQueries.SELECT_PersonContact));
        Assert.DoesNotContain(SQLQueries.INSERT_PersonContact, fixture.Persons.CommandLog);
    }

    /// <summary>B04-03: URL-фильтры типов и категорий доходят до SQL без расширения.</summary>
    [Fact]
    public async Task B0403TypeAndCategoryFiltersReachSql()
    {
        var fixture = new ContactFixture { TypeIds = [20, 54] };
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=0&idClient=42&personContactType=20,54&personContactCategor=3");
        fixture.WaitReady(page);
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.SELECT_PersonContactTypes);
        Assert.True(index >= 0);
        Assert.Equal("<r><p id=\"20\"/><p id=\"54\"/></r>", fixture.Persons.ParameterLog[index]["TypeIdsXml"]);
        Assert.Equal("<r><p id=\"3\"/></r>", fixture.Persons.ParameterLog[index]["CategoryIdsXml"]);
    }

    private static Task Call(IRenderedComponent<Contact> page, string name, params object[] arguments) =>
        (Task)page.Instance.GetType().GetMethod(name, System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.Invoke(page.Instance, arguments)!;

    private sealed class ContactFixture
    {
        internal int Level = 4;
        internal int EmployeeId = 4;
        internal int Author = 4;
        internal bool Granted = true;
        internal bool Linked;
        internal bool FailPreview;
        internal int Type { get; init; } = 54;
        internal int[]? TypeIds { get; set; }
        internal bool FailTypes { get; set; }
        internal TaskCompletionSource? DelayTypes { get; set; }
        internal readonly TaskCompletionSource DelayTypesStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool FailConfirmRead { get; set; }
        internal TaskCompletionSource? DelayFirstLoad { get; init; }
        internal readonly TaskCompletionSource DelayFirstLoadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? DelayPreview { get; set; }
        internal readonly TaskCompletionSource DelayPreviewStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? DelayPhone { get; set; }
        internal readonly TaskCompletionSource DelayPhoneStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? DelayResetPhone { get; set; }
        internal readonly TaskCompletionSource DelayResetPhoneStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? DelayUser { get; set; }
        internal readonly TaskCompletionSource DelayUserStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? DelayDelete { get; set; }
        internal readonly TaskCompletionSource DelayDeleteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? DelayRead { get; set; }
        internal readonly TaskCompletionSource DelayReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ScriptedConnection Users { get; }
        internal ScriptedConnection UsersB { get; }
        internal ScriptedConnection Persons { get; }
        internal ScriptedConnection PersonsB { get; }
        internal IRenderedComponent<MudDialogProvider> DialogProvider { get; private set; } = null!;
        private bool _previewDelayed;
        private bool _phoneDelayed;
        private bool _userDelayed;
        private bool _deleteDelayed;
        private bool _readDelayed;
        private bool _typesDelayed;

        internal ContactFixture()
        {
            Users = new ScriptedConnection(new(), false) { Respond = UserResponse };
            UsersB = new ScriptedConnection(new(), false) { Respond = UserResponse };
            Persons = new ScriptedConnection(new(), false) { Respond = PersonResponse };
            PersonsB = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        }

        internal BunitContext Render(out IRenderedComponent<Contact> page, string address, bool deliveryResult = true)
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
                new Dictionary<string, string?> { ["URI_area_search"] = "https://example.test/Area.aspx?x=1" }).Build());
            ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
            ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
            var navigation = new FakeNavigationManager();
            navigation.NavigateTo(address);
            ctx.Services.AddSingleton<NavigationManager>(navigation);
            var personDb = new DbManager("Server=persons", errors, () => Persons);
            var userDb = new DbManager("Server=users", errors, () => Users);
            ctx.Services.AddKeyedSingleton("DS_person", personDb);
            ctx.Services.AddKeyedSingleton("DS_user", userDb);
            ctx.Services.AddKeyedSingleton("country", new PersonFilterLookupDataSource(userDb, PersonFilterLookupKind.Country));
            ctx.Services.AddScoped<PersonSaveOperationSession>();
            DialogProvider = ctx.Render<MudDialogProvider>();
            page = ctx.Render<Contact>();
            return ctx;
        }

        internal void WaitReady(IRenderedComponent<Contact> page)
        {
            page.WaitForAssertion(() => Assert.True(!Field<bool>(page, "_busy") && Field<bool>(page, "_ready"),
                $"Ошибка: {Field<string?>(page, "_error")}\n{string.Join("\n", Persons.CommandLog)}"), TimeSpan.FromSeconds(10));
            page.Render();
        }

        private ScriptEntry UserResponse(DbCommand command)
        {
            if (command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
            {
                var row = Script.Row(("КодСотрудника", EmployeeId), ("Сотрудник", "Оператор"),
                    ("Employee", "Operator"), ("КодЛицаЗаказчика", 1));
                if (DelayUser is { } delay && !_userDelayed)
                {
                    _userDelayed = true;
                    return new ScriptEntry { Rows = [row], Started = DelayUserStarted, Release = delay, IgnoreCancellation = true };
                }
                return Script.Rows(row);
            }
            if (command.CommandText == SQLQueries.SELECT_PersonPhoneCode)
                return Script.Rows(Script.Row(("Value", Equals(1, command.Parameters.Cast<DbParameter>()
                    .Single(p => p.ParameterName == "Full").Value) ? "7812" : "812")));
            if (command.CommandText == SQLQueries.SELECT_PersonPhoneArea)
            {
                if (FailNextPhoneRead && Convert.ToString(command.Parameters.Cast<DbParameter>()
                    .Single(parameter => parameter.ParameterName == "Phone").Value) == "12345")
                {
                    FailNextPhoneRead = false;
                    return new ScriptEntry
                    {
                        Exception = SqlExceptionFactory.Create(-2, "timeout"), Started = DelayResetPhoneStarted,
                        Release = DelayResetPhone, IgnoreCancellation = true
                    };
                }
                if (DelayPhone is { } delay && !_phoneDelayed)
                {
                    _phoneDelayed = true;
                    return new ScriptEntry { Rows = [], Started = DelayPhoneStarted, Release = delay, IgnoreCancellation = true };
                }
                return Script.Rows(Script.Row(("CountryCode", "7"), ("CityCode", "812"),
                    ("CityCodeLength", 3), ("Direction", "Направление 812")));
            }
            return Script.Rows();
        }

        internal bool FailNextPhoneRead;
        internal bool FailNextContactRead;
        private ScriptEntry PersonResponse(DbCommand command)
        {
            if (FailNextContactRead && command.CommandText == SQLQueries.SELECT_PersonContact)
            {
                FailNextContactRead = false;
                return Script.Error(SqlExceptionFactory.Create(-2, "timeout"));
            }
            if (command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot)
                return Script.Rows(Script.Row(("PersonId", 42), ("PersonType", 1), ("AccessLevel", Level), ("Verified", false)));
            if (command.CommandText == SQLQueries.SELECT_PersonContactTypes)
            {
                if (FailTypes) return Script.Error(SqlExceptionFactory.Create(-2, "types timeout"));
                Dictionary<string, object?>[] rows = (TypeIds ?? [Type])
                    .Select(id => Script.Row(("Id", id), ("Name", $"Контакт {id}"), ("Category", 1))).ToArray();
                if (DelayTypes is { } delay && !_typesDelayed)
                {
                    _typesDelayed = true;
                    return new ScriptEntry { Rows = rows.ToList(), Started = DelayTypesStarted, Release = delay, IgnoreCancellation = true };
                }
                return Script.Rows(rows);
            }
            if (command.CommandText == SQLQueries.SELECT_PersonContact)
            {
                var id = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "Id").Value);
                var owner = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "ContextPersonId").Value);
                if (FailConfirmRead)
                {
                    FailConfirmRead = false;
                    return Script.Error(SqlExceptionFactory.Create(207, "fixture"));
                }
                if (id == 98) return Script.Rows();
                if (id == 1 && DelayFirstLoad is { } delay)
                    return new ScriptEntry { Rows = [Row(1, 41)], Started = DelayFirstLoadStarted, Release = delay, IgnoreCancellation = true };
                if (DelayRead is { } readDelay && !_readDelayed)
                {
                    _readDelayed = true;
                    return new ScriptEntry { Rows = [Row(id, owner)], Started = DelayReadStarted, Release = readDelay, IgnoreCancellation = true };
                }
                if (Linked && owner == 0)
                    owner = command.CommandText.Contains("WHEN @ContextPersonId=0 THEN l.КодЛицаРодителя") ? 7 : 42;
                if (Linked && owner is not (7 or 42)) return Script.Rows();
                var row = Row(id, owner);
                row["ChangedBy"] = Author;
                row["SectionGranted"] = Granted;
                row["AccessLevel"] = Level;
                if (Linked)
                {
                    row["PersonId"] = null;
                    row["PersonLinkId"] = 5;
                    row["OwnerPersonType"] = owner == 7 ? 1 : 2;
                }
                return Script.Rows(row);
            }
            if (command.CommandText == SQLQueries.SELECT_PersonContactText)
            {
                if (FailPreview) return Script.Error(SqlExceptionFactory.Create(-2, "timeout"));
                var contactType = Convert.ToInt32(command.Parameters.Cast<DbParameter>()
                    .Single(parameter => parameter.ParameterName == "ContactTypeId").Value);
                var text = contactType is 20 or 21
                    ? string.Concat(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "CountryPhoneCode").Value,
                        command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "CityPhoneCode").Value,
                        command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PhoneNumber").Value)
                    : Convert.ToString(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "OtherContact").Value) ?? "";
                if (DelayPreview is { } delay && !_previewDelayed)
                {
                    _previewDelayed = true;
                    return new ScriptEntry { Rows = [Script.Row(("Value", text))], Started = DelayPreviewStarted,
                        Release = delay, IgnoreCancellation = true };
                }
                return Script.Rows(Script.Row(("Value", text)));
            }
            if (command.CommandText == SQLQueries.DELETE_PersonContact && DelayDelete is { } deleteDelay && !_deleteDelayed)
            {
                _deleteDelayed = true;
                return new ScriptEntry { AffectedRows = 1, Started = DelayDeleteStarted, Release = deleteDelay, IgnoreCancellation = true };
            }
            if (command.CommandText is SQLQueries.UPDATE_PersonContact or SQLQueries.DELETE_PersonContact)
                return new ScriptEntry { AffectedRows = 1 };
            if (command.CommandText == SQLQueries.INSERT_PersonContact) return Script.Rows(Script.Row(("Value", 13)));
            return Script.Rows();
        }

        private Dictionary<string, object?> Row(int id, int owner) => Script.Row(
            ("Id", id), ("PersonId", owner), ("PersonLinkId", null), ("ContactTypeId", Type),
            ("ContactText", Type == 54 ? "A" : "74950012345"), ("ContactTextRL", ""),
            ("CountryId", null), ("Zip", ""), ("Region", ""), ("CityName", ""), ("CityNameRus", ""), ("Address", ""),
            ("CountryPhoneCode", "7"), ("CityPhoneCode", "495"), ("PhoneNumber", "0012345"),
            ("PhoneNumberAdd", "009"), ("PhoneNumberCorporative", ""), ("OtherContact", "A"), ("Comment", ""),
            ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1)), ("OwnerPersonId", owner),
            ("OwnerPersonType", 2), ("AccessLevel", 4), ("SectionGranted", true));
    }

    /// <summary>Отказ следующей загрузки не оставляет доступной предыдущую карточку.</summary>
    [Fact]
    public async Task Pe035MissingContactClearsPrevious()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(ContactAddress(98, 42, RequestB));
        page.Render();
        page.WaitForAssertion(() => Assert.Contains("не найден", Field<string>(page, "_error")));
        Assert.False(Field<bool>(page, "_ready"));
        Assert.Null(Field<object?>(page, "_model"));
    }

    /// <summary>Поля появляются после отложенного чтения без ручного Render.</summary>
    [Fact]
    public async Task Pe038InitialContact()
    {
        var fixture = new ContactFixture { DelayFirstLoad = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var ctx = fixture.Render(out var page, ContactAddress(1, 41, RequestA));
        await fixture.DelayFirstLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.DelayFirstLoad.SetResult();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("input")), TimeSpan.FromSeconds(3));
    }

    /// <summary>Отмена подтверждения не вызывает изменение или доставку.</summary>
    [Fact]
    public async Task Pe008CancelDelete()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        var deleting = Delete(page).ClickAsync();
        var dialog = fixture.DialogProvider.WaitForComponent<Clayzor.Lib.Web.Controls.Components.ConfirmDialog>();
        await dialog.FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
        await deleting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(SQLQueries.DELETE_PersonContact, fixture.Persons.CommandLog);
        Assert.Equal(0, fixture.Persons.CommittedTransactions);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(13, Model(page).Id);
    }

    /// <summary>Ввод добавочного до окончания нормализации не теряется.</summary>
    [Fact]
    public async Task Pe009ExtensionDuringWait()
    {
        var fixture = new ContactFixture { Type = 20 };
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=13&idClient=42&personContactType=20");
        fixture.WaitReady(page);
        await page.Find("textarea").InputAsync("Правка");
        fixture.DelayPhone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = Ok(page).ClickAsync();
        await fixture.DelayPhoneStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var extension = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options?.Label == "Добавочный");
        try { await extension.Find("input").InputAsync("017"); }
        finally { fixture.DelayPhone.SetResult(); }
        await save.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("017", Model(page).PhoneNumberAdd);
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
        await Ok(page).ClickAsync();
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        Assert.True(index > 0);
        Assert.Equal("017", fixture.Persons.ParameterLog[index]["PhoneNumberAdd"]);
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.UPDATE_PersonContact);
    }

    /// <summary>Принятие города и смена страны в ожидании выбора.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe055City(bool changeCountry)
    {
        var fixture = new ContactFixture { Type = 20 };
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=13&idClient=42&personContactType=20");
        fixture.WaitReady(page);
        var pending = page.Find("button[aria-label='Выбрать код города']").ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(call.Arguments[0]!.ToString()!).Query);
        Assert.Equal("72", query["clid"].ToString());
        Assert.Equal("27", query["TELCODECOUNTRY"].ToString());
        Assert.Equal("1495", query["_TELCODEINCOUNTRY"].ToString());
        if (changeCountry)
            await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Код страны").Find("input").InputAsync("8");
        var key = call.Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var value = JsonDocument.Parse("[{\"value\":42,\"label\":\"Город\"}]").RootElement.Clone();
        var decision = await service.ApplyAsync(key, 1, value);
        Assert.Equal(changeCountry ? "Stale" : "Accepted", decision);
        if (changeCountry) await service.CancelAsync(key);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(changeCountry ? "495" : "812", Model(page).CityPhoneCode);
        if (!changeCountry) Assert.Contains("Направление 812", page.Markup);
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
    }

    /// <summary>Текст формируется автоматически по текущему вводу, без команды сохранения.</summary>
    [Fact]
    public async Task Pe055AutoPreview()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        var other = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Другой контакт");
        await other.Find("input").InputAsync("Проверка");
        page.WaitForAssertion(() => Assert.Equal("Проверка", Model(page).ContactText), TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
    }

    /// <summary>Без страны справочник возвращает полный код, разделённый при нормализации.</summary>
    [Fact]
    public async Task Pe055FullCode()
    {
        var fixture = new ContactFixture { Type = 20 };
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?id=13&idClient=42&personContactType=20");
        fixture.WaitReady(page);
        Task Change(string label, string value) =>
            page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == label).Find("input").InputAsync(value);
        await Change("Код страны", "");
        await Change("Код города", "");
        await Change("Номер", "001");
        var pending = page.Find("button[aria-label='Выбрать код города']").ClickAsync();
        var key = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]).Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var value = JsonDocument.Parse("[{\"value\":42,\"label\":\"Город\"}]").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(key, 1, value));
        await pending;
        Assert.Equal("7", Model(page).CountryPhoneCode);
        Assert.Equal("812", Model(page).CityPhoneCode);
        Assert.Equal("001", Model(page).PhoneNumber);
        await Change("Добавочный", "017");
        Assert.Contains("Направление 812", page.Markup);
        await Change("Номер", "002");
        page.WaitForAssertion(() => Assert.Contains("Направление 812", page.Markup), TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
    }

    /// <summary>Отмена контакта сохраняет ввод до решения пользователя. Обновление не читает данные.</summary>
    [Fact]
    public async Task Pe059Contact()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        var toolbar = page.FindComponent<ClayEditorToolbar>();
        Assert.True(toolbar.FindAll("button")[0].HasAttribute("disabled"));
        var other = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Другой контакт");
        await other.Find("input").InputAsync("Правка");
        var reads = fixture.Persons.CommandLog.Count(x => x == SQLQueries.SELECT_PersonContact);
        await toolbar.FindAll("button").Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
        Assert.Equal(reads, fixture.Persons.CommandLog.Count(x => x == SQLQueries.SELECT_PersonContact));
        Assert.Equal("Правка", Model(page).OtherContact);
        var pending = toolbar.FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
        var dialog = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
        await dialog.FindAll("button").First(x => x.TextContent.Contains("Продолжить")).ClickAsync();
        await pending;
        Assert.Equal("Правка", Model(page).OtherContact);
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
    }

    /// <summary>Возврат к исходному значению до автопредпросмотра снимает признак изменения.</summary>
    [Fact]
    public async Task Pe059RestoredInput()
    {
        var fixture = new ContactFixture();
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        var other = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Другой контакт");
        await other.Find("input").InputAsync("Изменение");
        page.WaitForAssertion(() => Assert.Equal("Изменение", Model(page).ContactText), TimeSpan.FromSeconds(3));
        await other.Find("input").InputAsync("A");
        Assert.True(page.FindComponent<ClayEditorToolbar>().FindAll("button")[0].HasAttribute("disabled"));
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
    }

    /// <summary>После подтверждённого INSERT повторное чтение выполняется по постоянному ID без второй записи.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe059RetryContactRead(bool close)
    {
        var fixture = new ContactFixture { FailConfirmRead = true };
        await using var ctx = fixture.Render(out var page, ContactAddress(0, 42, RequestA));
        fixture.WaitReady(page);
        var other = page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Другой контакт");
        await other.Find("input").InputAsync("Ввод");
        await page.FindAll("button").Single(x => x.TextContent.Trim() == (close ? "OK" : "Применить")).ClickAsync();
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.INSERT_PersonContact);
        Assert.True(Ok(page).HasAttribute("disabled"));
        await page.FindAll("button").Single(x => x.TextContent.Trim() == "Повторить чтение").ClickAsync();
        page.WaitForAssertion(() => Assert.Equal(13, Model(page).Id));
        Assert.Contains("id=13", ctx.Services.GetRequiredService<NavigationManager>().Uri);
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.INSERT_PersonContact);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        var retry = page.FindAll("button").Single(button => button.TextContent.Trim() == "Вернуть сохранённый контакт");
        await retry.ClickAsync();
        var delivery = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(RequestA, delivery.Arguments[0]);
        Assert.Equal(13, JsonSerializer.SerializeToElement(delivery.Arguments[^1])[0].GetProperty("value").GetInt32());
        Assert.Single(fixture.Persons.CommandLog, x => x == SQLQueries.INSERT_PersonContact);
    }

    /// <summary>Ошибка назначена чтению при сбросе и не может быть потреблена отложенным предпросмотром.</summary>
    [Fact]
    public async Task Audit059Contact()
    {
        var fixture = new ContactFixture { TypeIds = [41, 54] };
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        var typeSelector = page.FindComponent<ClayDropDownList<PersonContactType, int?>>();
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Текст контакта").Find("input").InputAsync("отменено");
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Другой контакт").Find("input").InputAsync("Правка");
        var reads = fixture.Persons.CommandLog.Count(x => x == SQLQueries.SELECT_PersonContact);
        async Task ResetDraft(bool fail)
        {
            fixture.FailNextContactRead = fail;
            var pending = page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
            var dialog = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
            await dialog.FindAll("button").Single(x => x.TextContent.Contains("загрузить из БД")).ClickAsync();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        await ResetDraft(true);
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить", page.Markup));
        Assert.False(fixture.FailNextContactRead);
        Assert.Equal(reads + 1, fixture.Persons.CommandLog.Count(x => x == SQLQueries.SELECT_PersonContact));
        Assert.Equal("Правка", page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Другой контакт").Instance.Value);
        Assert.True(page.FindComponent<ClayEditorToolbar>().Instance.Modified);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        Assert.Equal("отменено", Model(page).ContactText);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(54));
        await ResetDraft(false);
        page.WaitForAssertion(() => Assert.False(page.FindComponent<ClayEditorToolbar>().Instance.Modified));
        Assert.Equal(reads + 2, fixture.Persons.CommandLog.Count(x => x == SQLQueries.SELECT_PersonContact));
        Assert.NotEqual("Правка", page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Другой контакт").Instance.Value);
        Assert.DoesNotContain("Не удалось загрузить", page.Markup);
        await page.InvokeAsync(() => typeSelector.Instance.ValueChanged.InvokeAsync(41));
        Assert.Equal("", Model(page).ContactText);
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Текст контакта").Find("input").InputAsync("после сброса");
        await Ok(page).ClickAsync();
        page.WaitForAssertion(() => Assert.Contains(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog), TimeSpan.FromSeconds(3));
        var index = fixture.Persons.CommandLog.IndexOf(SQLQueries.UPDATE_PersonContact);
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(41, parameters["ContactTypeId"]);
        Assert.Equal("после сброса", parameters["OtherContact"]);
        Assert.NotEqual("отменено", parameters["OtherContact"]);
    }

    /// <summary>Новый уровень доступа действует до нормализации; временная ошибка не возвращает прежние права или ввод.</summary>
    [Theory]
    [InlineData(4, 4, true)]
    [InlineData(1, 4, false)]
    [InlineData(0, 4, false)]
    [InlineData(4, 5, false)]
    public async Task Audit059ContactAccessBeforeNormalization(int level, int employeeId, bool sameEditor)
    {
        var fixture = new ContactFixture { Type = 20 };
        await using var ctx = fixture.Render(out var page,
            "http://localhost/Contact.aspx?idClient=42&personContactType=20&personContactText=12345");
        fixture.WaitReady(page);
        await page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Номер").Find("input").InputAsync("7777777");
        fixture.Level = level;
        fixture.EmployeeId = employeeId;
        fixture.DelayResetPhone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.FailNextPhoneRead = true;
        var pending = page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync();
        var dialog = fixture.DialogProvider.WaitForComponent<ClayEditorCancelDialog>();
        await dialog.FindAll("button").Single(x => x.TextContent.Contains("Вернуть исходные значения")).ClickAsync();
        try
        {
            await fixture.DelayResetPhoneStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(level, Model(page).AccessLevel);
            if (level < 2) Assert.False(CanWrite(page));
        }
        finally
        {
            fixture.DelayResetPhone.SetResult();
        }
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить", page.Markup));
        Assert.False(fixture.FailNextPhoneRead);
        Assert.Equal(sameEditor, Field<bool>(page, "_ready"));
        Assert.Equal(sameEditor, CanWrite(page));
        if (sameEditor)
        {
            Assert.Equal("7777777", Model(page).PhoneNumber);
            Assert.Equal("7777777", page.FindComponents<ClayTextBox>().Single(x => x.Instance.Options.Label == "Номер").Instance.Value);
            Assert.True(page.FindComponent<ClayEditorToolbar>().Instance.Modified);
        }
        else
        {
            Assert.Empty(page.FindComponents<ClayTextBox>());
            Assert.True(Ok(page).HasAttribute("disabled"));
            await Ok(page).ClickAsync();
            await page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
            page.WaitForAssertion(() => Assert.False(Field<bool>(page, "_busy")));
            Assert.Equal(level >= 2, CanWrite(page));
            Assert.Equal("7", Model(page).CountryPhoneCode);
            Assert.NotEqual("7777777", Model(page).PhoneNumber);
        }
        Assert.DoesNotContain(fixture.Persons.CommandLog, x => x is SQLQueries.INSERT_PersonContact or SQLQueries.UPDATE_PersonContact or SQLQueries.DELETE_PersonContact);
    }

    /// <summary>Прямая ссылка не даёт прав через подставленный sectionId.</summary>
    [Theory]
    [InlineData(2, 9, false, false)]
    [InlineData(3, 9, true, true)]
    [InlineData(1, 4, false, true)]
    [InlineData(2, 4, false, true)]
    [InlineData(1, 9, true, false)]
    public async Task Audit064Direct(int level, int author, bool granted, bool allowed)
    {
        var fixture = new ContactFixture { Level = level, Author = author, Granted = granted };
        await using var ctx = fixture.Render(out var page, "http://localhost/Contact.aspx?id=13&idclient=42&sectionId=777");
        fixture.WaitReady(page);
        Assert.Equal(!allowed, page.Find("[data-clay-edit-scope]").HasAttribute("inert"));
        Assert.Equal(level >= 2 && granted, page.FindAll("button").Any(b => b.TextContent.Trim() == "Удалить"));
    }

    /// <summary>При снятии связи редактор передаёт выбранного владельца в запись прямого контакта.</summary>
    [Theory]
    [InlineData(0, 7, 1)]
    [InlineData(7, 7, 1)]
    [InlineData(42, 42, 2)]
    public async Task Audit065Detach(int context, int expected, int type)
    {
        var fixture = new ContactFixture { Linked = true };
        var address = ContactAddress(13, context, RequestA);
        if (context == 0) address = System.Text.RegularExpressions.Regex.Replace(address, "&idclient=0", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        await using var ctx = fixture.Render(out var page, address);
        fixture.WaitReady(page);
        Assert.Equal(expected, Model(page).OwnerPersonId);
        var select = page.FindComponent<Clayzor.Lib.Web.Controls.Components.Select.ClaySelect<PersonLinkLookup, int?>>();
        await select.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(null));
        Assert.Equal(expected, Model(page).PersonId);
        await Ok(page).ClickAsync();
        var index = Assert.Single(fixture.Persons.CommandLog.Select((sql, i) => (sql, i)),
            x => x.sql == SQLQueries.UPDATE_PersonContact).i;
        var parameters = fixture.Persons.ParameterLog[index];
        Assert.Equal(expected, parameters["PersonId"]);
        Assert.Equal(expected, parameters["ContextPersonId"]);
        Assert.Equal(type, parameters["OwnerType"]);
        Assert.True(parameters["PersonLinkId"] is null or DBNull);
    }

    /// <summary>Успешная проверка отзыва прав важнее сбоя последующего предпросмотра.</summary>
    [Fact]
    public async Task Audit064RevokedBeforePreview()
    {
        var fixture = new ContactFixture { Author = 9, Level = 3 };
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 42, RequestA));
        fixture.WaitReady(page);
        fixture.Level = 2;
        fixture.Granted = false;
        fixture.FailPreview = true;
        await page.FindComponent<ClayEditorToolbar>().FindAll("button").Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
        Assert.Empty(page.FindAll("[data-clay-edit-scope]:not([inert])"));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Trim() == "Удалить");
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
    }

    /// <summary>Сторонний адресат не получает связанную запись или доступ к командам записи.</summary>
    [Fact]
    public async Task Audit065ForeignContext()
    {
        var fixture = new ContactFixture { Linked = true };
        await using var ctx = fixture.Render(out var page, ContactAddress(13, 99, RequestA));
        page.WaitForAssertion(() => Assert.Contains("не найден либо недоступен", page.Markup));
        Assert.Empty(page.FindComponents<ClayTextBox>());
        Assert.DoesNotContain(SQLQueries.UPDATE_PersonContact, fixture.Persons.CommandLog);
        Assert.Contains("l.КодЛицаРодителя<>l.КодЛицаПотомка", SQLQueries.SELECT_PersonContact);
        Assert.Contains("dbo.fn_Лица_УровеньДоступа(owner.КодЛица)>0", SQLQueries.SELECT_PersonContact);
    }
}
