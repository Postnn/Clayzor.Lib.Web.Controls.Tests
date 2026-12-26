using System.Text.Json;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет адресацию и внешние форматы результата Persons.</summary>
public class PersonDialogTests
{
    /// <summary>Кириллица, кавычки, амперсанд и пустая подпись сохраняются в обоих форматах.</summary>
    [Fact]
    public void SelectionRoundTripAndLegacyText()
    {
        var choices = new[] { new PersonChoice(7, "ООО \"Ромашка\" & Ко"), new PersonChoice(8, "") };
        var json = PersonDialogResult.SelectionJson(choices);
        var restored = PersonDialogResult.ParseSelection(json);
        Assert.Equal(choices, restored);
        Assert.Equal($"7\u001F{choices[0].Label}", PersonDialogResult.LegacyText(choices[0]));
        Assert.Equal("8\u001F", PersonDialogResult.LegacyText(choices[1]));
        Assert.Empty(PersonDialogResult.ParseSelection("[]"));
        Assert.Empty(PersonDialogResult.ParseSelection(json.Replace("7", "7").Replace("8", "7")));
        Assert.Empty(PersonDialogResult.ParseSelection("null"));
    }

    /// <summary>Одинаковый control в двух вкладках получает каждый свой выбор один раз.</summary>
    [Fact]
    public async Task TwoTabsAndMissingOwnerAreIsolated()
    {
        var registry = new ClayDialogRegistry(TimeProvider.System);
        var coordinator = new PersonDialogCoordinator(registry);
        var received = new List<int>();
        var first = coordinator.Select("owner", "field", choices => { received.Add(choices.Single().Id); return Task.CompletedTask; });
        var second = coordinator.Select("owner", "field", choices => { received.Add(choices.Single().Id); return Task.CompletedTask; });
        Assert.True(await registry.DeliverAsync("owner", first,
            new("select", "field", PersonDialogResult.SelectionJson([new(7, "А")]))));
        Assert.True(await registry.DeliverAsync("owner", second,
            new("select", "field", PersonDialogResult.SelectionJson([new(8, "Б")]))));
        Assert.Equal([7, 8], received);
        Assert.False(await registry.DeliverAsync("owner", first,
            new("select", "field", PersonDialogResult.SelectionJson([new(9, "Поздний")]))));
        coordinator.Cancel(second);
        Assert.False(await registry.DeliverAsync("owner", second,
            new("select", "field", PersonDialogResult.SelectionJson([new(10, "Закрытый")]))));
        Assert.Equal([7, 8], received);
    }

    /// <summary>Пустой выбор не вызывает действие, а секция обновляется один раз без callback выбора.</summary>
    [Fact]
    public async Task EmptySelectionAndSingleSectionRefresh()
    {
        var registry = new ClayDialogRegistry(TimeProvider.System);
        var coordinator = new PersonDialogCoordinator(registry);
        var selections = 0;
        var key = coordinator.Select("owner", "field", _ => { selections++; return Task.CompletedTask; });
        Assert.True(await registry.DeliverAsync("owner", key, new("select", "field", "[]")));
        Assert.Equal(0, selections);
        var refresh = 0;
        var section = coordinator.Section("owner", 7, 7, () => { refresh++; return Task.CompletedTask; });
        Assert.False(await coordinator.CompleteSectionAsync("owner", section, 8, 7));
        Assert.True(await coordinator.CompleteSectionAsync("owner", section, 7, 7));
        Assert.False(await coordinator.CompleteSectionAsync("owner", section, 7, 7));
        Assert.Equal(1, refresh);
        Assert.Equal(0, selections);
    }

