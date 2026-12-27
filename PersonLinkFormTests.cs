using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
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

/// <summary>Проверки формы P32: вход, фильтры, фиксированная сторона и одиночная запись.</summary>
public sealed class PersonLinkFormTests
{
    /// <summary>Инициализирует русские сопоставления колонок.</summary>
    public PersonLinkFormTests() => DapperColumnMapper.Initialize();

    /// <summary>Принимаются оба входа, посторонний ключ игнорируется, конфликтующие и неверные параметры отклонены.</summary>
    [Fact]
    public void RequestAndLocalRouteAreStrict()
    {
        var parent = PersonLinkRequest.Parse(new Uri("http://localhost/Link.aspx?PersonLinkParent=7&PersonLinkType=1&t=1"));
        var child = PersonLinkRequest.Parse(new Uri("http://localhost/Link?PersonLinkChild=8&PersonLinkType=3"));
        Assert.True(parent.FixedParent);
        Assert.False(child.FixedParent);
        Assert.Equal(ТипыСвязейЛиц.Руководитель_Представитель, child.TypeId);
        Assert.Throws<FormatException>(() => PersonLinkRequest.Parse(new Uri("http://localhost/Link.aspx?id=abc")));
        Assert.Throws<FormatException>(() => PersonLinkRequest.Parse(new Uri("http://localhost/Link.aspx?id=2&PersonLinkParent=7&PersonLinkType=1")));
        Assert.Throws<FormatException>(() => PersonLinkRequest.Parse(new Uri("http://localhost/Link.aspx?PersonLinkParent=7&PersonLinkType=5")));
        var local = PersonDossierLinks.Resolve("@link_form", "PersonLinkParent=@id&PersonLinkType=1", 10, 7, 1,
            new ConfigurationBuilder().Build(), new Uri("http://localhost/Persons/"));
        Assert.Equal("http://localhost/Persons/Link.aspx?PersonLinkParent=7&PersonLinkType=1", local.Address);
        foreach (var sql in new[] { SQLQueries.SELECT_PersonLinkById, SQLQueries.SELECT_PersonLinkWriteCurrent })
        {
            Assert.Contains("\nFROM ", sql);
            Assert.Contains("\nJOIN ", sql);
            Assert.Contains("\nWHERE ", sql);
        }
    }

