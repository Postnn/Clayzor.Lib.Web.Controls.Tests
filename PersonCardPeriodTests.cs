using System.Globalization;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P22: свободный диапазон, границы и диалог без записи.</summary>
public sealed class PersonCardPeriodTests
{
    /// <summary>Инициализирует русские сопоставления колонок.</summary>
    public PersonCardPeriodTests() => DapperColumnMapper.Initialize();

    /// <summary>1980/2050 открыты, исключительная До вычитается один раз, дата и Kind не смещаются.</summary>
    [Fact]
    public void ChoiceConvertsExclusiveToInclusiveOnce()
    {
        var open = PersonCardPeriodData.ToChoice(Row(1, 1, new DateTime(1980, 1, 1), new DateTime(2050, 1, 1)));
        Assert.Equal((1, null, null), (open!.PersonId, open.From, open.To));
        var leap = PersonCardPeriodData.ToChoice(Row(7, 1, new DateTime(2024, 2, 29), new DateTime(2024, 3, 2)));
        Assert.Equal(new DateTime(2024, 2, 29), leap!.From);
        Assert.Equal(new DateTime(2024, 3, 1), leap.To);
        Assert.Equal(DateTimeKind.Unspecified, leap.From.Value.Kind);
        Assert.Equal(leap, PersonCardPeriodData.ToChoice(Row(7, 1, leap.From, leap.To.Value.AddDays(1))));
        Assert.Null(PersonCardPeriodData.ToChoice(Row(7, 1, new DateTime(2050, 1, 1), null)));
        Assert.Null(PersonCardPeriodData.ToChoice(Row(7, 0, DateTime.Today, DateTime.Today.AddDays(1))));
    }