    /// <summary>Типизированные параметры различают Browse, MVC, Legacy и раздел.</summary>
    [Fact]
    public void EntryModesAndStartValidation()
    {
        var entry = PersonDialogEntry.Parse(new Uri(
            "http://localhost/Persons/Search.aspx?return=1&control=field&clid=20&sectionId=7&ids=1,2"),
            new ConfigurationBuilder().Build());
        Assert.Equal(PersonReturnMode.Mvc, entry.Return);
        Assert.Equal(20, entry.Clid);
        Assert.Equal(7, entry.SectionId);
        Assert.Equal([1, 2], entry.SelectedIds);
        var legacy = PersonDialogEntry.Parse(new Uri("http://localhost/Persons/Search.aspx?return=1"),
            new ConfigurationBuilder().Build());
        Assert.Equal(PersonReturnMode.Legacy, legacy.Return);
        var current = new Uri("http://localhost/Persons");
        var context = JsonSerializer.Serialize(new { url = "/Search.aspx?return=1&control=field", type = "POST" });
        Assert.Equal("/Search.aspx?return=1&control=field", PersonDialogEntry.Start(current, context));
        Assert.Null(PersonDialogEntry.Start(current, JsonSerializer.Serialize(new { url = "https://invalid.example/callback" })));
        Assert.Null(PersonDialogEntry.Start(current, JsonSerializer.Serialize(new { url = "/Dossier.aspx?id=1" })));
        Assert.Null(PersonDialogEntry.Start(current, JsonSerializer.Serialize(new { url = "javascript:alert(1)" })));
    }

    /// <summary>Start endpoint возвращает локальный redirect, а внешний callback получает 400.</summary>
    [Fact]
    public void StartEndpointUsesOnlyLocalRoute()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost", 9081);
        context.Request.PathBase = "/Persons";
        context.Request.QueryString = new QueryString("?clientContext=" + Uri.EscapeDataString(
            JsonSerializer.Serialize(new { url = "/Search.aspx?return=1" })));
        var redirect = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult>(PersonDialogEndpoints.Start(context));
        Assert.Equal("/Search.aspx?return=1", redirect.Url);
        context.Request.QueryString = new QueryString("?clientContext=" + Uri.EscapeDataString(
            JsonSerializer.Serialize(new { url = "https://invalid.example/callback" })));
        Assert.Equal(400, ((IStatusCodeHttpResult)PersonDialogEndpoints.Start(context)).StatusCode);
    }

    /// <summary>items разрешён только для Clay; отсутствие return, дубли и смешанные каналы отклоняются.</summary>
    [Fact]
    public void EntryValidatesTransportAndDeliveryChannel()
    {
        const string id = "0123456789abcdef0123456789abcdef";
        var items = PersonDialogEntry.Parse(new Uri(
            $"http://localhost/Search.aspx?return=1&returnFormat=items&requestId={id}&returnOrigin=http%3A%2F%2Flocalhost"),
            new ConfigurationBuilder().Build());
        Assert.Equal(PersonReturnMode.Clay, items.Return);
        Assert.Equal("items", items.ReturnFormat);
        Assert.True(items.CanDeliver);

        var legacy = PersonDialogEntry.Parse(new Uri("http://localhost/Search.aspx?return=1"), new ConfigurationBuilder().Build());
        Assert.False(legacy.CanDeliver);
        Assert.NotNull(legacy.DeliveryError);

        foreach (var url in new[]
        {
            $"http://localhost/Search.aspx?requestId={id}&returnOrigin=http%3A%2F%2Flocalhost",
            $"http://localhost/Search.aspx?return=1&control=field&returnFormat=items",
            $"http://localhost/Search.aspx?return=1&requestId={id}&requestId={id}&returnOrigin=http%3A%2F%2Flocalhost",
            $"http://localhost/Search.aspx?return=1&requestId={id}&returnOrigin=http%3A%2F%2Flocalhost&returnAck=2",
            $"http://localhost/Search.aspx?return=0&requestId={id}&returnOrigin=http%3A%2F%2Flocalhost"
        })
            Assert.Throws<FormatException>(() => PersonDialogEntry.Parse(new Uri(url), new ConfigurationBuilder().Build()));
    }

    /// <summary>Служебное действие не подтверждает доставку выбора.</summary>
    [Theory]
    [InlineData("version")]
    [InlineData("signal")]
    public void Pe049ServiceProbeIsNotReturn(string name)
    {
        var entry = PersonDialogEntry.Parse(new Uri("http://localhost/Search?return=1&control=p&callbackkey=a&callbackUrl=" +
            Uri.EscapeDataString("DialogResult.ashx?" + name + "=1")), new ConfigurationBuilder().Build());
        Assert.False(entry.CanDeliver);
    }
}
