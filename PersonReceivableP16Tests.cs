using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Persons.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет сводку и отдельный допуск к отчёту без открытия рабочего URL.</summary>
public sealed class PersonReceivableP16Tests
{
    private static ScriptEntry Value(object value) => Script.Rows(Script.Row(("Value", value)));
    private static PersonAccessSnapshot Access(int id) => new(id, (PersonAccessLevel)2, false);

    private static BunitContext Context(ScriptedConnection? accounting, ScriptedConnection persons)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_Report"] = "https://report.test/ReportServer" }).Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=fixture", null, () => persons));
        if (accounting != null)
            ctx.Services.AddKeyedSingleton("DS_Buh", new DbManager("Server=fixture", null, () => accounting));
        return ctx;
    }

    /// <summary>При смене лица прежнее право не переносится. Повторный отказ до открытия исключает вызов.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecheckBeforeOpen(bool allowed)
    {
        using var persons = new ScriptedConnection(new([Script.Rows(Script.Row(("PersonId", 9), ("AccessLevel", 2),
            ("PersonType", 1), ("Verified", false)))]), false);
        using var accounting = new ScriptedConnection(new([Value(""), Value("Только текст"), Value(0),
            Value("С отчётом"), Value(1), Value("Обновлено"), Value(allowed ? 1 : 0)]), false);
        await using var ctx = Context(accounting, persons);
        var page = ctx.Render<PersonReceivableSummary>(args => args.Add(x => x.Access, Access(7))
            .Add(x => x.Actor, new Employee { Id = 4 }));
        Assert.DoesNotContain("задолженность", page.Markup);
        Assert.Single(accounting.CommandLog);
        page.Render(args => args.Add(x => x.Access, Access(8)));
        Assert.Contains("Только текст", page.Markup);
        Assert.Empty(page.FindAll("button"));
        page.Render(args => args.Add(x => x.Access, Access(9)));
        Assert.DoesNotContain("Только текст", page.Markup);
        await page.Find("button").ClickAsync();
        Assert.Contains("Обновлено", page.Markup);
        Assert.Equal([7, 8, 8, 9, 9, 9, 9], accounting.ParameterLog.Select(x => (int)x["PersonId"]!));
        Assert.All(accounting.ParameterLog, args => Assert.Equal(4, args["Actor"]));
        var calls = ctx.JSInterop.Invocations["clayFormWindow.open"];
        if (allowed)
        {
            var call = Assert.Single(calls);
            Assert.Equal("https://report.test/ReportServer?/Buh/Receivables&rc:parameters=false&rs:ClearSession=true&PersonId=9", call.Arguments[0]);
            Assert.Equal("receivable_9", call.Arguments[1]);
        }
        else
        {
            Assert.Empty(calls);
            Assert.Empty(page.FindAll("button"));
        }
    }

    /// <summary>Нет подключения, нет прав или ошибка чтения. Чужая сводка не остаётся.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedRead(bool configured)
    {
        using var persons = new ScriptedConnection(new(), false);
        using var accounting = new ScriptedConnection(new([Value("Старая сумма"), Value(0),
            Script.Error(SqlExceptionFactory.Create(229, "denied"))]), false);
        await using var ctx = Context(configured ? accounting : null, persons);
        var page = ctx.Render<PersonReceivableSummary>(args => args.Add(x => x.Access, Access(7))
            .Add(x => x.Actor, new Employee { Id = 4 }));
        if (configured) Assert.Contains("Старая сумма", page.Markup);
        page.Render(args => args.Add(x => x.Access, Access(8)));
        Assert.DoesNotContain("Старая сумма", page.Markup);
        if (configured) Assert.Contains("Сведения о задолженности недоступны", page.Markup);
        else Assert.Empty(page.FindAll(".mud-alert"));
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
    }

    /// <summary>Поздний ответ по А после перехода к Б не вызывает проверку отчёта для А.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task LateResponse(bool fail, bool report)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var persons = new ScriptedConnection(new(), false);
        var scripts = new Queue<ScriptEntry>();
        if (report) scripts.Enqueue(Value("Сумма А"));
        scripts.Enqueue(new ScriptEntry
        {
            Rows = [Script.Row(("Value", report ? (object)1 : "Сумма А"))], Started = started,
            Release = release, IgnoreCancellation = true,
            Exception = fail ? SqlExceptionFactory.Create(229, "denied") : null
        });
        scripts.Enqueue(Value("Сумма Б"));
        scripts.Enqueue(Value(0));
        using var accounting = new ScriptedConnection(scripts, false);
        await using var ctx = Context(accounting, persons);
        var page = ctx.Render<PersonReceivableSummary>(args => args.Add(x => x.Access, Access(7))
            .Add(x => x.Actor, new Employee { Id = 4 }));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            page.Render(args => args.Add(x => x.Access, Access(8)));
            Assert.DoesNotContain("Сумма А", page.Markup);
        }
        finally { release.SetResult(); }
        page.WaitForAssertion(() => Assert.Contains("Сумма Б", page.Markup));
        Assert.DoesNotContain("Сумма А", page.Markup);
        int[] expected = report ? [7, 7, 8, 8] : [7, 8, 8];
        Assert.Equal(expected, accounting.ParameterLog.Select(x => (int)x["PersonId"]!));
        Assert.DoesNotContain("недоступны", page.Markup);
    }

    /// <summary>Отзыв права лица до клика исключает новое чтение суммы и открытие окна.</summary>
    [Fact]
    public async Task PersonDenied()
    {
        using var persons = new ScriptedConnection(new([Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 0)))]), false);
        using var accounting = new ScriptedConnection(new([Value("Сумма А"), Value(1)]), false);
        await using var ctx = Context(accounting, persons);
        var page = ctx.Render<PersonReceivableSummary>(args => args.Add(x => x.Access, Access(7))
            .Add(x => x.Actor, new Employee { Id = 4 }));
        await page.Find("button").ClickAsync();
        Assert.DoesNotContain("Сумма А", page.Markup);
        Assert.Contains("недоступны", page.Markup);
        Assert.Equal(2, accounting.CommandLog.Count);
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
    }
}
