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

    /// <summary>Пустые поля выделены фоном. Перечитывание не сбрасывает правку до явного выбора.</summary>
    [Fact]
    public async Task RequiredAndRefresh()
    {
        await using var b=new BunitContext();
        Setup(b,"Store?id=0");
        var dialogs=b.Render<MudBlazor.MudDialogProvider>();
        var page=b.Render<StoreEditor>();
        void Command(string title)=>page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==title).Click();
        Assert.DoesNotContain("Запись отключена",page.Markup);
        void CheckSave(bool enabled)
        {
            foreach (var title in new[]{"OK","Применить"})
                Assert.Equal(!enabled,page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()==title).HasAttribute("disabled"));
        }
        CheckSave(false);
        page.Find("#store-name").Input("Локальная правка");
        CheckSave(true);
        foreach (var title in new[]{"Применить","OK"})
        {
            Command(title);
            var message=page.Find(".store-required-summary").TextContent;
            Assert.Contains("Тип склада",message);
            Assert.Contains("Хранитель",message);
            Assert.Contains("Распорядитель",message);
            Assert.Contains("Ресурс",message);
            Assert.DoesNotContain("Название",message);
        }
        Assert.Empty(page.FindAll(".mud-input-error,.clay-select-validation"));
        Assert.Equal(4,page.FindAll(".store-card [data-clay-required-empty]").Count);
        Command("Обновить");
        Assert.Empty(page.FindAll(".store-required-summary"));
        Assert.Empty(dialogs.FindAll(".mud-dialog"));
        Assert.Equal("Локальная правка",page.Find("#store-name").GetAttribute("value"));
        CheckSave(true);
        page.Find("#store-name").Input("");
        CheckSave(false);
        Command("Обновить");
        Assert.Empty(dialogs.FindAll(".mud-dialog"));
        Assert.True(string.IsNullOrEmpty(page.Find("#store-name").GetAttribute("value")));
        Assert.Empty(page.FindAll(".store-required-summary"));
    }

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now=new(2024,12,31,12,0,0,TimeSpan.Zero);
        /// <inheritdoc/>
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    /// <summary>Полная загрузка чистой записи и обновление уведомлений при переходе даты без чтения модели.</summary>
    [Fact]
    public async Task RefreshByState()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=42");
        var db=Source();
        var clock=new Clock();
        StoreActionTests.Setup(b,nav,db,Source(),configure:s=>Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<TimeProvider>(s,clock));
        var page=b.Render<StoreEditor>();
        Task Refresh()=>page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        Assert.Contains("Срок действия ещё не начался",page.Markup);
        var reads=db.CommandLog.Count;
        await Refresh();
        Assert.True(db.CommandLog.Count>reads);
        page.Find("#store-name").Input("Локальная правка");
        reads=db.CommandLog.Count;
        clock.Now=clock.Now.AddDays(3);
        await Refresh();
        Assert.Equal(reads,db.CommandLog.Count);
        Assert.DoesNotContain("Срок действия ещё не начался",page.Markup);
        Assert.Equal("Локальная правка",page.Find("#store-name").GetAttribute("value"));
    }

    /// <summary>Поздний ответ на обновление не заменяет введённое после запуска название.</summary>
    [Fact]
    public async Task EditDuringRefresh()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=42");
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads=0;
        var db=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            var result=StoreUiBrowserTests.Reply(cmd);
            if(cmd.CommandText.Contains("DATEADD") && ++reads==2)
                return new ScriptEntry { Started=started,Release=release,Rows=result.Rows,IgnoreCancellation=true };
            return result;
        }};
        StoreActionTests.Setup(b,nav,db,Source());
        var page=b.Render<StoreEditor>();
        Task Refresh()=>page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        var pending=Refresh();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.Find("#store-name").Input("Новый ввод");
            Assert.False(pending.IsCompleted);
        }
        finally { release.TrySetResult(); await pending; }
        Assert.Equal("Новый ввод",page.Find("#store-name").GetAttribute("value"));
        var count=db.CommandLog.Count;
        await Refresh();
        Assert.Equal(count,db.CommandLog.Count);
        Assert.Equal("Новый ввод",page.Find("#store-name").GetAttribute("value"));
    }

    /// <summary>В карточке доступны все совпадения справочника, включая позиции за первым экраном.</summary>
    [Fact]
    public async Task FullTypeList()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=0&StoreKindType=1");
        var db=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            if (!cmd.CommandText.Contains("КорневойРесурс")) return StoreUiBrowserTests.Reply(cmd);
            Assert.Equal(DBNull.Value,cmd.Parameters["GroupId"].Value);
            Assert.Equal(int.MaxValue,cmd.Parameters["Take"].Value);
            return Script.Rows(Enumerable.Range(1,21).Select(i=>Script.Row(("Id",i),("Root",4),("Name","Тип "+i))).ToArray());
        }};
        StoreActionTests.Setup(b,nav,db);
        var page=b.Render<StoreEditor>();
        page.Find("#store-name").Input("Тест");
        page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="OK").Click();
        Assert.Single(page.FindAll(".store-required-summary"));
        var field=page.FindComponents<StoreField>().Single(x=>x.Instance.Label=="Тип склада");
        field.Find(".clay-select-button").Click();
        field.WaitForAssertion(()=>Assert.Equal(21,field.FindAll(".clay-select-option").Count));
        field.FindAll(".clay-select-option").Last().Click();
        page.WaitForAssertion(()=>Assert.Equal(21,field.Instance.Value));
        Assert.Empty(page.FindAll(".store-required-summary"));
        page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Применить").Click();
        Assert.Contains("Место хранения",page.Find(".store-required-summary").TextContent);
    }

    /// <summary>Без типа доступен справочник, выбор типа ограничивает ветку и сбрасывает предыдущий ресурс.</summary>
    [Fact]
    public async Task ResourceBeforeType()
    {
        await using var b=new BunitContext();
        Setup(b,"Store?id=0");
        var page=b.Render<StoreEditor>();
        StoreField Resource()=>page.FindComponents<StoreField>().Single(x=>x.Instance.Label is "Ресурс" or "Валюта").Instance;
        Assert.Equal(4,page.FindAll(".store-card .clay-select-input[data-clay-required-empty]").Count);
        Assert.Single(page.FindAll(".clay-required-empty #store-name"));
        page.Find("#store-name").Input("Тест");
        Assert.Empty(page.FindAll(".clay-required-empty #store-name"));
        page.Find("#store-name").Input("");
        Assert.Single(page.FindAll(".clay-required-empty #store-name"));
        Assert.True(Resource().Scope!.NoDependency);
        var field=page.FindComponents<StoreField>().Single(x=>x.Instance.Label=="Ресурс");
        field.Find(".clay-select-button").Click();
        field.WaitForElement(".clay-select-option").Click();
        page.WaitForAssertion(()=>Assert.Equal(4,Resource().Value));
        var type=page.FindComponents<StoreField>().Single(x=>x.Instance.Label=="Тип склада");
        await type.InvokeAsync(()=>type.Instance.Changed.InvokeAsync(new StoreOption{Id=2,Root=90}));
        Assert.Single(page.FindAll(".clay-required-empty #store-iban"));
        page.Find("#store-iban").Input("ABC");
        Assert.Empty(page.FindAll(".clay-required-empty #store-name,.clay-required-empty #store-iban"));
        Assert.Equal("Валюта",Resource().Label);
        Assert.False(Resource().Scope!.NoDependency);
        Assert.Equal(90,Assert.Single(Resource().Scope!.Ids));
        Assert.Null(Resource().Value);
    }

    /// <summary>Панель, период и поля для всех вариантов V4. Проверка повторного выбора типа.</summary>
    [Theory,InlineData(1),InlineData(2),InlineData(3),InlineData(8),InlineData(42)]
    public async Task Card(int id)
    {
        await using var b=new BunitContext();
        Setup(b,"Store?id="+id);
        var page=b.Render<StoreEditor>();
        var toolbar=page.Find(".store-card-form .clay-form-toolbar-bar");
        var commands=toolbar.QuerySelectorAll("button.clay-form-toolbar-button");
        Assert.Equal(new[]{"OK","Применить","Экспорт в 1С","Обновить","Отмена"},commands.Select(x=>x.TextContent.Trim()));
        Assert.True(commands[0].ClassList.Contains("mud-button-filled-primary"));
        Assert.All(commands.Skip(1),command=>Assert.True(command.ClassList.Contains("mud-button-outlined")));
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
        await v.Find();
        Assert.Equal(35,v.Page.FindComponent<ClayGrid<object>>().Instance.Options.PageSize);
        Assert.DoesNotContain("Размер страницы (",v.Page.Markup);
    }

    /// <summary>Одна строка поиска без дублирующей панели условий.</summary>
    [Fact]
    public async Task SearchLayout()
    {
        await using var v=new StoreStageScreen("clid=11",Source());
        await Store146Screen.Type(v.Page,"Склад");
        Assert.Single(v.Page.FindAll(".clay-grid-search input"));
        Assert.Empty(v.Page.FindAll(".store-expand,.store-setup,.store-sort,[data-condition]"));
        Assert.Equal("Склад",v.Page.Find(Store146Screen.Field).GetAttribute("value"));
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
