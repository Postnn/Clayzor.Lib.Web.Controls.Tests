using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Resources;
using Kesco.App.Web.Resources.Components.Pages;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public partial class ResourcePageTests
{
    /// <summary>Отмена перечитывает только подтверждённый снимок. Исчезновение и сбой не стирают ввод.</summary>
    [Theory]
    [InlineData("fresh")]
    [InlineData("missing")]
    [InlineData("sql")]
    [InlineData("stay")]
    public async Task CardReloadIsAtomic(string outcome)
    {
        await using var ctx = new BunitContext();
        var original = Row(220, "Исходное");
        original["Editable"] = true;
        var replacement = outcome switch
        {
            "fresh" => Script.Rows(Row(220, "Обновлённое")),
            "sql" => Script.Error(SqlExceptionFactory.Create(53, "offline")),
            _ => Script.Rows()
        };
        var db = Prepare(ctx, [Script.Rows(original), replacement], "");
        var provider = ctx.Render<MudDialogProvider>();
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input("Мой ввод");
        var opening = page.InvokeAsync(() => page.FindAll("button").Single(b => b.TextContent.Trim()=="Отмена").ClickAsync(new MouseEventArgs()));
        provider.WaitForElement(".clay-editor-cancel-dialog");
        var button = outcome == "stay" ? "Продолжить редактирование" : "Отменить мои изменения и загрузить из БД";
        await provider.FindAll("button").Single(x => x.TextContent.Trim() == button).ClickAsync(new MouseEventArgs());
        await opening.WaitAsync(TimeSpan.FromSeconds(4));
        page.WaitForAssertion(() => Assert.Equal(outcome == "fresh" ? "Обновлённое" : "Мой ввод",
            page.Find(".resource-data textarea").TextContent));
        Assert.Equal(outcome != "fresh", page.FindComponent<ResourceCard>().Instance.Modified);
        Assert.Equal(outcome == "stay" ? 1 : 2, db.CommandLog.Count);
        Assert.All(db.CommandLog, s => Assert.DoesNotContain("UPDATE dbo.",s));
        Assert.Empty(ctx.JSInterop.Invocations["resourceCard.saved"]);
    }

    /// <summary>Не публикует успех и не закрывает окно после отзыва прав или сбоя чтения.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevokedAccessPreservesInput(bool offline)
    {
        await using var ctx = new BunitContext();
        var row = Row(220, "Исходное");
        row["Editable"] = true;
        var db = Prepare(ctx, [Script.Rows(row), Script.Rows()], "");
        using var remote = new ScriptedConnection(new([offline
            ? Script.Error(SqlExceptionFactory.Create(53,"offline")) : Script.Rows()]), false);
        ctx.Services.AddKeyedSingleton("DS_person",new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote));
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input("Изменено");
        await page.FindAll("button").Single(x => x.TextContent.Trim()=="Применить").ClickAsync(new MouseEventArgs());
        Assert.True(page.FindComponent<ResourceCard>().Instance.Modified);
        Assert.Equal("Изменено",page.Find(".resource-data textarea").TextContent);
        Assert.Contains("Исходное",page.Find("[data-clay-tree-caption]").TextContent);
        Assert.Single(remote.CommandLog);
        Assert.Equal(2,db.CommandLog.Count);
        Assert.Empty(ctx.JSInterop.Invocations["window.close"]);
    }

    /// <summary>Без правок, с одними пробелами и после возврата к исходному значению нет записи.</summary>
    [Fact]
    public async Task InputRoundTripAndBlank()
    {
        await using var ctx = new BunitContext();
        var row = Row(220, "Имя");
        row["Editable"] = true;
        var db = Prepare(ctx, [Script.Rows(row)], "");
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input("   ");
        await page.FindAll("button").Single(x => x.TextContent.Trim()=="Применить").ClickAsync(new MouseEventArgs());
        Assert.Contains("Укажите наименование",page.Markup);
        page.Find(".resource-data textarea").Input("Имя");
        Assert.False(page.FindComponent<ResourceCard>().Instance.Modified);
        Assert.True(page.FindAll("button").Single(x=>x.TextContent.Trim()=="Применить").HasAttribute("disabled"));
        Assert.Single(db.CommandLog);
    }
}
