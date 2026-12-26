using Bunit;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Web;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки состава, порядка и назначений элементов. Геометрия снимается отдельно в Chrome.</summary>
public sealed class StoreUiLayoutTests
{
    private static ScriptedConnection Source()=>new(new(),false){Respond=StoreUiBrowserTests.Reply};
    private static void Setup(BunitContext b,string route)
    {
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/"+route);
        StoreActionTests.Setup(b,nav,Source(),Source());
    }

    /// <summary>Панель, период и поля для всех вариантов V4. Проверка повторного выбора типа.</summary>
    [Theory,InlineData(1),InlineData(2),InlineData(3),InlineData(8),InlineData(42)]
    public async Task Card(int id)
    {
        await using var b=new BunitContext();
        Setup(b,"Store?id="+id);
        var page=b.Render<StoreEditor>();
        var rows=page.Find(".store-card").Children;
        Assert.True(rows[0].ClassList.Contains("store-reports"));
        Assert.True(rows[1].ClassList.Contains("store-period"));
        Assert.Equal(2,page.FindAll(".store-period input").Count);
        Assert.Equal(id==2,page.FindAll("#store-iban").Count==1);
        Assert.Equal(id!=42,page.FindAll("textarea#store-branch").Count==1);
        Assert.Single(page.FindAll("textarea#store-note"));
        var labels=page.FindComponents<StoreField>().Select(x=>x.Instance.Label).ToArray();
        if(id==42)
            Assert.Equal(["Тип склада","Место хранения","Хранитель","Распорядитель","Подразделение распорядителя","Ресурс","Договор"],labels);
        else Assert.Equal(["Тип склада","Банк","Распорядитель","Валюта"],labels);
        var type=page.FindComponents<StoreField>().First();
        await type.InvokeAsync(()=>type.Instance.Changed.InvokeAsync(new StoreOption{Id=id==2?21:2,Root=4}));
        Assert.Equal(id!=2,page.FindAll("#store-iban").Count==1);
        Assert.Equal(id==2,page.FindComponents<StoreField>().Any(f=>f.Instance.Label=="Место хранения"));
        Assert.Single(page.FindAll(".store-period"));
    }

    /// <summary>Размер страницы остаётся параметром грида. До выдачи нет дублирующих описаний.</summary>
    [Theory,InlineData("clid=11"),InlineData("StoreSize=35")]
    public async Task PageSize(string query)
    {
        await using var v=new StoreStageScreen(query,Source(),profile:new(){{"StoreSrchResults","35"}});
        Assert.DoesNotContain("Размер страницы",v.Page.Markup);
        Assert.DoesNotContain("Введите фрагмент названия",v.Page.Markup);
        await v.Page.Find(".clay-search-input").KeyDownAsync(new KeyboardEventArgs{Key="Enter"});
        Assert.Equal(35,v.Page.FindComponent<ClayGrid<StoreDirectoryRow>>().Instance.Options.PageSize);
        Assert.DoesNotContain("Размер страницы (",v.Page.Markup);
    }

    /// <summary>Один общий текст, все режимы и параметры выбора. Настройка с отменой не очищает ввод.</summary>
    [Fact]
    public async Task SearchLayout()
    {
        await using var v=new StoreStageScreen("clid=11",Source());
        v.Page.Find(Store146Screen.Field).Input("Склад");
        await v.Click(".store-expand");
        Assert.Equal("Text Stores Valid Type Storage Name Iban Keeper Manager MngrDpt Agrmnt Rsrc Dprt Descr Query",
            string.Join(" ",v.Page.FindAll("[data-condition]").Select(x=>x.GetAttribute("data-condition"))));
        Assert.Single(v.Page.FindAll(".clay-search-input input"));
        Assert.Single(v.Page.FindAll(".clay-search-controls [data-condition='Text']"));
        Assert.Contains("Показать описание условий поиска",v.Page.Find(".store-expand").TextContent);
        Assert.Empty(v.Page.FindAll("[data-condition=Text] .store-value input"));
        Assert.Equal(14,v.Page.FindAll(".store-mode[title]").Count);
        Assert.Single(v.Page.FindAll("[data-condition=Valid] .store-value .clay-date"));
        await v.Click(".store-setup");
        await v.Click(".store-cancel");
        Assert.Equal("Склад",v.Page.Find(Store146Screen.Field).GetAttribute("value"));
        await v.Find();
        Assert.Equal(36,v.Page.FindAll("[data-store-id]").Count);
    }

