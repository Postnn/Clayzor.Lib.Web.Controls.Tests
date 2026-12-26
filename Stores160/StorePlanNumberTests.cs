using Bunit;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Web;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>UI-03. Вторая перестановка по номеру, прочитанному пользователем в таблице.</summary>
public sealed class StorePlanNumberTests
{
    /// <summary>После перемещения в начало видимый номер годится и для Enter, и для кнопки.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task OriginalNumber(bool enter)
    {
        await using var b = new BunitContext();
        var nav = new FakeNavigationManager();
        nav.NavigateTo("http://localhost/StoreOrder?id=1&selected=2,4");
        var remote = new ScriptedConnection(new(), false) { Respond = cmd => !cmd.Parameters.Contains("Report")
            ? Script.Rows(Script.Row(("Id",1),("Name","План")))
            : Script.Rows(Enumerable.Range(1,5).Select(i => Script.Row(("Id",i),("Position",i*10),("Name",$"Склад {i:00}"))).ToArray()) };
        StoreActionTests.Setup(b, nav, remote);
        var page = b.Render<StoreOrder>();
        void Command(string name) => page.FindAll("button").Single(x => x.TextContent.Trim()==name).Click();
        async Task Insert(string target)
        {
            page.Find("#store-target").Input(target);
            if (enter) await page.Find("#store-target").KeyDownAsync(new KeyboardEventArgs { Key="Enter" });
            else Command("Вставить после");
        }
        string[] Order() => page.FindAll("tbody tr").Where(r => r.TextContent.Contains("Склад "))
            .Select(r => r.QuerySelectorAll("td").Single(c => c.TextContent.Trim().StartsWith("Склад ")).TextContent.Trim()[^2..]).ToArray();
        void Toggle(string name) => page.FindAll("tbody tr").Single(x => x.TextContent.Contains("Склад "+name))
            .QuerySelector("[role=checkbox]")!.Click();
        await Insert("0");
        Assert.Equal(["02","04","01","03","05"], Order());
        Command("Исключить");
        Command("Отменить исключение");
        Toggle("05");
        Toggle("02");
        Toggle("04");
        await Insert("5");
        Assert.Contains("Не найдена однозначная цель", page.Markup);
        Assert.Equal(["02","04","01","03","05"], Order());
        var visible = page.FindAll("tbody tr").Single(x => x.TextContent.Contains("Склад 02"))
            .QuerySelectorAll("td")[1].TextContent.Trim();
        await Insert(visible);
        Assert.Equal(["02","05","04","01","03"], Order());
        Assert.Equal("2", visible);
        Assert.Equal(0, remote.CommittedTransactions);
    }
}