    /// <summary>Ru/et сохраняют один день при вводе/повторном открытии; пустая дата остаётся null.</summary>
    [Fact]
    public void DateInputRoundTripKeepsDayInRuAndEt()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (var language in new[] { "ru-RU", "et-EE" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(language);
                Assert.True(ClayDateText.TryParse("03.04.2024", DateTime.Today, out var value));
                Assert.Equal(new DateTime(2024, 4, 3), value);
                Assert.True(ClayDateText.TryParse(value?.ToString("dd.MM.yyyy"), DateTime.Today, out var repeated));
                Assert.Equal(value, repeated);
                Assert.True(ClayDateText.TryParse("", DateTime.Today, out var empty));
                Assert.Null(empty);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    /// <summary>Неверный диапазон и отмена не вызывают SQL; пустая дата не превращается в сегодня.</summary>
    [Fact]
    public async Task InvalidRangeAndCancelDoNotReadOrWrite()
    {
        await using var ctx = Render(out var page, out var connection);
        Set(page, "_from", new DateTime(2024, 4, 4));
        Set(page, "_to", new DateTime(2024, 4, 3));
        await Invoke(page, "AcceptAsync");
        page.Render();
        Assert.Contains("Дата начала не может быть больше", page.Markup);
        Assert.Empty(connection.CommandLog);
        await Invoke(page, "CancelAsync");
        Assert.Empty(connection.CommandLog);
        Assert.Single(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Null(PersonCardPeriodData.ToChoice(null));
    }

    /// <summary>Один включительный день допустим, включая високосную дату и границу перед 2050 годом.</summary>
    [Theory]
    [InlineData(2024, 2, 29)]
    [InlineData(2049, 12, 31)]
    public async Task EqualInclusiveDaysSurviveSqlRoundTrip(int year, int month, int day)
    {
        var from = new DateTime(year, month, day);
        await using var ctx = Render(out var page, out var connection,
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true))),
            Script.Rows(Script.Row(("PersonId", 7), ("Valid", 1), ("From", from), ("To", from.AddDays(1)))));
        var inputs = page.FindAll("input");
        inputs[0].Change(from.ToString("dd.MM.yyyy"));
        inputs[1].Change(from.ToString("dd.MM.yyyy"));
        await page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        Assert.Equal(from, connection.ParameterLog[^1]["From"]);
        Assert.Equal(from.AddDays(1), connection.ParameterLog[^1]["To"]);
        var call = Assert.Single(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        var value = call.Arguments[^1];
        Assert.Equal(from, value?.GetType().GetProperty("From")?.GetValue(value));
        Assert.Equal(from, value?.GetType().GetProperty("To")?.GetValue(value));
    }

    /// <summary>Ошибочный ручной ввод запрещает SQL и возврат прежней либо открытой даты.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidManualDateCannotReturnPreviousOrOpenValue(bool hasAcceptedValue)
    {
        await using var ctx = Render(out var page, out var connection,
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true))),
            Script.Rows(Script.Row(("PersonId", 7), ("Valid", 1),
                ("From", new DateTime(2024, 4, 3)), ("To", new DateTime(2024, 4, 5)))));
        if (hasAcceptedValue)
        {
            page.FindAll("input")[0].Change("03.04.2024");
            page.FindAll("input")[1].Change("04.04.2024");
        }
        page.FindAll("input")[1].Change("31.02.2024");
        await page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        Assert.Contains("Некорректная дата", page.Markup);
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Empty(connection.CommandLog);
    }

    /// <summary>Поздний ответ старого лица не возвращается; следующие команды Б и А работают независимо.</summary>
    [Fact]
    public async Task PersonChangeDuringPendingReadRejectsOldResultAndAllowsNextCommands()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldPeriod = new ScriptEntry
        {
            Rows = [Script.Row(("PersonId", 7), ("Valid", 1),
                ("From", new DateTime(2024, 4, 3)), ("To", new DateTime(2024, 4, 5)))],
            Started = started,
            Release = release,
            IgnoreCancellation = true
        };
        await using var ctx = Render(out var page, out _,
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true))), oldPeriod,
            Script.Rows(Script.Row(("PersonId", 8), ("AccessLevel", 2), ("Verified", true))),
            Script.Rows(Script.Row(("PersonId", 8), ("Valid", 1),
                ("From", new DateTime(2024, 5, 10)), ("To", new DateTime(2024, 5, 12)))),
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true))),
            Script.Rows(Script.Row(("PersonId", 7), ("Valid", 1),
                ("From", new DateTime(2024, 6, 3)), ("To", new DateTime(2024, 6, 4)))));
        page.FindAll("input")[0].Change("03.04.2024");
        page.FindAll("input")[1].Change("04.04.2024");
        var oldCommand = page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        SetClient(page, "8");
        release.TrySetResult();
        await oldCommand;
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);

        page.FindAll("input")[0].Change("10.05.2024");
        page.FindAll("input")[1].Change("11.05.2024");
        await page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        var calls = ctx.JSInterop.Invocations["clayDialogResult.finish"];
        var value = Assert.Single(calls).Arguments[^1];
        Assert.Equal(8, value?.GetType().GetProperty("PersonID")?.GetValue(value));
        Assert.Equal(new DateTime(2024, 5, 11), value?.GetType().GetProperty("To")?.GetValue(value));

        SetClient(page, "7");
        page.FindAll("input")[0].Change("03.06.2024");
        page.FindAll("input")[1].Change("03.06.2024");
        await page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        Assert.Equal(2, calls.Count);
        value = calls[^1].Arguments[^1];
        Assert.Equal(7, value?.GetType().GetProperty("PersonID")?.GetValue(value));
        Assert.Equal(new DateTime(2024, 6, 3), value?.GetType().GetProperty("To")?.GetValue(value));
    }

    /// <summary>Адресный Clay-вызов передаёт типизированный объект через returnValue.</summary>
    [Fact]
    public async Task ClayCardReturnsTypedPeriodThroughAdvancedChannel()
    {
        await using var ctx = RenderAt(
            "http://localhost/Card.aspx?idclient=7&return=1&requestId=0123456789abcdef0123456789abcdef&returnOrigin=http%3A%2F%2Flocalhost",
            out var page, out _,
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true))),
            Script.Rows(Script.Row(("PersonId", 7), ("Valid", 1),
                ("From", new DateTime(2024, 4, 3)), ("To", new DateTime(2024, 4, 5)))));
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        page.FindAll("input")[0].Change("03.04.2024");
        page.FindAll("input")[1].Change("04.04.2024");
        await page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Equal("0123456789abcdef0123456789abcdef", call.Arguments[0]);
        Assert.Equal(7, call.Arguments[^1]?.GetType().GetProperty("PersonID")?.GetValue(call.Arguments[^1]));
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
    }

    /// <summary>Успешный диалог возвращает PersonID/From/To и выполняет только read-only SELECT.</summary>
    [Fact]
    public async Task AcceptedDialogReturnsChoiceWithoutDml()
    {
        await using var ctx = Render(out var page, out var connection,
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true))),
            Script.Rows(Script.Row(("PersonId", 7), ("Valid", 1),
                ("From", new DateTime(2024, 4, 3)), ("To", new DateTime(2024, 4, 5)))));
        var inputs = page.FindAll("input");
        inputs[0].Change("03.04.2024");
        inputs[1].Change("04.04.2024");
        await page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        var call = Assert.Single(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        var value = call.Arguments[^1];
        Assert.Equal(7, value?.GetType().GetProperty("PersonID")?.GetValue(value));
        Assert.Equal(new DateTime(2024, 4, 3), value?.GetType().GetProperty("From")?.GetValue(value));
        Assert.Equal(new DateTime(2024, 4, 4), value?.GetType().GetProperty("To")?.GetValue(value));
        Assert.Equal(new DateTime(2024, 4, 3), connection.ParameterLog[^1]["From"]);
        Assert.Equal(new DateTime(2024, 4, 5), connection.ParameterLog[^1]["To"]);
        Assert.DoesNotContain(connection.CommandLog, sql => sql.StartsWith("INSERT") || sql.StartsWith("UPDATE") || sql.StartsWith("DELETE"));
    }

    private static BunitContext Render(out IRenderedComponent<Card> page, out ScriptedConnection connection,
        params ScriptEntry[] scripts) => RenderAt(null, out page, out connection, scripts);

    private static BunitContext RenderAt(string? address, out IRenderedComponent<Card> page,
        out ScriptedConnection connection, params ScriptEntry[] scripts)
    {
        connection = new ScriptedConnection(new Queue<ScriptEntry>(scripts), false);
        var scripted = connection;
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
        navigation.NavigateTo(address ?? "http://localhost/Card.aspx?idclient=7");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", null, () => scripted));
        page = ctx.Render<Card>();
        page.Instance.GetType().GetProperty("ClientId",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(page.Instance, "7");
        page.Render();
        return ctx;
    }

    private static async Task Invoke(IRenderedComponent<Card> page, string name)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, null)!);
    }

    private static void SetClient(IRenderedComponent<Card> page, string id)
    {
        page.Instance.GetType().GetProperty("ClientId",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(page.Instance, id);
        page.Instance.GetType().GetMethod("OnParametersSet",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(page.Instance, null);
        page.Render();
    }

    private static void Set(IRenderedComponent<Card> page, string name, object? value) =>
        page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(page.Instance, value);

    private static PersonCardPeriodRow Row(int id, int valid, DateTime? from, DateTime? to) =>
        new() { PersonId = id, Valid = valid, From = from, To = to };

    /// <summary>Смена только канала запрещает передачу периода старого владельца.</summary>
    [Fact]
    public async Task Pe044ChangedReturnChannel()
    {
        const string url = "http://localhost/Card.aspx?idclient=7&return=1&requestId=";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptEntry Access() => Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true)));
        var row = Script.Row(("PersonId", 7), ("Valid", 1), ("From", new DateTime(2024, 4, 3)), ("To", new DateTime(2024, 4, 5)));
        await using var ctx = RenderAt(url + "old", out var page, out _, Access(),
            new ScriptEntry { Rows = [row], Started = started, Release = release, IgnoreCancellation = true }, Access(), Script.Rows(row));
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        var pending = page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(url + "new");
        page.Render();
        release.SetResult();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        await page.FindAll("button").Single(button => button.TextContent.Contains("Создать")).ClickAsync();
        Assert.Equal("new", Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]).Arguments[0]);
    }
}