    /// <summary>Длинное выделение, отмена исключения и единая команда по Enter.</summary>
    [Fact]
    public async Task PlanLayout()
    {
        await using var b=new BunitContext();
        Setup(b,"StoreOrder?id=1&selected=2,4,6,8,10,12,14,16");
        var page=b.Render<StoreOrder>();
        Assert.Equal("Selected Position Manager Resource Kind Keeper Name Start End",
            string.Join(" ",page.FindAll("thead [data-col-sql]").Select(x=>x.GetAttribute("data-col-sql"))));
        var list=page.Find(".store-plan-names");
        Assert.Contains("Склад № 16",list.GetAttribute("title"));
        page.FindAll("button").First(x=>x.TextContent=="Исключить").Click();
        page.FindAll("button").First(x=>x.TextContent=="Отменить исключение").Click();
        var input=page.Find(".store-insert input");
        Assert.NotNull(input.Closest("[data-clay-enter-native]"));
        input.Input("0");
        await input.KeyDownAsync(new KeyboardEventArgs{Key="Enter"});
        var rows=page.FindComponent<ClayGrid<StorePosition>>().Instance.Items;
        Assert.Equal([2,4,6,8,10,12,14,16],rows.Take(8).Select(x=>x.Id));
        Assert.Equal(36,rows.Count());
    }

    /// <summary>Карточка без доступных отчётов начинается с периода, без пустой рамки участия.</summary>
    [Fact]
    public async Task WithoutReports()
    {
        await using var b=new BunitContext();
        Setup(b,"Store?id=43");
        var page=b.Render<StoreEditor>();
        Assert.Empty(page.FindAll(".store-reports"));
        Assert.True(page.Find(".store-card").Children.First().ClassList.Contains("store-period"));
    }

    /// <summary>Флажки, селекторы и подписи локализованы в своей строке. Без отправки отчёта.</summary>
    [Theory,InlineData(7),InlineData(99)]
    public async Task PrintLayout(int person)
    {
        await using var b=new BunitContext();
        Setup(b,"StorePerson?personId="+person);
        var page=b.Render<StorePerson>();
        Assert.Equal(9,page.FindAll(".store-print-data [role=checkbox]").Count);
        Assert.Equal("Русский",page.Find(".store-languages button[aria-pressed=true]").TextContent.Trim());
        if(person==99)
        {
            Assert.Equal(3,page.FindAll("[data-account] .clay-checkbox--disabled").Count);
            foreach(var kind in new[]{1,8,2})page.Find($"[data-account='{kind}'] [role=checkbox]").Click();
            Assert.Equal(3,page.FindAll("[data-account] [aria-checked=false]").Count);
            Assert.Empty(page.FindAll(".store-bank"));
            return;
        }
        foreach(var kind in new[]{1,8,2})
        {
            var row=$"[data-account='{kind}']";
            page.Find(row+" [role=checkbox]").Click();
            Assert.Single(page.FindAll(".store-bank"));
            Assert.Contains("Север",page.Find(row).TextContent);
            Assert.Equal(kind==2?2:1,page.FindAll(row+" .store-account-fields > .mud-select").Count);
            page.FindAll(".store-languages button").Last().Click();
            Assert.Contains("North Bank",page.Find(row).TextContent);
            Assert.Equal("English",page.Find(".store-languages button[aria-pressed=true]").TextContent.Trim());
            page.FindAll(".store-languages button").First().Click();
        }
        page.Find("[data-print=sign1] [role=checkbox]").Click();
        Assert.Contains("Генеральный директор",page.Find(".store-signer").TextContent);
        Assert.DoesNotContain(b.JSInterop.Invocations,x=>x.Identifier=="clayFormWindow.open");
    }
}
