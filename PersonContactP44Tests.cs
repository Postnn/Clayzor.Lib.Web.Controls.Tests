using Bunit;
using Clayzor.Lib.DALC;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки контактов без внешних обработчиков.</summary>
public sealed class PersonContactP44Tests
{
    internal sealed class Client : IPersonContactClient
    {
        internal readonly TaskCompletionSource<string?> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Checks;
        internal readonly List<(PersonContactTarget Target, string Address)> Calls = [];
        internal bool Accept = true;

        /// <inheritdoc />
        public Task<string?> ConfirmAsync(PersonContactTarget target, CancellationToken token)
        {
            Checks++;
            return Ready.Task;
        }

        /// <inheritdoc />
        public Task<bool> SendAsync(PersonContactTarget target, string destination, CancellationToken token)
        {
            Calls.Add((target, destination));
            return Task.FromResult(Accept);
        }
    }

    private static BunitContext Context(Client client, ScriptedConnection db)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton<IPersonContactClient>(client);
        var manager = new DbManager("Server=fixture", null, () => db);
        ctx.Services.AddSingleton(manager);
        ctx.Services.AddKeyedSingleton("DS_person", manager);
        ctx.Services.AddKeyedSingleton("DS_user", manager);
        return ctx;
    }

    private static ScriptEntry Row(int owner = 7, int type = 20, string text = "101") =>
        Script.Rows(Script.Row(("Id", 81), ("OwnerPersonId", owner), ("AccessLevel", 2),
            ("ContactTypeId", type), ("ContactText", text), ("CountryPhoneCode", "7"),
            ("CityPhoneCode", "10"), ("PhoneNumber", "002")));

    /// <summary>Подтверждённый номер отделён от подписи. Повтор, переход и отзыв проверяются до ответа.</summary>
    [Theory]
    [InlineData("accept")]
    [InlineData("changed")]
    [InlineData("address")]
    [InlineData("owner")]
    [InlineData("close")]
    public async Task Phone(string mode)
    {
        using var db = new ScriptedConnection(new([Row(), Row(mode == "owner" ? 9 : 7)]), false);
        var client = new Client();
        await using var ctx = Context(client, db);
        var target = new PersonContactTarget(7, 81, 20, "101", "+710002");
        var page = ctx.Render<PersonContactAction>(args => args.Add(x => x.Target, target));
        Assert.Equal(0, client.Checks);
        var pending = page.Find("button").ClickAsync();
        page.WaitForAssertion(() => Assert.Equal(1, client.Checks));
        Assert.True(page.Find("button").HasAttribute("disabled"));
        await page.Find("button").ClickAsync();
        if (mode == "changed")
        {
            page.Render(args => args.Add(x => x.Target, target with { PersonId = 8 }));
            page.Render(args => args.Add(x => x.Target, target));
        }
        if (mode == "close") await ctx.DisposeComponentsAsync();
        client.Ready.SetResult(mode == "address" ? "101" : "+710002");
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, client.Checks);
        if (mode != "accept") { Assert.Empty(client.Calls); return; }
        var call = Assert.Single(client.Calls);
        Assert.Equal(7, call.Target.PersonId);
        Assert.Equal(3, call.Target.CType);
        Assert.Equal(81, call.Target.ContactId);
        Assert.Equal("+710002", call.Address);
        Assert.NotEqual(call.Target.Text, call.Address);
    }

    /// <summary>Пустые, устаревшие и неоднозначные назначения не получают команды.</summary>
    [Theory]
    [InlineData(-1, "101", "101")]
    [InlineData(20, "101", "+")]
    [InlineData(20, "", "+710002")]
    [InlineData(20, "101", "")]
    [InlineData(41, "IM", "")]
    [InlineData(-3, "MSN", "")]
    [InlineData(40, "a@example.test;bad", "")]
    [InlineData(-2, "a@example.test\r\nb@example.test", "")]
    [InlineData(50, "javascript:void(0)", "")]
    public void NoTarget(int type, string text, string phone) =>
        Assert.Null(new PersonContactTarget(7, 81, type, text, phone).Destination());

    /// <summary>Адресат передаётся по отдельному клику. Отказ поставщика виден.</summary>
    [Theory]
    [InlineData(40, "a@example.test;b@example.test", "a@example.test; b@example.test")]
    [InlineData(-2, "a@example.test", "a@example.test")]
    [InlineData(50, "https://example.test/a", "https://example.test/a")]
    public async Task Other(int type, string text, string address)
    {
        using var db = new ScriptedConnection(new([Row(7, type, text), Row(7, type, text)]), false);
        var client = new Client { Accept = false };
        client.Ready.SetResult(address);
        await using var ctx = Context(client, db);
        var page = ctx.Render<PersonContactAction>(args => args.Add(x => x.Target, new PersonContactTarget(7, 81, type, text, "")));
        await page.Find("button").ClickAsync();
        Assert.Equal(address, Assert.Single(client.Calls).Address);
        Assert.Contains("отклонил", page.Markup);
    }

    /// <summary>Наведение только читает сведения. Чужой ответ на повторную проверку исключает вызов.</summary>
    [Fact]
    public async Task Hint()
    {
        static ScriptEntry[] Info(int id) =>
        [
            Script.Rows(Script.Row(("PersonId", id), ("AccessLevel", 2), ("Verified", true))),
            Script.Rows(Script.Row(("Id", id), ("Name", "Лицо"), ("CardType", 1))),
            Script.Rows(Script.Row(("КодТипаКонтакта", 20), ("ТипКонтакта", "Телефон"),
                ("Контакт", "101"), ("НомерМеждународный", "710002"), ("Порядок", 1))),
            Script.Scalar(0)
        ];
        using var db = new ScriptedConnection(new([..Info(7), ..Info(7), ..Info(8)]), false);
        var client = new Client();
        client.Ready.SetResult("+710002");
        await using var ctx = Context(client, db);
        var popovers = ctx.Render<MudPopoverProvider>();
        var hint = ctx.Render<PersonInfoHint>(args => args.Add(x => x.PersonId, 7));
        await hint.Find("[data-person-id]").MouseEnterAsync();
        var tooltip = hint.FindComponent<MudTooltip>();
        await tooltip.InvokeAsync(() => tooltip.Instance.SetParametersAsync(ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(MudTooltip.Visible)] = true })));
        popovers.WaitForAssertion(() => Assert.Contains("101", popovers.Markup));
        Assert.Equal(0, client.Checks);
        await popovers.Find("button[aria-label='Позвонить']").ClickAsync();
        Assert.Equal(1, client.Checks);
        Assert.Empty(client.Calls);
    }

    /// <summary>Событие, отправленное предыдущей кнопкой, не выбирает нового адресата.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedClick(bool back)
    {
        var owner = back ? 7 : 8;
        using var db = new ScriptedConnection(new([Row(owner), Row(owner)]), false);
        var client = new Client();
        client.Ready.SetResult("+710002");
        await using var ctx = Context(client, db);
        var target = new PersonContactTarget(7, 81, 20, "101", "+710002");
        var page = ctx.Render<PersonContactAction>(args => args.Add(x => x.Target, target));
        var old = page.FindComponent<Clayzor.Lib.Web.Controls.Components.ClayButton>().Instance.OnClick;
        page.Render(args => args.Add(x => x.Target, target with { PersonId = 8 }));
        if (back) page.Render(args => args.Add(x => x.Target, target));
        await page.InvokeAsync(() => old.InvokeAsync());
        Assert.Empty(client.Calls);
        Assert.Empty(db.CommandLog);
        await page.Find("button").ClickAsync();
        Assert.Equal(owner, Assert.Single(client.Calls).Target.PersonId);
    }
}
