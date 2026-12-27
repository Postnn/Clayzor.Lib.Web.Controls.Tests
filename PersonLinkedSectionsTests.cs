using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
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

/// <summary>Проверки P31: ключи связей, объединение вкладок и безопасность вложенных данных.</summary>
public sealed class PersonLinkedSectionsTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public PersonLinkedSectionsTests() => DapperColumnMapper.Initialize();

    /// <summary>Одинаковые подписи используют Link для перехода и Id для правки.</summary>
    [Fact]
    public async Task LinksUseLinkForNavigationAndIdForEdit()
    {
        await using var ctx = Render(out var page, out _, true,
            Access(7, 2), Script.Rows(Section(10, "Links")),
            Script.Rows(Row(100, 10, 7, "Одинаковое", "Связь А"), Row(101, 10, 8, "Одинаковое", "Связь Б")));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("a[href$='Dossier.aspx?id=7'],a[href$='Dossier.aspx?id=8']").Count));
        await StartEdit(page, 101);
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        Assert.Contains("id=101", call.Arguments[0]?.ToString());
        Assert.Contains("sectionId=10", call.Arguments[0]?.ToString());
        Assert.DoesNotContain("id=8&", call.Arguments[0]?.ToString());
    }

    /// <summary>LinksEmpls объединяет 11/12, различает 200/300 и после refresh не создаёт дубликатов.</summary>
    [Fact]
    public async Task LinkedUsersCombineTabsAndRefreshWithoutDuplicates()
    {
        await using var ctx = Render(out var page, out var connection, false,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")),
            Script.Rows(Row(100, 11, 7, "Работник", "Организация", 200), Row(101, 12, 8, "Сотрудник", "Должность", 300)),
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")),
            Script.Rows(Row(102, 11, 7, "Работник", "Организация", 200), Row(103, 12, 8, "Сотрудник", "Должность", 300)));
        page.WaitForAssertion(() => Assert.Contains("Нет сотрудника.", page.Markup));
        Assert.Contains("У сотрудника нет должности.", page.Markup);
        Assert.Equal(2, StateData(page).Rows.Count);
        Assert.DoesNotContain("GetContactsForPersonLinks", string.Join(';', connection.CommandLog));
        await Invoke(page, "RefreshAsync", 12);
        Assert.Equal(2, StateData(page).Rows.Count);
        Assert.Equal([102, 103], StateData(page).Rows.Select(row => row.Id).Order().ToArray());
    }

    /// <summary>Возврат из редактора перезагружает и показывает нужную секцию с перекрёстными Id/Link.</summary>
    [Fact]
    public async Task EditCallbackReloadsVisibleCrossIdsAndHandlesRepeatCancelAndStale()
    {
        await using var ctx = Render(out var page, out var connection, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")),
            Script.Rows(Row(7, 12, 8, "Одинаковое", "Связь А"), Row(8, 12, 7, "Одинаковое", "Связь Б")),
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")),
            Script.Rows(Row(7, 12, 8, "Одинаковое", "Обновлено А"), Row(8, 12, 7, "Одинаковое", "Обновлено Б")));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("a[href$='Dossier.aspx?id=7'],a[href$='Dossier.aspx?id=8']").Count));
        var edit = page.FindAll("button").First(button => button.GetAttribute("aria-label") == "Изменить связь");
        var opening = edit.ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var address = call.Arguments[0]?.ToString();
        Assert.Contains("id=7", address);
        Assert.DoesNotContain("PersonLinkParent", address);
        Assert.DoesNotContain("PersonLinkType", address);
        Assert.DoesNotContain("id=8", address);
        Assert.Contains("sectionId=12", address);
        var requestId = call.Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var value = JsonDocument.Parse("[{\"value\":7,\"label\":\"Изменено\"}]").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(requestId, 1, value));
        await opening;
        page.WaitForAssertion(() => Assert.Contains("Обновлено А", page.Markup));
        Assert.Contains("Обновлено Б", page.Markup);
        Assert.Equal(2, StateData(page).Rows.Count);
        Assert.Equal([7, 8], StateData(page).Rows.Select(row => row.Id).Order().ToArray());
        var reads = connection.CommandLog.Count;
        Assert.Equal("Accepted", await service.ApplyAsync(requestId, 1, value));
        Assert.Equal(reads, connection.CommandLog.Count);

        opening = page.FindAll("button").First(button => button.GetAttribute("aria-label") == "Изменить связь").ClickAsync();
        call = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        requestId = call.Arguments[1]!.ToString()!;
        await service.CancelAsync(requestId);
        await opening;
        Assert.Equal("Stale", await service.ApplyAsync(requestId, 1, value));
        Assert.Equal(reads, connection.CommandLog.Count);
        Assert.Equal(2, StateData(page).Rows.Count);
    }

    /// <summary>Card передаёт период в Natural, и только принятый результат обновляет досье.</summary>
    [Fact]
    public async Task CardPeriodOpensNaturalAndAppliesSavedResult()
    {
        await using var ctx = RenderForNatural(out var page, out var connection, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Прежняя")),
            Employee(), Script.Rows(),
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Новая")));
        page.WaitForAssertion(() => Assert.Contains("Прежняя", page.Markup));
        var item = new PersonMenuItem { Id = 12, FormUrl = "/Card.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var pending = await Start(page, "OpenChangeAsync", item, link);
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var cardOpen = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        Assert.Contains("/Card.aspx", cardOpen.Arguments[0]?.ToString());
        Assert.DoesNotContain("returnFormat=items", cardOpen.Arguments[0]?.ToString());
        var period = JsonDocument.Parse("{\"personID\":7,\"from\":\"2024-04-03\",\"to\":\"2024-04-04\"}").RootElement.Clone();
        var applying = service.ApplyAsync(cardOpen.Arguments[1]!.ToString()!, 1, period);
        var naturalOpen = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        var naturalAddress = naturalOpen.Arguments[0]?.ToString();
        Assert.Contains("Natural.aspx", naturalAddress);
        Assert.Contains("personID=7", naturalAddress);
        Assert.Contains("act=1", naturalAddress);
        Assert.Contains("from=2024-04-03", naturalAddress);
        Assert.Contains("to=2024-04-04", naturalAddress);
        Assert.Contains("sectionId=12", naturalAddress);
        Assert.Contains("returnFormat=items", naturalAddress);
        Assert.Equal("Accepted", await applying);
        await pending;
        var saved = JsonDocument.Parse("[{\"value\":7,\"label\":\"Обновлённое лицо\",\"sectionId\":12}]").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(naturalOpen.Arguments[1]!.ToString()!, 1, saved));
        page.WaitForAssertion(() => Assert.Contains("Новая", page.Markup));
        Assert.DoesNotContain("Прежняя", page.Markup);
        var reads = connection.CommandLog.Count;
        Assert.Equal("Accepted", await service.ApplyAsync(naturalOpen.Arguments[1]!.ToString()!, 1, saved));
        Assert.Equal(reads, connection.CommandLog.Count);
    }

    /// <summary>R2.2: асинхронная отмена сохраняет период для явного повтора без второго одновременного окна.</summary>
    [Fact]
    public async Task R22AsyncCancelKeepsPeriodForExplicitRetry()
    {
        await using var ctx = RenderForNatural(out var page, out _, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Прежняя")),
            Employee(), Script.Rows(), Employee(), Script.Rows(),
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Новая")),
            Employee(), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Прежняя", page.Markup));
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancel = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.JSInterop.SetupVoid("claySelectAdvancedSearch.open", invocation =>
        {
            if (invocation.Arguments[0]?.ToString()?.Contains("Natural.aspx") != true || !started.TrySetResult()) return true;
            _ = Task.Run(async () =>
            {
                await cancel.Task;
                await service.CancelAsync(invocation.Arguments[1]!.ToString()!);
            });
            return true;
        }).SetVoidResult();
        var item = new PersonMenuItem { Id = 12, FormUrl = "/Card.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var first = await Start(page, "OpenChangeAsync", item, link);
        var card = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
        var period = JsonDocument.Parse("{\"personID\":7,\"from\":\"2024-04-03\",\"to\":\"2024-04-04\"}").RootElement.Clone();
        var applying = service.ApplyAsync(card.Arguments[1]!.ToString()!, 1, period);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Accepted", await applying);
        await first;
        cancel.TrySetResult();
        var pending = page.Instance.GetType().GetField("_naturalOpen",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(page.Instance);
        Assert.NotNull(pending);
        var completion = (Task<bool>)pending!.GetType().GetProperty("Completion")!.GetValue(pending)!;
        Assert.False(await completion);
        page.WaitForAssertion(() => Assert.True((bool)pending.GetType().GetProperty("Failed")!.GetValue(pending)!));
        Assert.Equal(1, ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]
            .Count(call => call.Arguments[0]?.ToString()?.Contains("Natural.aspx") == true));

        var second = await Start(page, "OpenChangeAsync", item, link);
        var secondCard = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        Assert.Equal("Accepted", await service.ApplyAsync(secondCard.Arguments[1]!.ToString()!, 1, period));
        await second;
        Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]
            .Count(call => call.Arguments[0]?.ToString()?.Contains("Natural.aspx") == true));
        var natural = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        Assert.Contains("from=2024-04-03", natural.Arguments[0]?.ToString());
        Assert.Contains("to=2024-04-04", natural.Arguments[0]?.ToString());
        var saved = JsonDocument.Parse("[{\"value\":7,\"label\":\"Обновлено\",\"sectionId\":12}]").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(natural.Arguments[1]!.ToString()!, 1, saved));
        page.WaitForAssertion(() => Assert.Contains("Новая", page.Markup));
    }

    /// <summary>R2.2: после отмены A новый Card B имеет приоритет; поздний ответ A недействителен.</summary>
    [Fact]
    public async Task R22NewCardPeriodOverridesCancelledChoice()
    {
        await using var ctx = RenderForNatural(out var page, out var connection, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Прежняя")),
            Employee(), Script.Rows(), Employee(), Script.Rows(), Employee(), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Прежняя", page.Markup));
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancel = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.JSInterop.SetupVoid("claySelectAdvancedSearch.open", invocation =>
        {
            if (invocation.Arguments[0]?.ToString()?.Contains("Natural.aspx") != true || !started.TrySetResult()) return true;
            _ = Task.Run(async () =>
            {
                await cancel.Task;
                await service.CancelAsync(invocation.Arguments[1]!.ToString()!);
            });
            return true;
        }).SetVoidResult();
        var item = new PersonMenuItem { Id = 12, FormUrl = "/Card.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var first = await Start(page, "OpenChangeAsync", item, link);
        var cardA = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
        var periodA = JsonDocument.Parse("{\"personID\":7,\"from\":\"2024-04-03\",\"to\":\"2024-04-04\"}").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(cardA.Arguments[1]!.ToString()!, 1, periodA));
        await first;
        cancel.TrySetResult();
        var pending = page.Instance.GetType().GetField("_naturalOpen",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(page.Instance);
        Assert.NotNull(pending);
        Assert.False(await (Task<bool>)pending!.GetType().GetProperty("Completion")!.GetValue(pending)!);

        var second = await Start(page, "OpenChangeAsync", item, link);
        var cardB = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        var periodB = JsonDocument.Parse("{\"personID\":7,\"from\":\"2024-05-10\",\"to\":\"2024-05-11\"}").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(cardB.Arguments[1]!.ToString()!, 1, periodB));
        await second;
        var naturalB = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        Assert.Contains("from=2024-05-10", naturalB.Arguments[0]?.ToString());
        Assert.Contains("to=2024-05-11", naturalB.Arguments[0]?.ToString());
        Assert.DoesNotContain("2024-04-03", naturalB.Arguments[0]?.ToString());
        var oldNaturalA = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][1];
        var savedA = JsonDocument.Parse("[{\"value\":7,\"label\":\"Старый\",\"sectionId\":12}]").RootElement.Clone();
        var reads = connection.CommandLog.Count;
        Assert.Equal("Stale", await service.ApplyAsync(oldNaturalA.Arguments[1]!.ToString()!, 1, savedA));
        Assert.Equal(reads, connection.CommandLog.Count);
        await service.CancelAsync(naturalB.Arguments[1]!.ToString()!);

        page.Instance.GetType().GetProperty(nameof(PersonDossierSections.PersonId))!.SetValue(page.Instance, 8);
        var ownerLink = PersonDossierLinks.Resolve(item, 8, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var third = await Start(page, "OpenChangeAsync", item, ownerLink);
        var cardC = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        var openPeriod = JsonDocument.Parse("{\"personID\":8,\"from\":null,\"to\":null}").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(cardC.Arguments[1]!.ToString()!, 1, openPeriod));
        await third;
        var naturalC = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        Assert.Contains("personID=8", naturalC.Arguments[0]?.ToString());
        Assert.DoesNotContain("from=", naturalC.Arguments[0]?.ToString());
        Assert.DoesNotContain("to=", naturalC.Arguments[0]?.ToString());
        await service.CancelAsync(naturalC.Arguments[1]!.ToString()!);
    }

    /// <summary>R2.2: revision 2 в той же Card после Rejected использует новый выбор, повтор A и открытые границы.</summary>
    [Theory]
    [InlineData("2024-05-10", "2024-05-11")]
    [InlineData("2024-04-03", "2024-04-04")]
    [InlineData(null, null)]
    public async Task R22RejectedCardRevisionUsesSubmittedChoice(string? from, string? to)
    {
        await using var ctx = RenderForNatural(out var page, out _, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Прежняя")),
            Employee(), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Прежняя", page.Markup));
        ctx.JSInterop.SetupVoid("claySelectAdvancedSearch.open", invocation =>
            invocation.Arguments[0]?.ToString()?.Contains("Natural.aspx") == true).SetException(new JSException("blocked"));
        var item = new PersonMenuItem { Id = 12, FormUrl = "/Card.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var pending = await Start(page, "OpenChangeAsync", item, link);
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var card = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var requestId = card.Arguments[1]!.ToString()!;
        var periodA = JsonDocument.Parse("{\"personID\":7,\"from\":\"2024-04-03\",\"to\":\"2024-04-04\"}").RootElement.Clone();
        Assert.Equal("Rejected", await service.ApplyAsync(requestId, 1, periodA).WaitAsync(TimeSpan.FromSeconds(5)));
        var valueB = JsonDocument.Parse(from is null
            ? "{\"personID\":7,\"from\":null,\"to\":null}"
            : $"{{\"personID\":7,\"from\":\"{from}\",\"to\":\"{to}\"}}").RootElement.Clone();
        Assert.Equal("Rejected", await service.ApplyAsync(requestId, 2, valueB).WaitAsync(TimeSpan.FromSeconds(5)));
        var natural = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        var address = natural.Arguments[0]?.ToString();
        if (from is null)
        {
            Assert.DoesNotContain("from=", address);
            Assert.DoesNotContain("to=", address);
        }
        else
        {
            Assert.Contains($"from={from}", address);
            Assert.Contains($"to={to}", address);
        }
        await service.CancelAsync(requestId);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>R2.3: обычная правка Natural принимает только одного владельца, чужой и составной ответ отклоняются.</summary>
    [Fact]
    public async Task R23NaturalChangeRequiresOwnerAndSingleResult()
    {
        await using var ctx = RenderForNatural(out var page, out var connection, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Прежняя")),
            Employee(), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Прежняя", page.Markup));
        var item = new PersonMenuItem { Id = 9, FormUrl = "/Natural.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var pending = await Start(page, "OpenChangeAsync", item, link);
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var opened = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var requestId = opened.Arguments[1]!.ToString()!;
        var reads = connection.CommandLog.Count;
        var wrong = JsonDocument.Parse("[{\"value\":8,\"label\":\"Чужое\"}]").RootElement.Clone();
        Assert.Equal("Rejected", await service.ApplyAsync(requestId, 1, wrong));
        var multiple = JsonDocument.Parse("[{\"value\":7,\"label\":\"А\"},{\"value\":7,\"label\":\"Б\"}]").RootElement.Clone();
        Assert.Equal("Rejected", await service.ApplyAsync(requestId, 2, multiple));
        Assert.Equal(reads, connection.CommandLog.Count);
        await service.CancelAsync(requestId);
        await pending;
    }

    /// <summary>K2: новый requestId не открывает второе Natural, чужой ID и прежняя цепочка отклонены без чтения БД.</summary>
    [Fact]
    public async Task K2CardChainRejectsSecondWindowAndWrongOwner()
    {
        await using var ctx = RenderForNatural(out var page, out var connection, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Прежняя")),
            Employee(), Script.Rows(), Employee(), Script.Rows(),
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Новая")),
            Employee(), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Прежняя", page.Markup));
        var item = new PersonMenuItem { Id = 12, FormUrl = "/Card.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var first = await Start(page, "OpenChangeAsync", item, link);
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var card = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
        var period = JsonDocument.Parse("{\"personID\":7,\"from\":null,\"to\":null}").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(card.Arguments[1]!.ToString()!, 1, period));
        await first;
        var natural = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][1];
        var naturalId = natural.Arguments[1]!.ToString()!;
        var wrong = JsonDocument.Parse("[{\"value\":8,\"label\":\"Чужое\",\"sectionId\":12}]").RootElement.Clone();
        Assert.Equal("Rejected", await service.ApplyAsync(naturalId, 1, wrong));
        Assert.DoesNotContain("Новая", page.Markup);

        var second = await Start(page, "OpenChangeAsync", item, link);
        var secondCard = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        Assert.Equal("Stale", await service.ApplyAsync(secondCard.Arguments[1]!.ToString()!, 1, period));
        Assert.Equal(1, ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]
            .Count(call => call.Arguments[0]?.ToString()?.Contains("Natural.aspx") == true));
        await service.CancelAsync(secondCard.Arguments[1]!.ToString()!);
        await second;

        var saved = JsonDocument.Parse("[{\"value\":7,\"label\":\"Обновлено\",\"sectionId\":12}]").RootElement.Clone();
        var reads = connection.CommandLog.Count;
        Assert.Equal("Stale", await service.ApplyAsync(naturalId, 2, saved));
        Assert.Equal(reads, connection.CommandLog.Count);
        Assert.DoesNotContain("Новая", page.Markup);
        await service.CancelAsync(naturalId);
    }

    /// <summary>K2: синхронный отказ открытия Natural возвращает Rejected и не создаёт цепочку вторых окон.</summary>
    [Fact]
    public async Task K2NaturalOpenFailureRejectsCardWithoutRetry()
    {
        await using var ctx = RenderForNatural(out var page, out _, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(7, 12, 8, "Связь", "Прежняя")),
            Employee(), Script.Rows());
        page.WaitForAssertion(() => Assert.Contains("Прежняя", page.Markup));
        ctx.JSInterop.SetupVoid("claySelectAdvancedSearch.open", invocation =>
            invocation.Arguments[0]?.ToString()?.Contains("Natural.aspx") == true).SetException(new JSException("blocked"));
        var item = new PersonMenuItem { Id = 12, FormUrl = "/Card.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var pending = await Start(page, "OpenChangeAsync", item, link);
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var card = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var period = JsonDocument.Parse("{\"personID\":7,\"from\":null,\"to\":null}").RootElement.Clone();
        Assert.Equal("Rejected", await service.ApplyAsync(card.Arguments[1]!.ToString()!, 1, period));
        Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"].Count);
        await service.CancelAsync(card.Arguments[1]!.ToString()!);
        await pending;
    }

    /// <summary>P31: отзыв доступа при обновлении очищает обе вкладки и не оставляет прежние ссылки.</summary>
    [Fact]
    public async Task P31AccessRevocationClearsLinkedRows()
    {
        await using var ctx = Render(out var page, out _, true,
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")),
            Script.Rows(Row(7, 11, 8, "Одинаковое", "Связь А"), Row(8, 12, 7, "Одинаковое", "Связь Б")),
            Access(7, 0));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("a[href$='Dossier.aspx?id=7'],a[href$='Dossier.aspx?id=8']").Count));
        await Invoke(page, "RefreshAsync", 12);
        page.WaitForAssertion(() => Assert.Contains("Лицо недоступно.", page.Markup));
        Assert.DoesNotContain("Связь А", page.Markup);
        Assert.DoesNotContain("Связь Б", page.Markup);
        Assert.Empty(page.FindAll("a[href$='Dossier.aspx?id=7'],a[href$='Dossier.aspx?id=8']"));
    }

    /// <summary>P31: определения 11 и 12 работают одновременно; прежнее окно после нового открытия недействительно.</summary>
    [Fact]
    public async Task P31BothDefinitionsUseOwnKeysAndRejectStaleWindow()
    {
        await using var ctx = Render(out var page, out var connection, true,
            Access(7, 2), Script.Rows(Section(11, "LinksEmpls"), Section(12, "LinksEmpls")),
            Script.Rows(Row(7, 11, 8, "Одинаковое", "Прежняя А"), Row(8, 12, 7, "Одинаковое", "Прежняя Б")),
            Access(7, 2), Script.Rows(Section(11, "LinksEmpls"), Section(12, "LinksEmpls")),
            Script.Rows(Row(7, 11, 8, "Одинаковое", "Новая А"), Row(8, 12, 7, "Одинаковое", "Новая Б")));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("button[aria-label='Изменить связь']").Count));
        var firstOpening = page.FindAll("button[aria-label='Изменить связь']")[0].ClickAsync();
        page.WaitForAssertion(() => Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        var first = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
        Assert.Contains("id=7", first.Arguments[0]?.ToString());
        Assert.Contains("sectionId=11", first.Arguments[0]?.ToString());
        var secondOpening = page.FindAll("button[aria-label='Изменить связь']")[1].ClickAsync();
        page.WaitForAssertion(() => Assert.Equal(2, ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"].Count));
        var second = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1];
        Assert.Contains("id=8", second.Arguments[0]?.ToString());
        Assert.Contains("sectionId=12", second.Arguments[0]?.ToString());
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var oldValue = JsonDocument.Parse("[{\"value\":7,\"label\":\"Старое\"}]").RootElement.Clone();
        var reads = connection.CommandLog.Count;
        Assert.Equal("Stale", await service.ApplyAsync(first.Arguments[1]!.ToString()!, 1, oldValue));
        Assert.Equal(reads, connection.CommandLog.Count);
        var current = JsonDocument.Parse("[{\"value\":8,\"label\":\"Новое\"}]").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(second.Arguments[1]!.ToString()!, 1, current));
        await secondOpening;
        page.WaitForAssertion(() => Assert.Contains("Новая Б", page.Markup));
        Assert.DoesNotContain("GetContactsForPersonLinks", string.Join(';', connection.CommandLog));
        await service.CancelAsync(first.Arguments[1]!.ToString()!);
        await firstOpening;
    }

    /// <summary>Отказ связанного лица не раскрывает подробности в подсказке.</summary>
    [Fact]
    public async Task HiddenLinkedPersonDoesNotRevealHint()
    {
        await using var ctx = Render(out var page, out _, false,
            Access(7, 2), Script.Rows(Section(10, "Links")), Script.Rows(Row(100, 10, 7, "Связанное", "Связь")),
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 0), ("Verified", false))));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("a[href$='Dossier.aspx?id=7']")));
        await page.Find("span[data-person-id='7']").MouseEnterAsync();
        Assert.Null(CurrentInfo(page.FindComponent<PersonInfoHint>()));
        Assert.DoesNotContain("Сотрудник:", page.Markup);
    }

    private static BunitContext Render(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, bool edit, params ScriptEntry[] scripts) =>
        RenderCore(out page, out connection, edit, 1, scripts);

    /// <summary>Период для ЮЛ адресуется в реквизиты в исходных границах.</summary>
    [Fact]
    public async Task Pe045JuridicalPeriod()
    {
        await using var ctx = RenderCore(out var page, out _, true, 1, Access(7, 2), Script.Rows(), Employee(), Script.Rows());
        var item = new PersonMenuItem { Id = 9, FormUrl = "/Card.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 1, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var pending = await Start(page, "OpenChangeAsync", item, link);
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var card = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
        var period = JsonDocument.Parse("{\"personID\":7,\"from\":\"2024-02-29\",\"to\":\"2024-02-29\"}").RootElement.Clone();
        Assert.Equal("Accepted", await service.ApplyAsync(card.Arguments[1]!.ToString()!, 1, period));
        await pending;
        var next = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][1];
        var address = new Uri(next.Arguments[0]!.ToString()!);
        Assert.EndsWith("/Requisites.aspx", address.AbsolutePath);
        var request = JuridicalRequisitesRequest.Parse(address);
        Assert.Equal(7, request.PersonId);
        Assert.Equal(1, request.OperationTypeId);
        Assert.Contains("from=2024-02-29", address.Query);
        Assert.Contains("to=2024-02-29", address.Query);
        await service.CancelAsync(next.Arguments[1]!.ToString()!);
    }

    /// <summary>Поздний результат обычного редактора того же лица не перезагружает досье.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe004StaleNaturalRequest(bool cardFirst)
    {
        await using var ctx = RenderForNatural(out var page, out var db, true, Access(7, 2), Script.Rows(),
            Employee(), Script.Rows(), Employee(), Script.Rows(), Access(7, 2), Script.Rows());
        var item = new PersonMenuItem { Id = 9, FormUrl = "/Natural.aspx" };
        var link = PersonDossierLinks.Resolve(item, 7, 2, ctx.Services.GetRequiredService<IConfiguration>(),
            new Uri(ctx.Services.GetRequiredService<NavigationManager>().BaseUri));
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var a = await Start(page, "OpenChangeAsync", item,
            cardFirst ? new PersonDossierLink("http://localhost/Card.aspx?idclient=7", null) : link);
        if (cardFirst)
        {
            var card = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][0];
            var period = JsonDocument.Parse("{\"personID\":7,\"from\":null,\"to\":null}").RootElement.Clone();
            Assert.Equal("Accepted", await service.ApplyAsync(card.Arguments[1]!.ToString()!, 1, period));
            await a;
        }
        var oldId = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1].Arguments[1]!.ToString()!;
        var b = await Start(page, "OpenChangeAsync", item, link);
        var newId = ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"][^1].Arguments[1]!.ToString()!;
        var value = JsonDocument.Parse("[{\"value\":7,\"label\":\"А\",\"sectionId\":9}]").RootElement.Clone();
        var reads = db.CommandLog.Count;
        Assert.Equal("Stale", await service.ApplyAsync(oldId, 1, value));
        Assert.Equal(reads, db.CommandLog.Count);
        Assert.Equal("Accepted", await service.ApplyAsync(newId, 1, value));
        await service.CancelAsync(oldId);
        await Task.WhenAll(a, b).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(db.CommandLog.Count > reads);
    }

    /// <summary>Оба экземпляра формы и реальная полезная нагрузка при потере первой квитанции.</summary>
    [Fact]
    public async Task Pe003LinkDelivery()
    {
        await using var ctx = Render(out var page, out var db, true, Access(7, 2),
            Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(55, 12, 8, "Связь", "До")),
            Access(7, 2), Script.Rows(Section(12, "LinksEmpls")), Script.Rows(Row(55, 12, 8, "Связь", "После")));
        page.WaitForAssertion(() => Assert.Contains("До", page.Markup));
        var pending = page.Find("button[aria-label='Изменить связь']").ClickAsync();
        var opening = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var key = opening.Arguments[1]!.ToString()!;
        var service = ctx.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var before = db.CommandLog.Count;
        await PersonLinkFormTests.DeliverEditedLinkAsync(opening.Arguments[0]!.ToString()!, key, async value =>
        {
            Assert.Equal(55, value[0].GetProperty("value").GetInt32());
            Assert.Equal("Accepted", await service.ApplyAsync(key, 1, value));
            page.WaitForAssertion(() => Assert.Contains("После", page.Markup));
            Assert.Equal(before + 3, db.CommandLog.Count);
            Assert.Single(StateData(page).Rows);
        });
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static BunitContext RenderForNatural(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, bool edit, params ScriptEntry[] scripts) =>
        RenderCore(out page, out connection, edit, 2, scripts);

    private static BunitContext RenderCore(out IRenderedComponent<PersonDossierSections> page,
        out ScriptedConnection connection, bool edit, int personType, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), false);
        var scripted = connection;
        var errors = new ClayErrorService();
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(edit
            ? new Dictionary<string, string?> { ["URI_link_form"] = "http://localhost/Link.aspx" } : []).Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => scripted));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => scripted));
        ctx.Services.AddSingleton(new DbManager("Server=persons", errors, () => scripted));
        ctx.Render<MudPopoverProvider>();
        page = ctx.Render<PersonDossierSections>(parameters => parameters
            .Add(component => component.PersonId, 7)
            .Add(component => component.PersonType, personType)
            .Add(component => component.CurrentUser, new Employee { Id = 4, Language = "ru" })
            .Add(component => component.ShowMainMenu, false));
        return ctx;
    }

    private static async Task<Task> Start(IRenderedComponent<PersonDossierSections> page, string name, params object[] args)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Task? operation = null;
        await page.InvokeAsync(() => { operation = (Task)method.Invoke(page.Instance, args)!; });
        return operation!;
    }

    private static async Task StartEdit(IRenderedComponent<PersonDossierSections> page, int id)
    {
        var data = StateData(page);
        var row = data.Rows.Single(row => row.Id == id);
        var method = page.Instance.GetType().GetMethod("EditPropsAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => { _ = (Task)method.Invoke(page.Instance, [data.Definition, row])!; });
    }

    private static async Task Invoke(IRenderedComponent<PersonDossierSections> page, string name, int id)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, [id])!);
    }

    private static PersonInfo? CurrentInfo(IRenderedComponent<PersonInfoHint> hint) =>
        typeof(PersonInfoHint).GetField("_info", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(hint.Instance) as PersonInfo;

    private static PersonDossierSectionData StateData(IRenderedComponent<PersonDossierSections> page)
    {
        var states = (System.Collections.IEnumerable)page.Instance.GetType().GetField("_states",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(page.Instance)!;
        var state = states.Cast<object>().Single();
        return (PersonDossierSectionData)state.GetType().GetProperty("Data")!.GetValue(state)!;
    }

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Access(int id, int level) => Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", level), ("Verified", true)));
    private static Dictionary<string, object?> Section(int id, string view) => Script.Row(("Id", id), ("PersonType", 1),
        ("ViewName", view), ("Caption", $"Раздел {id}"), ("MinLevelChecked", 0), ("MinLevelNotChecked", 0),
        ("FormUrl", "@link_form"), ("UrlParameters", "@link_p1_Params"));
    private static Dictionary<string, object?> Row(int id, int tab, int link, string linkText, string field, int order = 0) =>
        Script.Row(("Код", id), ("КодВкладки", tab), ("Ссылка", link), ("ТекстСсылки", linkText),
            ("Поле", field), ("Порядок", order));
}
