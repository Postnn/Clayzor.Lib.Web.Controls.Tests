using Bunit;
using Clayzor.Lib.Web.Controls.Components;
using Microsoft.AspNetCore.Components;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Единая строка названия и единственный блок действий окна.</summary>
public class ClayPageHeaderTests
{
    /// <summary>Страницы с меню не создают вторую группу, без меню действия занимают правую ячейку.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HeaderUsesLocationsTypography(bool hasMenu)
    {
        await using var ctx = new BunitContext();
        RenderFragment actions = b => b.AddContent(0, "Оформление");
        var page = ctx.Render<CascadingValue<RenderFragment>>(p => p
            .Add(c => c.Name, "EntityFormActions")
            .Add(c => c.Value, actions)
            .AddChildContent<ClayPageHeader>(header => header
                .Add(h => h.HasMenu, hasMenu)
                .Add(h => h.Title, "Ресурсы")
                .AddChildContent("Поиск")));
        Assert.Single(page.FindAll("h1.clay-page-title.mud-typography-h5"));
        Assert.Equal(hasMenu ? 0 : 1, page.FindAll(".clay-page-bar").Count);
        if (hasMenu)
        {
            Assert.Equal("Ресурсы", page.Find("h1.clay-page-title.mt-2.mb-3").TextContent);
        }
        else
        {
            Assert.Equal("Ресурсы", page.Find(".clay-page-bar__content > h1.clay-page-bar__title").TextContent);
            Assert.Equal("Оформление", page.Find(".clay-page-bar__actions").TextContent);
            Assert.Equal("Поиск", page.Find(".clay-page-bar__commands").TextContent);
        }
    }

    /// <summary>Общий шаблон поиска выводит одну шапку и отделяет команды от результатов.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SearchPageOwnsLayout(bool menu)
    {
        await using var ctx = new BunitContext();
        var focus = ctx.JSInterop.SetupModule("./_content/Clayzor/js/clayEditorFocus.js");
        focus.SetupVoid("focusSearchPage", _ => true).SetVoidResult();
        var page = ctx.Render<ClaySearchPage>(p => p
            .Add(x => x.Title, "Ресурсы")
            .Add(x => x.HasMenu, menu)
            .Add(x => x.Commands, b => b.AddContent(0, "Искать"))
            .AddChildContent("<section>Результаты</section>"));
        Assert.Single(page.FindAll(".clay-search-page h1"));
        Assert.Single(focus.Invocations["focusSearchPage"]);
        page.Render();
        Assert.Single(focus.Invocations["focusSearchPage"]);
        Assert.Equal("Результаты", page.Find(".clay-search-page > section").TextContent);
        Assert.Equal(menu ? 0 : 1, page.FindAll(".clay-page-bar__commands").Count);
        if (!menu) Assert.Equal("Искать", page.Find(".clay-page-bar__commands").TextContent);
    }

    /// <summary>Шапка и вкладка получают общий текст. Скрытие шапки не очищает вкладку.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WindowTitleMatchesForm(bool hide)
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var head = ctx.Render<Microsoft.AspNetCore.Components.Web.HeadOutlet>();
        var page = ctx.Render<ClaySearchPage>(p => p
            .Add(x => x.Title, "Сотрудники")
            .Add(x => x.HideTitle, hide)
            .AddChildContent("Список"));
        head.WaitForAssertion(() => Assert.Equal("Сотрудники", head.Find("title").TextContent));
        if (hide) Assert.Empty(page.FindAll("h1"));
        else Assert.Equal(head.Find("title").TextContent, page.Find("h1").TextContent);
    }
}