    /// <summary>Свободные стороны используют ParentType/ChildType; потеря ACK или JSException повторяет только доставку.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormFiltersSidesAndDoesNotInsertTwice(bool jsException)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Employee()]), false);
        var persons = new ScriptedConnection(new([
            Types(), Side(7, 1),
            Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(), Write(), Script.Rows(Script.Row(("Id", 55))),
            Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(Script.Row(("Id", 55)))
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons);
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        Assert.True(Field<ClaySelectOptions>(page, "_parentOptions").ReadOnly);
        Assert.False(Field<ClaySelectOptions>(page, "_childOptions").ReadOnly);

        var childSource = Field<PersonSimpleSelectDataSource>(page, "_childSource");
        Assert.Equal([2], SourceFilter(childSource).PersonTypes);
        var parentSource = Field<PersonSimpleSelectDataSource>(page, "_parentSource");
        Assert.Equal([1], SourceFilter(parentSource).PersonTypes);

        Set(page, "_childId", 8);
        Set(page, "_childItem", new PersonLookup { Id = 8, Name = "Работник" });
        if (jsException)
            ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetException(new JSException("lost ACK"));
        else
            ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(false);
        await Invoke(page, "SaveAsync");
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(true);
        await Invoke(page, "SaveAsync");
        Assert.Single(persons.CommandLog.Where(sql => sql == SQLQueries.SP_PersonLinkWrite));
        Assert.Equal(2, ctx.JSInterop.Invocations["clayDialogResult.finish"].Count());
        var result = ctx.JSInterop.Invocations["clayDialogResult.finish"].Last().Arguments[^1]?.ToString();
        Assert.Equal("55\u001FЛицо 7 / Работник", result);
    }

    /// <summary>R2.8: после подтверждённого изменения повторяется только доставка; чужая версия даёт конфликт без записи.</summary>
    [Fact]
    public async Task R28EditRetriesOnlyDeliveryAndRealConflictDoesNotWrite()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new([
            Types(), LinkRow(55), LinkRow(55), Type(1, 1, 2), Sides(7, 1, 8, 2), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Link.aspx?id=55&return=1&callbackKey=k&callbackUrl=DialogResult.ashx%3Fcontrol%3Dp");
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        var description = page.FindComponent<ClayTextArea>();
        Assert.Equal(Field<string>(page, "_description"), description.Instance.Value);
        await description.Find("textarea").InputAsync("Изменено");
        Assert.Equal("Изменено", Field<string>(page, "_description"));
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(false);
        await Invoke(page, "SaveAsync");
        Assert.Equal(1, persons.CommittedTransactions);
        await Invoke(page, "SaveAsync");
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonLinkWrite);
        Assert.Equal(2, ctx.JSInterop.Invocations["clayDialogResult.finish"].Count);

        var conflictUsers = new ScriptedConnection(new([Employee(), Script.Rows(), Employee()]), false);
        var conflictPersons = new ScriptedConnection(new([
            Types(), LinkRow(56), LinkRow(56, "Чужая правка")
        ]), false) { AllowTransactions = true };
        await using var conflictCtx = Render(out var conflict, conflictUsers, conflictPersons,
            "http://localhost/Link.aspx?id=56&return=1&callbackKey=k&callbackUrl=DialogResult.ashx%3Fcontrol%3Dp");
        conflict.WaitForAssertion(() => Assert.Contains("Место работы", conflict.Markup));
        Set(conflict, "_description", "Моя правка");
        await Invoke(conflict, "SaveAsync");
        Assert.Contains("изменил", Field<string>(conflict, "_error"), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(conflictPersons.CommandLog, sql => sql == SQLQueries.SP_PersonLinkWrite);
        Assert.Equal(0, conflictPersons.CommittedTransactions);
    }

    /// <summary>R2.8: после удаления повтор не читает и не удаляет запись повторно, а только возвращает результат.</summary>
    [Fact]
    public async Task R28DeleteRetriesOnlyDelivery()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new([
            Types(), LinkRow(55), LinkRow(55), Script.Scalar(0), Write()
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Link.aspx?id=55&return=1&callbackKey=k&callbackUrl=DialogResult.ashx%3Fcontrol%3Dp");
        var dialogs = ctx.Render<MudDialogProvider>();
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(false);
        var deleting = page.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
        dialogs.WaitForAssertion(() => Assert.Contains("Удаление связи", dialogs.Markup));
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
        await deleting;
        Assert.Equal(1, persons.CommittedTransactions);
        await page.FindAll("button").Single(x => x.TextContent.Trim() == "Повторить возврат").ClickAsync();
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonLinkWrite);
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.COUNT_PersonLinkContacts);
        Assert.Equal(2, ctx.JSInterop.Invocations["clayDialogResult.finish"].Count);
    }

    /// <summary>R2.1: Save и Delete отклоняют неверный callback до транзакции связи.</summary>
    [Theory]
    [InlineData(false, "/wrong")]
    [InlineData(true, "/wrong")]
    [InlineData(false, "DialogResult.ashx%3FcallbackKey%3D")]
    [InlineData(true, "DialogResult.ashx%3FcallbackKey%3D")]
    public async Task R21InvalidCallbackStopsLinkBeforeWrite(bool delete, string callback)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new(delete
            ? [Types(), LinkRow(55), LinkRow(55), Script.Scalar(0), Write()]
            : [Types(), Side(7, 1), Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(), Write(),
                Script.Rows(Script.Row(("Id", 55)))]), false) { AllowTransactions = true };
        var address = delete
            ? $"http://localhost/Link.aspx?id=55&return=1&control=p&callbackUrl={callback}"
            : $"http://localhost/Link.aspx?PersonLinkParent=7&PersonLinkType=1&return=1&control=p&callbackUrl={callback}";
        await using var ctx = Render(out var page, users, persons, address);
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        if (!delete) Set(page, "_childId", 8);
        Set(page, "_childItem", new PersonLookup { Id = 8, Name = "Работник" });
        await Invoke(page, delete ? "DeleteAsync" : "SaveAsync");
        Assert.DoesNotContain(persons.CommandLog, sql => sql == SQLQueries.SP_PersonLinkWrite);
        Assert.Equal(0, persons.CommittedTransactions);
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Contains("callback", Field<string>(page, "_error"), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>R2.8: отказ Commit и Rollback даёт неизвестный исход без повторной транзакции.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R28CommitRollbackFailureBlocksLinkRetry(bool delete)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new(delete
            ? [Types(), LinkRow(55), LinkRow(55), Script.Scalar(0), Write()]
            : [Types(), Side(7, 1), Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(), Write(),
                Script.Rows(Script.Row(("Id", 55)))]), false)
        {
            AllowTransactions = true,
            CommitFailure = new ApplicationException("commit failed"),
            RollbackFailure = new ApplicationException("rollback failed")
        };
        await using var ctx = Render(out var page, users, persons,
            delete ? "http://localhost/Link.aspx?id=55&return=1&callbackKey=k&callbackUrl=DialogResult.ashx%3Fcontrol%3Dp"
                : "http://localhost/Link.aspx?PersonLinkParent=7&PersonLinkType=1&return=1&callbackKey=k&callbackUrl=DialogResult.ashx%3Fcontrol%3Dp");
        var dialogs = ctx.Render<MudDialogProvider>();
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        if (!delete) Set(page, "_childId", 8);
        Set(page, "_childItem", new PersonLookup { Id = 8, Name = "Работник" });
        if (delete)
        {
            var deleting = Start(page, "DeleteAsync");
            dialogs.WaitForAssertion(() => Assert.Contains("Удаление связи", dialogs.Markup));
            await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
            await deleting;
        }
        else await Invoke(page, "SaveAsync");
        Assert.Contains("неизвест", Field<string>(page, "_error"), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Equal(0, persons.CommittedTransactions);
        await Invoke(page, delete ? "DeleteAsync" : "SaveAsync");
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonLinkWrite);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
    }

    private static BunitContext Render(out IRenderedComponent<Link> page, ScriptedConnection users, ScriptedConnection persons,
        string address = "http://localhost/Link.aspx?PersonLinkParent=7&PersonLinkType=1&return=1&callbackKey=k&callbackUrl=DialogResult.ashx%3Fcontrol%3Dp")
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(true);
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
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => persons));
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => users));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        page = ctx.Render<Link>();
        return ctx;
    }

    private static async Task Invoke(IRenderedComponent<Link> page, string name)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, null)!);
    }

    private static async Task<Task> Start(IRenderedComponent<Link> page, string name)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Task? operation = null;
        await page.InvokeAsync(() => { operation = (Task)method.Invoke(page.Instance, null)!; });
        return operation!;
    }

    private static T Field<T>(IRenderedComponent<Link> page, string name) =>
        (T)page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(page.Instance)!;

    private static PersonSimpleSearchFilter SourceFilter(PersonSimpleSelectDataSource source) =>
        (PersonSimpleSearchFilter)typeof(PersonSimpleSelectDataSource)
            .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Single(field => field.FieldType == typeof(PersonSimpleSearchFilter)).GetValue(source)!;

    private static void Set(IRenderedComponent<Link> page, string name, object? value) =>
        page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(page.Instance, value);

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Side(int id, int type) => Script.Rows(Script.Row(("PersonId", id), ("Name", $"Лицо {id}"), ("PersonType", type)));
    private static ScriptEntry Sides(int parent, int parentType, int child, int childType) =>
        Script.Rows(Side(parent, parentType).Rows[0], Side(child, childType).Rows[0]);
    private static ScriptEntry Type(int id, int parent, int child) => Script.Rows(Script.Row(("Id", id),
        ("ParentType", parent), ("ChildType", child), ("ParentName", "Место работы"), ("ChildName", "Работник")));
    private static ScriptEntry Types() => Script.Rows(Type(1, 1, 2).Rows[0], Type(2, 1, 1).Rows[0],
        Type(3, 2, 2).Rows[0], Type(4, 2, 1).Rows[0]);
    private static ScriptEntry Write() => new() { AffectedRows = 1 };
    private static ScriptEntry LinkRow(int id, string description = "Исходное") => Script.Rows(Script.Row(
        ("Id", id), ("TypeId", 1), ("ParentId", 7), ("ChildId", 8),
        ("StorageFrom", new DateTime(1980, 1, 1)), ("StorageTo", new DateTime(2050, 1, 1)),
        ("Description", description), ("Parameter", 0), ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1)),
        ("ParentName", "Лицо 7"), ("ChildName", "Работник"), ("ParentType", 1), ("ChildType", 2)));

    /// <summary>Переход между связями во время вопроса не разрешает удалить следующую связь.</summary>
    [Fact]
    public async Task Pe033DeleteCannotFollowNavigation()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new([Types(), LinkRow(55), Types(), LinkRow(56), LinkRow(56),
            Script.Scalar(0), Write()]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Link.aspx?id=55");
        var dialogs = ctx.Render<MudDialogProvider>();
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        var deleting = Start(page, "DeleteAsync");
        dialogs.WaitForAssertion(() => Assert.Contains("Удаление связи", dialogs.Markup));
        await page.InvokeAsync(() => ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://localhost/Link.aspx?id=56"));
        page.Render();
        page.WaitForAssertion(() => Assert.True(persons.CommandLog.Count >= 4));
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
        await deleting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(SQLQueries.SP_PersonLinkWrite, persons.CommandLog);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>Неподходящий ID и сбой до применения не мешают следующему корректному ответу окна.</summary>
    [Fact]
    public async Task Pe052LinkRechecksBeforeApplication()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Types(), Side(7, 1)]), false);
        await using var ctx = Render(out var page, users, persons);
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        using var lookup = new ScriptedConnection(new([Script.Rows(), Script.Error(SqlExceptionFactory.Create(207, "fixture")),
            Script.Rows(Script.Row(("Id", 8), ("Name", "Работник")))]), false);
        var source = new PersonSimpleSelectDataSource(new DbManager("Server=fixture", null, () => lookup), new() { PersonTypes = [2] });
        Set(page, "_childSource", source);
        var received = new List<int>();
        var context = new ClaySelectAdvancedSearchContext
        {
            ApplyResult = (Func<ClaySelectExternalResult<PersonLookup, int?>, CancellationToken, Task<ClaySelectReturnDecision>>)
                ((item, _) => { received.Add(item.Item!.Id); return Task.FromResult(ClaySelectReturnDecision.Accepted); })
        };
        var open = typeof(Link).GetMethod("OpenChildSearchAsync", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!;
        var pending = page.InvokeAsync(() => (Task)open.Invoke(page.Instance, [context])!);
        var key = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]).Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var wrong = System.Text.Json.JsonDocument.Parse("[{\"value\":9,\"label\":\"ЮЛ\"}]").RootElement.Clone();
        var correct = System.Text.Json.JsonDocument.Parse("[{\"value\":8,\"label\":\"ФЛ\"}]").RootElement.Clone();
        Assert.Equal("Rejected", await service.ApplyAsync(key, 1, wrong));
        Assert.Equal("Rejected", await service.ApplyAsync(key, 2, correct));
        Assert.Empty(received);
        Assert.Equal("Accepted", await service.ApplyAsync(key, 3, correct));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([8], received);
    }

    internal static async Task DeliverEditedLinkAsync(string address, string requestId,
        Func<System.Text.Json.JsonElement, Task> receive)
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new([
            Types(), LinkRow(55), LinkRow(55), Type(1, 1, 2), Sides(7, 1, 8, 2), Write()
        ]), false) { AllowTransactions = true };
        var url = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(address, "requestId", requestId);
        url = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(url, "returnOrigin", "http://localhost");
        await using var ctx = Render(out var page, users, persons, url);
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        await page.Find("textarea").InputAsync("Изменено");
        var delivery = ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true);
        delivery.SetResult(false);
        var ok = page.FindAll("button").Single(button => button.TextContent.Trim() == "OK");
        await ok.ClickAsync();
        var first = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal(requestId, first.Arguments[0]);
        await receive(System.Text.Json.JsonSerializer.SerializeToElement(first.Arguments[1]));
        delivery.SetResult(true);
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить возврат").ClickAsync();
        var calls = ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"];
        Assert.Equal(2, calls.Count);
        Assert.Equal(requestId, calls[1].Arguments[0]);
        await receive(System.Text.Json.JsonSerializer.SerializeToElement(calls[1].Arguments[1]));
        await Invoke(page, "SaveAsync");
        Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"].Count);
        Assert.Single(persons.CommandLog, sql => sql == SQLQueries.SP_PersonLinkWrite);
    }

    /// <summary>Чистая связь закрывается без записи. Обновление с изменениями не сбрасывает описание.</summary>
    [Fact]
    public async Task Pe059Link()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Types(), LinkRow(55)]), false);
        await using var ctx = Render(out var page, users, persons, "http://localhost/Link.aspx?id=55");
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        var toolbar = page.FindComponent<ClayEditorToolbar>();
        Assert.True(toolbar.FindAll("button").First().HasAttribute("disabled"));
        var reads = persons.CommandLog.Count;
        await page.Find("textarea").InputAsync("Изменено");
        await toolbar.FindAll("button").Single(x => x.TextContent.Trim() == "Обновить").ClickAsync();
        Assert.Equal("Изменено", Field<string>(page, "_description"));
        Assert.Equal(reads, persons.CommandLog.Count);
    }

    /// <summary>Ручная ошибка после корректной даты исключает сохранение старой даты.</summary>
    [Fact]
    public async Task Pe059InvalidDate()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new([Types(), LinkRow(55), LinkRow(55), Type(1,1,2), Sides(7,1,8,2), Write()]), false)
            { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Link.aspx?id=55");
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        var input = page.FindAll("input").First(x => x.GetAttribute("type") == "text" && !x.HasAttribute("readonly"));
        await input.ChangeAsync("01.02.2026");
        Assert.Equal(new DateTime(2026, 2, 1), Field<DateTime?>(page, "_from"));
        await page.FindAll("input").First(x => x.GetAttribute("type") == "text" && !x.HasAttribute("readonly")).ChangeAsync("31.02.2026");
        await page.Find("textarea").InputAsync("Изменено");
        await page.FindComponent<ClayEditorToolbar>().FindAll("button")[0].ClickAsync();
        Assert.DoesNotContain(SQLQueries.SP_PersonLinkWrite, persons.CommandLog);
        Assert.Contains("дат", page.Markup);
    }

    /// <summary>Создание и следующее изменение используют постоянный код связи, а не новый INSERT.</summary>
    [Fact]
    public async Task Pe059CreateAndEditLink()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new([Types(), Side(7, 1),
            Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(), Write(), Script.Rows(Script.Row(("Id", 55))),
            Types(), LinkRow(55), LinkRow(55), Type(1, 1, 2), Sides(7, 1, 8, 2), Write()]), false)
            { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons);
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        Set(page, "_childId", 8);
        Set(page, "_childItem", new PersonLookup { Id = 8, Name = "Работник" });
        await page.Find("textarea").InputAsync("Исходное");
        await page.FindComponent<ClayEditorToolbar>().FindAll("button")[1].ClickAsync();
        var url = ctx.Services.GetRequiredService<NavigationManager>().Uri;
        Assert.Contains("id=55", url);
        Assert.DoesNotContain("PersonLinkParent", url);
        Assert.Contains("callbackKey=k", url);
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        page.WaitForAssertion(() => Assert.True(page.FindComponent<ClayEditorToolbar>().FindAll("button")[0].HasAttribute("disabled")));
        await page.Find("textarea").InputAsync("Изменено");
        await page.FindComponent<ClayEditorToolbar>().FindAll("button")[0].ClickAsync();
        Assert.Equal(2, persons.CommittedTransactions);
        var writes = persons.CommandLog.Select((sql, index) => (sql, index)).Where(x => x.sql == SQLQueries.SP_PersonLinkWrite)
            .Select(x => persons.ParameterLog[x.index]).ToArray();
        Assert.Equal([0, 1], writes.Select(x => Convert.ToInt32(x["WhatDo"])));
        Assert.Equal([0, 55], writes.Select(x => Convert.ToInt32(x["КодСвязиЛиц"])));
        Assert.Single(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
    }

    /// <summary>Сбой перечитывания через диалог отмены сохраняет ввод до успешного повтора.</summary>
    [Fact]
    public async Task Audit059Link()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Script.Rows(), Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([Types(), LinkRow(55), Script.Error(SqlExceptionFactory.Create(-2,"timeout")), Types(), LinkRow(55)]), false);
        await using var ctx = Render(out var page, users, persons, "http://localhost/Link.aspx?id=55");
        var dialogs = ctx.Render<MudDialogProvider>();
        page.WaitForElement("textarea");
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
        Assert.Equal("Правка", Field<string>(page, "_description"));
        Assert.True(page.FindComponent<ClayEditorToolbar>().Instance.Modified);
        await ResetDraft();
        page.WaitForAssertion(() => Assert.False(page.FindComponent<ClayEditorToolbar>().Instance.Modified));
        Assert.NotEqual("Правка", Field<string>(page, "_description"));
        Assert.DoesNotContain("Не удалось загрузить", page.Markup);
    }

    /// <summary>Без владельца после удаления остаётся досье исходного лица, не удалённая связь.</summary>
    [Fact]
    public async Task Audit069Exit()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee()]), false);
        var persons = new ScriptedConnection(new([Types(), LinkRow(55), LinkRow(55), Script.Scalar(0), Write()]), false)
            { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons, "http://localhost/Link.aspx?id=55");
        var dialogs = ctx.Render<MudDialogProvider>();
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        var pending = page.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
        dialogs.WaitForElement(".mud-dialog");
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").ClickAsync();
        await pending;
        Assert.Equal("http://localhost/Dossier.aspx?id=8", ctx.Services.GetRequiredService<NavigationManager>().Uri);
        var index = Assert.Single(persons.CommandLog.Select((sql, i) => (sql, i)), x => x.sql == SQLQueries.SP_PersonLinkWrite).i;
        Assert.Equal(2, Convert.ToInt32(persons.ParameterLog[index]["WhatDo"]));
        Assert.Equal(1, persons.CommittedTransactions);
        Assert.Empty(page.FindAll("textarea"));
    }
}
