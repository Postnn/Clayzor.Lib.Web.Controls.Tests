using Clayzor.Lib.Entities.Resources;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Resources.Services;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree.State;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Resources.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет реальную форму поиска на управляемых ответах двух источников.</summary>
public partial class ResourcePageTests
{
    private static IRenderedComponent<Home> RenderSearch(BunitContext ctx)
    {
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", true));
        return ctx.Render<Home>();
    }

    /// <summary>Команда панели открывает диалог, ограничение из URL запрещает его менять.</summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("orgList=17", true)]
    public async Task OrganisationCommandInTree(string query, bool locked)
    {
        await using var ctx = new BunitContext();
        var root = Row(7, "Газ");
        root["HasChildren"] = false;
        var db = Prepare(ctx, [Script.Rows(root)], query);
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var page = RenderSearch(ctx);
        const string selector = "button[aria-label='Фильтр по организациям']";
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".resources-search " + selector)));
        var button = Assert.Single(page.FindAll(selector));
        Assert.Equal(locked, button.HasAttribute("disabled"));
        Assert.Empty(page.FindAll(".clay-tree-panel-details [role=checkbox]"));
        if (locked)
        {
            Assert.Contains(page.FindComponents<ClayButton>(), b => b.Instance.Text == "Ресурсы организаций: «Первая»");
            return;
        }

        page.WaitForAssertion(() => Assert.Contains("Газ", page.Markup), TimeSpan.FromSeconds(4));
        var opening = page.InvokeAsync(() => page.Find(selector).ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<FilterOrgs>()));
        await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Отмена")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await opening;
        Assert.Single(db.CommandLog);
        Assert.Contains("Газ", page.Markup);
    }

    private static ScriptEntry Actor() => Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор")));
    private static Dictionary<string, object?> Row(int id, string name, int? parent = null, bool match = true) =>
        Script.Row(("Id", id), ("Name", name), ("TextMatch", match), ("Parent", (object?)parent ?? DBNull.Value),
            ("Left", id), ("Right", parent.HasValue ? id + 1 : id + 10));

    /// <summary>R06. Ошибка чтения деталей не заменяет открытую форму частичным снимком.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task DetailFailureKeepsEditor(bool rights)
    {
        await using var ctx=new BunitContext();
        var rows=new List<ScriptEntry>();
        var fail=Script.Error(SqlExceptionFactory.Create(547,"detail read failed"));
        rows.Add(Script.Rows(Row(71,"Первый")));
        if (rights) { rows.Add(Script.Scalar(0)); rows.Add(Script.Rows()); }
        rows.Add(Script.Rows(Row(71,"Другой")));
        if (rights) rows.Add(fail);
        var db=Prepare(ctx,rows,"");
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/"+(rights?"ResUserList":"ResOrgList")+"?id=71");
        ctx.Services.AddSingleton<NavigationManager>(nav);
        var users=new ScriptedConnection(new([Actor(),Script.Rows(),Actor(),Script.Rows()]),false);
        ctx.Services.AddKeyedSingleton("DS_user",new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>users));
        var details=new ScriptedConnection(new([Script.Rows(),fail]),false);
        ctx.Services.AddSingleton(new ResourceDetails(new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>details)));
        ctx.Services.AddKeyedSingleton("DS_person",new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>new ScriptedConnection(new([Script.Scalar(0)]),false)));
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server",true));
        var page=ctx.Render<ResourceLists>();
        page.WaitForAssertion(()=>Assert.Contains("Первый",page.Markup));
        object Child()=>rights?page.FindComponent<ResourcePermissions>().Instance:page.FindComponent<ResourcePeople>().Instance;
        var before=Child();
        await page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync();
        Assert.Same(before,Child());
        Assert.Contains("Первый",page.Markup);
        Assert.DoesNotContain("Другой",page.Markup);
        Assert.Equal(2,rights?db.ParameterLog.Count(x=>x.ContainsKey("RootCount")):details.CommandLog.Count);
    }

    private static ScriptedConnection Prepare(BunitContext ctx, IEnumerable<ScriptEntry> resourceRows, string query, ScriptEntry? settings = null)
    {
        DapperColumnMapper.Initialize();
        var users = new ScriptedConnection(new([Actor(), Script.Rows(), settings ?? Script.Rows(),
            Script.Rows(Script.Row(("Word", "гaз"))), Script.Rows(Script.Row(("Word", "новый"))), Script.Rows(Script.Row(("Word", "долл")))]), false);
        var resources = new ScriptedConnection(new(resourceRows), false);
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new ClayAppSettings());
        var config = new ConfigurationBuilder().Build();
        ctx.Services.AddSingleton<IConfiguration>(config);
        ctx.Services.AddClayTree(config);
        ctx.Services.AddTransient(_ => new Clayzor.Lib.Web.DBSelect.Persons.PersonSelectDataSource(
            new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => new ScriptedConnection(new([
                Script.Rows(Script.Row(("КодЛица", 17), ("Кличка", "Первая")))]), false))));
        ctx.Services.AddScoped<ClayTreeMemoryStateStore>();
        ctx.Services.AddSingleton(new ResourceDetails(new DbManager("Server=fixture", errors,
            () => new ScriptedConnection(new([Script.Rows(), Script.Rows(), Script.Rows()]), false))));
        ctx.Services.AddTransient(_ => new Clayzor.Lib.Web.DBSelect.Equipment.ResourceSelectDataSource(
            new DbManager("Server=fixture", errors, () => new ScriptedConnection(new([Script.Rows()]), false))));
        ctx.Services.AddSingleton(new Clayzor.Lib.Web.DBSelect.Employees.EmployeeSelectDataSource(
            new DbManager("Server=fixture", errors, () => new ScriptedConnection(new([Script.Rows()]), false))));
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => resources));
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=fixture", errors, () => new ScriptedConnection(new(), false)));
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=fixture", errors, () => users));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        var nav = new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Search.aspx?" + query);
        ctx.Services.AddSingleton<NavigationManager>(nav);
        return resources;
    }

    /// <summary>Переименование в панели обновляет подпись без повторной загрузки корня.</summary>
    [Fact]
    public async Task CardRenameUpdatesTree()
    {
        await using var ctx = new BunitContext();
        var original = Row(184, "доллар");
        original["Editable"] = true;
        original["Scale"] = 2;
        var saved = Row(184, "доллар США");
        saved["Editable"] = true;
        saved["Scale"] = 2;
        var db = Prepare(ctx, [Script.Rows(original), Script.Rows(), Script.Rows(saved)], "");
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory));
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        Assert.Single(page.FindComponents<ResourceNodeMenu>());
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Trim() == "OK");
        Assert.Empty(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        page.WaitForElement(".resource-data textarea");
        var card = page.FindComponent<ResourceCard>();
        Assert.True(card.Instance.Embedded);
        card.FindAll("textarea").First().Input("доллар США");
        await card.FindAll("button").Single(b => b.TextContent.Trim() == "Применить")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        page.WaitForAssertion(() => Assert.Contains("доллар США", page.Find("[data-clay-tree-caption]").TextContent));
        Assert.False(card.Instance.Modified);
        Assert.Equal(3, db.CommandLog.Count);
        Assert.Contains("fn_StrLEVENSHTEIN", db.CommandLog[1]);
        Assert.Equal(4, db.ParameterLog.Last()["Actor"]);
        Assert.Equal("доллар США", db.ParameterLog.Last()["Name"]);
    }

    /// <summary>Адресный ответ карточки обновляет нужный узел, не затирая локальную правку.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CardWindowRefresh(bool editHere)
    {
        await using var ctx = new BunitContext();
        var original = Row(184, "доллар");
        original["Editable"] = true;
        original["Scale"] = 2;
        var other = Row(186, "франк");
        other["Editable"] = false;
        other["Scale"] = 2;
        var db = Prepare(ctx, [Script.Rows(original, other), Script.Rows(Row(184, "доллар США"))], "");
        ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        page.WaitForElement(".resource-data textarea");
        var menu = page.FindComponents<ResourceNodeMenu>().Single(m => m.Instance.Row.Id == 184);
        await page.InvokeAsync(() => menu.Instance.Execute.InvokeAsync(ResourceAction.Open));
        var target = Assert.IsType<Microsoft.JSInterop.DotNetObjectReference<Home.RefreshTarget>>(
            Assert.Single(ctx.JSInterop.Invocations["clayFormWindow.registerRefresh"]).Arguments[1]);
        var open = Assert.Single(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.EndsWith("Resource.aspx?id=184", open.Arguments[0]!.ToString());
        Assert.Equal(target.Value.Key, open.Arguments[3]);
        if (editHere) page.FindComponent<ResourceCard>().FindAll("textarea").First().Input("Мой вариант");
        else page.FindAll("[data-clay-tree-caption]").Single(x => x.TextContent.Contains("франк")).Click();
        await target.Value.RefreshFromChildAsync();
        page.WaitForAssertion(() => Assert.Contains("доллар США", page.Find(".clay-tree").TextContent));
        Assert.Equal(184, db.ParameterLog.Last()["Id"]);
        var card = page.FindComponent<ResourceCard>();
        if (editHere)
        {
            Assert.Contains("изменён в другом окне", card.Markup);
            Assert.Equal("Мой вариант", card.FindAll("textarea").First().TextContent);
        }
        else Assert.Equal(186, card.Instance.Row.Id);
    }

    /// <summary>Уведомление прежней формы не обращается к новому дереву.</summary>
    [Fact]
    public async Task OldWindowCannotReloadAnotherTree()
    {
        await using var ctx = new BunitContext();
        var db = Prepare(ctx, [Script.Rows(Row(184, "доллар")), Script.Rows(Row(186, "франк")), Script.Rows(Row(184, "старое окно"))], "");
        var users = new ScriptedConnection(new([Actor(), Script.Rows(), Script.Rows(), Script.Rows()]), false);
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => users));
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        var old = new Home.RefreshTarget(page.Instance, 184, ResourceAction.Open);
        page.Render();
        page.WaitForAssertion(() => Assert.Contains("франк", page.Markup));
        var calls = db.ParameterLog.Count();
        await old.RefreshFromChildAsync();
        Assert.Equal(calls, db.ParameterLog.Count());
    }

    /// <summary>Состав меню зависит от права V3 и наличия родителя.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, null)]
    [InlineData(true, 1)]
    public async Task LegacyNodeMenu(bool allowed, int? parent)
    {
        await using var ctx = new BunitContext();
        Prepare(ctx, [], "");
        using var directory = new ScriptedConnection(new([allowed ? Script.Rows(Script.Row(("value", 1))) : Script.Rows()]), false);
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory));
        var provider = ctx.Render<MudBlazor.MudPopoverProvider>();
        var menu = ctx.Render<ResourceNodeMenu>(p => p.Add(x => x.Row, new ResourceNode { Id = 7, Parent = parent })
            .Add(x => x.Actor, 4));
        await menu.Find("button").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        provider.WaitForAssertion(() => Assert.Contains(allowed ? "Редактировать" : "Открыть", provider.Markup));
        Assert.Equal(allowed, provider.Markup.Contains("Добавить дочерний"));
        Assert.Equal(allowed && parent != null, provider.Markup.Contains("Копировать"));
        Assert.Equal(allowed && parent != null, provider.Markup.Contains("Удалить"));
        Assert.Equal(4, directory.ParameterLog.Single()["Actor"]);
    }

    /// <summary>Создание и копирование не меняют исходную запись, отсутствие результата не равно успеху.</summary>
    [Theory]
    [InlineData(ResourceAction.Child, 7)]
    [InlineData(ResourceAction.Copy, 1)]
    public async Task NewCardCreatesSeparateRow(ResourceAction action, int parent)
    {
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1))), Script.Rows(Script.Row(("value", 1)))]), false);
        using var people = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory);
        using var conn = new ScriptedConnection(new([Script.Rows(Row(19, "Новый", parent)), Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => conn);
        var original = new ResourceNode { Id = 7, Parent = 1, Editable = true, Name = "Образец", UnitId = 3, Scale = 0, SpecialVat = 1 };
        var saved = await original.SaveCardAsync(db, people, 4, action, "Новый", "", "0");
        Assert.Equal(19, saved.Id);
        Assert.Equal("Образец", original.Name);
        Assert.Equal(parent, conn.ParameterLog.Single()["Parent"]);
        Assert.Equal(3, conn.ParameterLog.Single()["Unit"]);
        Assert.Equal(action == ResourceAction.Copy, conn.ParameterLog.Single()["Copy"]);
        await Assert.ThrowsAsync<FormatException>(() => original.SaveCardAsync(db, people, 4, action, "Другой", "", "0"));
    }

    /// <summary>Нулевой код процедуры без фактического удаления не закрывает форму.</summary>
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(0, true, false)]
    [InlineData(1, true, false)]
    public async Task DeleteVerifiesResult(int status, bool stillExists, bool expected)
    {
        var row = Row(7, "Образец", 1);
        row["Editable"] = true;
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        using var people = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory);
        using var resources = new ScriptedConnection(new([Script.Rows(row), stillExists ? Script.Rows(row) : Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => resources);
        using var procedure = new ScriptedConnection(new([Script.Rows(Script.Row(("ProcedureStatus", status)))]), false);
        using var users = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => procedure);
        var original = new ResourceNode { Id = 7, Parent = 1, Editable = true };
        Assert.Equal(expected, await original.DeleteCardAsync(db, people, users, 4, -1));
        Assert.Contains("master.dbo.sp_Delete_Ресурс", procedure.CommandLog.Single());
        Assert.Equal(-1, procedure.ParameterLog.Single()["Replacement"]);
    }

    /// <summary>Общий диалог не закрывается после ошибки и не допускает повторную отправку.</summary>
    [Fact]
    public async Task DeleteFailureKeepsDialogOpen()
    {
        await using var ctx = new BunitContext();
        var row = Row(7, "Исходный", 1);
        row["Editable"] = true;
        Prepare(ctx, [Script.Rows(row)], "");
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        using var procedure = new ScriptedConnection(new([Script.Error(SqlExceptionFactory.Create(53, "offline"))]), false);
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory));
        ctx.Services.AddKeyedSingleton("DS_user", (sp, _) => new DbManager("Server=fixture", sp.GetRequiredService<ClayErrorService>(), () => procedure));
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var dialog = await ctx.Services.GetRequiredService<MudBlazor.IDialogService>().ShowAsync<ResourceDelete>(
            "Удаление", new MudBlazor.DialogParameters { ["Row"] = new ResourceNode { Id = 7, Parent = 1, Editable = true }, ["Actor"] = 4 });
        provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<ResourceDelete>()));
        var form = provider.FindComponent<ResourceDelete>();
        var group = form.FindComponent<MudBlazor.MudRadioGroup<string>>();
        AngleSharp.Dom.IElement DeleteButton() => form.FindAll("button").Single(b => b.TextContent.Trim() == "Удалить");
        Assert.True(DeleteButton().HasAttribute("disabled"));
        await form.InvokeAsync(() => group.Instance.ValueChanged.InvokeAsync("replace"));
        Assert.True(DeleteButton().HasAttribute("disabled"));
        Assert.Empty(procedure.CommandLog);
        await form.InvokeAsync(() => group.Instance.ValueChanged.InvokeAsync("delete"));
        Assert.False(DeleteButton().HasAttribute("disabled"));
        DeleteButton().Click();
        form.WaitForAssertion(() => Assert.Contains("offline", form.Find(".clay-error-bar").TextContent));
        Assert.Single(form.FindAll(".clay-error-bar"));
        Assert.DoesNotContain("Удаление не подтверждено", form.Markup);
        Assert.False(dialog.Result.IsCompleted);
        Assert.True(DeleteButton().HasAttribute("disabled"));
        Assert.Single(procedure.CommandLog);
    }

    /// <summary>Исчезнувшая цель и разные основные единицы исключают вызов процедуры.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplacementRequiresCompatibleUnit(bool missing)
    {
        var row = Row(7, "Исходный", 1);
        row["Editable"] = true;
        row["UnitId"] = 2;
        var target = Row(8, "Цель", 1);
        target["UnitId"] = 3;
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        using var people = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory);
        using var resources = new ScriptedConnection(new([Script.Rows(row), missing ? Script.Rows() : Script.Rows(target)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => resources);
        using var procedure = new ScriptedConnection(new([Script.Rows(Script.Row(("ProcedureStatus", 1)))]), false);
        using var users = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => procedure);
        var original = new ResourceNode { Id = 7, Parent = 1, Editable = true, UnitId = 2 };
        Assert.False(await original.DeleteCardAsync(db, people, users, 4, 8, ResourceScope.Search("1", null)));
        Assert.All(resources.ParameterLog, args => Assert.Equal(1, args["RootCount"]));
        Assert.Empty(procedure.CommandLog);
    }

    /// <summary>Закрытие предупреждения сохраняет ввод, повторная попытка снова запускает проверку.</summary>
    [Fact]
    public async Task CardValidationCanBeDismissed()
    {
        await using var ctx = new BunitContext();
        var row = Row(220, "профили");
        row["Editable"] = true;
        row["Scale"] = 0;
        var db = Prepare(ctx, [Script.Rows(row)], "");
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        page.WaitForElement(".resource-data textarea");
        var card = page.FindComponent<ResourceCard>();
        card.FindAll("textarea")[1].Input("Нельзя");
        async Task Apply() => await card.FindAll("button").Single(b => b.TextContent.Trim() == "Применить")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await Apply();
        Assert.Contains("кириллицы", card.Find(".mud-alert").TextContent);
        await card.Find(".mud-alert button").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Empty(card.FindAll(".mud-alert"));
        Assert.Equal("Нельзя", card.FindAll("textarea")[1].TextContent);
        Assert.True(card.Instance.Modified);
        await Apply();
        Assert.Contains("кириллицы", card.Find(".mud-alert").TextContent);
        Assert.Single(db.CommandLog);
    }

    /// <summary>Вкладки не теряют несохранённый текст, унаследованные строки защищены.</summary>
    [Fact]
    public async Task CardTabsKeepChanges()
    {
        await using var ctx = new BunitContext();
        var resource = Row(220, "профили");
        resource["Editable"] = true;
        resource["Scale"] = 0;
        Prepare(ctx, [Script.Rows(resource)], "");
        var types = Script.Rows(
            Script.Row(("Id", 1), ("Name", "Блюдо"), ("Category", "Ресторан"), ("CategoryId", 4), ("Direct", false), ("Inherited", true)),
            Script.Row(("Id", 2), ("Name", "Тара"), ("Category", "Ресторан"), ("CategoryId", 4), ("Direct", false), ("Inherited", true)));
        using var conn = new ScriptedConnection(new([Script.Rows(), Script.Rows(), types, Script.Rows()]), false);
        ctx.Services.AddSingleton(new ResourceDetails(new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => conn)));
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input("Новый профиль");
        var tabs = page.FindComponent<MudBlazor.MudTabs>();
        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll("[role=tab]").Count));
        await page.InvokeAsync(() => tabs.Instance.ActivatePanelAsync(1));
        page.WaitForAssertion(() => Assert.Contains("Блюдо", page.Find("#resource-types").TextContent));
        Assert.Contains("Тара", page.Find("#resource-types").TextContent);
        Assert.Empty(page.FindAll("button[aria-label='Удалить тип']"));
        await page.InvokeAsync(() => tabs.Instance.ActivatePanelAsync(2));
        page.WaitForAssertion(() => Assert.Contains("Данный ресурс не используется ни одним лицом", page.Markup));
        await page.InvokeAsync(() => tabs.Instance.ActivatePanelAsync(0));
        Assert.Equal("Новый профиль", page.Find(".resource-data textarea").TextContent);
        Assert.Single(page.FindAll(".resource-unit-line input[maxlength='1']"));
        Assert.Equal(3, page.FindAll(".resource-compact-field").Count);
        Assert.True(page.FindComponent<ResourceCard>().Instance.Modified);
        Assert.Equal(4, conn.CommandLog.Count);
    }

    /// <summary>Прямой отзыв оставляет наследование. Собственное право изменить нельзя.</summary>
    [Fact]
    public void GrantChangesDoNotRemoveParent()
    {
        ResourceRight[] snapshot =
        [
            new() { ResourceId = 2, EmployeeId = 4, Admin = true },
            new() { ResourceId = 2, EmployeeId = 7 },
            new() { ResourceId = 220, EmployeeId = 7, Admin = true }
        ];
        var state = new ResourceRights(220, 4, snapshot, [new(4, "Я", true, true), new(7, "Коллега", true, false)]);
        state.Set(4, "Я", null);
        Assert.Null(state.Changes());
        state.Set(7, "Коллега", null);
        Assert.True(state.Rows().Single(x => x.EmployeeId == 7).Inherited);
        Assert.False(state.Rows().Single(x => x.EmployeeId == 7).Admin);
        Assert.Contains("flag=\"-1\"", state.Changes());
        state.Set(7, "Коллега", true);
        Assert.Null(state.Changes());
        state.Set(10001, "Новый", false);
        state.Set(10001, "Новый", null);
        Assert.False(state.Modified);
    }

    /// <summary>Сохранение отличает отсутствие НДС от нуля, связывает точность с кодом строки.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task CardNullableTax(int? vat)
    {
        using var remote = new ScriptedConnection(new([Script.Rows(Row(7, "Газ природный", 1)), Script.Rows(Script.Row(("value", 1)))]), false);
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        using var persons = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory);
        var original = new ResourceNode { Id = 7, Parent = 1, Editable = true, Name = "Газ", Scale = 0 };
        await original.SaveCardAsync(db, persons, 4, ResourceAction.Open, "Газ\nприродный", "", "0", new(1, null, vat, null));
        Assert.Equal("Газ природный", remote.ParameterLog[0]["Name"]);
        Assert.Equal((object?)vat ?? DBNull.Value, remote.ParameterLog[0]["Vat"]);
        var details = new ResourceDetails(db);
        var link = new ResourceUsage { Id = 30, PersonId = 18, Scale = 0 };
        Assert.False(await details.ChangeScaleAsync(original, link, 4, 9));
        Assert.True(await details.ChangeScaleAsync(original, link, 4, 8));
        Assert.Equal(30, remote.ParameterLog[1]["Link"]);
        Assert.Equal(18, remote.ParameterLog[1]["Person"]);
        Assert.Equal(2, remote.CommandLog.Count);
    }

    /// <summary>Границы десятичных полей и отсутствие округления при вводе.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1000000000,01")]
    [InlineData("1 000,01")]
    [InlineData("1.234,56")]
    [InlineData("1.23456")]
    public void UnitNumberRejectsOutOfRange(string value)
    {
        Assert.Throws<FormatException>(() => ResourceUnitChanges.ParseNumber(value, 4, "Количество"));
        Assert.Equal(1000000000m, ResourceUnitChanges.ParseNumber("1000000000", 4, "Количество"));
        Assert.Equal(1.2345m, ResourceUnitChanges.ParseNumber("1,2345", 4, "Количество"));
        Assert.Equal(1.2345m, ResourceUnitChanges.ParseNumber("1.2345", 4, "Количество"));
        Assert.Throws<FormatException>(() => ResourceUnitChanges.ParseNumber("1.2345", 3, "Брутто"));
    }

    /// <summary>Идентификаторы строк различают упаковки с одинаковой единицей.</summary>
    [Fact]
    public void UnitPatchKeepsStableKeys()
    {
        var old = new ResourceExtraUnit { Id = 13, UnitId = 2, Amount = 1.2345m, Equivalent = 2m };
        var other = old with { Id = 17, Scale = 3 };
        var before = new[] { old, other };
        Assert.Null(new ResourceUnitChanges(before, [old, other]).ToXml(1, 1));
        var edit = new ResourceUnitChanges(before, [old, other with { Amount = 3m }]);
        var xml = System.Xml.Linq.XElement.Parse(edit.ToXml(1, 1)!);
        Assert.Equal("1.2345", xml.Elements("row").First().Attribute("amount")!.Value);
        Assert.Equal("17", xml.Elements("row").Last().Attribute("id")!.Value);
        Assert.Throws<FormatException>(() => edit.ToXml(1, 3));
        Assert.Throws<FormatException>(() => new ResourceUnitChanges(before, [other with { Id = 25 }]).ToXml(1, 1));
        Assert.Empty(System.Xml.Linq.XElement.Parse(new ResourceUnitChanges(before, []).ToXml(1, null)!).Elements("row"));
    }

    /// <summary>Коэффициенты принимаются в копию, не округляются до отображаемой точности.</summary>
    [Fact]
    public async Task ExtraUnitAcceptKeepsStoragePrecision()
    {
        await using var ctx = new BunitContext();
        var db = Prepare(ctx, [], "");
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var units = new ResourceOption[] { new() { Id = 1, Name = "шт" }, new() { Id = 2, Name = "ящик" } };
        var dialog = await ctx.Services.GetRequiredService<MudBlazor.IDialogService>().ShowAsync<ExUnit>(
            "Единица", new MudBlazor.DialogParameters { ["MainUnit"] = 1, ["Units"] = units });
        provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<ExUnit>()));
        var form = provider.FindComponent<ExUnit>();
        Assert.Equal(new[] { "OK", "Отмена" }, form.FindAll(".mud-dialog-actions button").Select(b => b.TextContent.Trim()));
        var select = form.FindComponent<Clayzor.Lib.Web.Controls.Components.Select.ClaySelect<ResourceOption, int?>>();
        await form.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(2));
        Assert.Equal("1", form.FindAll(".clay-form-field input")[1].GetAttribute("value"));
        foreach (var (index, value) in new[] { (0,"2"), (1,"1,2345"), (2,"20.4567"), (3,"0,123") })
            form.FindAll(".clay-form-field input")[index].Input(value);
        await form.FindAll("button").Single(b => b.TextContent.Trim() == "OK").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        var result = Assert.IsType<ExUnit.Result>((await dialog.Result.WaitAsync(TimeSpan.FromSeconds(4)))!.Data);
        Assert.Equal(1.2345m, result.Row!.Amount);
        Assert.Equal(20.4567m, result.Row.Equivalent);
        Assert.Equal(0.123m, result.Row.Gross);
        Assert.Empty(db.CommandLog);
    }

    /// <summary>Удаление из вложенного окна и отмена карточки не записывают данные.</summary>
    [Fact]
    public async Task ExtraUnitDeleteAndCancel()
    {
        await using var ctx = new BunitContext();
        var row = Row(220, "профили");
        row["Editable"] = true;
        row["Scale"] = 2;
        row["UnitId"] = 1;
        var db = Prepare(ctx, [Script.Rows(row)], "");
        var units = Script.Rows(Script.Row(("Id", 1), ("Name", "шт")), Script.Row(("Id", 2), ("Name", "коробка")));
        var extra = Script.Rows(Script.Row(("Id", 43), ("UnitId", 2), ("Name", "коробка"), ("Amount", 1.2345m), ("Equivalent", 20m), ("Scale", 2)));
        using var remote = new ScriptedConnection(new([units, Script.Rows(), extra]), false);
        ctx.Services.AddSingleton(new ResourceDetails(new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote)));
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        const string edit = "button[aria-label='Изменить единицу']";
        var click = new Microsoft.AspNetCore.Components.Web.MouseEventArgs();
        var opening = page.WaitForElement(edit).ClickAsync(click);
        provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<ExUnit>()));
        await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Отмена").ClickAsync(click);
        await opening;
        Assert.False(page.FindComponent<ResourceCard>().Instance.Modified);
        opening = page.Find(edit).ClickAsync(click);
        provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<ExUnit>()));
        Assert.Equal(new[] { "Удалить", "OK", "Отмена" }, provider.FindAll(".mud-dialog-actions button").Select(b => b.TextContent.Trim()));
        await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Удалить").ClickAsync(click);
        await opening;
        Assert.Empty(page.FindAll(edit));
        Assert.True(page.FindComponent<ResourceCard>().Instance.Modified);
        var cancel = page.FindAll("button").Single(b => b.TextContent.Trim() == "Отмена").ClickAsync(click);
        provider.WaitForAssertion(() => Assert.Contains("Отменить мои изменения и загрузить из БД", provider.Markup));
        await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Отменить правки").ClickAsync(click);
        await cancel;
        page.WaitForElement(edit);
        Assert.False(page.FindComponent<ResourceCard>().Instance.Modified);
        Assert.Single(db.CommandLog);
        Assert.Equal(3, remote.CommandLog.Count);
    }

    /// <summary>После тайм-аута записи повтор доступен только на перечитанной карточке.</summary>
    [Fact]
    public async Task TimeoutRequiresFreshCard()
    {
        await using var ctx = new BunitContext();
        var original = Row(184, "доллар");
        original["Editable"] = true;
        original["Scale"] = 2;
        var fresh = Row(184, "доллар США");
        fresh["Editable"] = true;
        fresh["Scale"] = 2;
        var db = Prepare(ctx, [Script.Rows(original), Script.Rows(), Script.Error(SqlExceptionFactory.Create(-2, "timeout")), Script.Rows(fresh)], "");
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory));
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input("доллар США");
        AngleSharp.Dom.IElement Apply() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Применить");
        var click = new Microsoft.AspNetCore.Components.Web.MouseEventArgs();
        await Apply().ClickAsync(click);
        Assert.Equal(3, db.CommandLog.Count);
        Assert.Equal("доллар США", page.Find(".resource-data textarea").TextContent);
        Assert.True(Apply().HasAttribute("disabled"));
        Assert.DoesNotContain("США", page.Find("[data-clay-tree-caption]").TextContent);
        var cancel = page.FindAll("button").Single(b => b.TextContent.Trim() == "Отмена").ClickAsync(click);
        provider.WaitForAssertion(() => Assert.Contains("Отменить мои изменения и загрузить из БД", provider.Markup));
        await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Отменить мои изменения и загрузить из БД").ClickAsync(click);
        await cancel;
        page.WaitForAssertion(() => Assert.Contains("доллар США", page.Find("[data-clay-tree-caption]").TextContent));
        Assert.Equal(4, db.CommandLog.Count);
        page.Find(".resource-data textarea").Input("Второе изменение");
        page.WaitForAssertion(() => Assert.False(Apply().HasAttribute("disabled")));
    }

    /// <summary>Работа с новой упаковкой не записывает её до общего применения.</summary>
    [Fact]
    public async Task ExtraUnitRoundTrip()
    {
        await using var ctx = new BunitContext();
        var row = Row(220, "Образец");
        row["Editable"] = true;
        row["UnitId"] = 1;
        var db = Prepare(ctx, [Script.Rows(row)], "");
        var units = Script.Rows(Script.Row(("Id", 1), ("Name", "шт")), Script.Row(("Id", 2), ("Name", "коробка")));
        using var remote = new ScriptedConnection(new([units, Script.Rows(), Script.Rows()]), false);
        ctx.Services.AddSingleton(new ResourceDetails(new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote)));
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input("Правка");
        var click = new Microsoft.AspNetCore.Components.Web.MouseEventArgs();
        const string edit = "button[aria-label='Изменить единицу']";
        var grid = page.FindComponent<ClayGrid<ResourceExtraUnit>>();
        var opening = page.InvokeAsync(() => grid.Instance.OnAdd.InvokeAsync());
        provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<ExUnit>()));
        var form = provider.FindComponent<ExUnit>();
        var select = form.FindComponent<Clayzor.Lib.Web.Controls.Components.Select.ClaySelect<ResourceOption, int?>>();
        await form.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(2));
        form.FindAll(".clay-form-field input")[0].Input("2");
        form.FindAll(".clay-form-field input")[2].Input("15");
        var accept = form.FindComponents<Clayzor.Lib.Web.Controls.Components.Form.ClayToolbarButton>()
            .Single(b => b.Instance.Options?.Text == "OK").Instance.OnClick;
        await form.InvokeAsync(async () =>
        {
            await accept.InvokeAsync();
            await accept.InvokeAsync();
        });
        await opening;
        Assert.Single(page.FindAll(edit));
        foreach (var answer in new[] { "Отмена", "OK", "Удалить" })
        {
            opening = page.Find(edit).ClickAsync(click);
            provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<ExUnit>()));
            form = provider.FindComponent<ExUnit>();
            if (answer != "Удалить") form.FindAll(".clay-form-field input")[2].Input("25");
            await form.FindAll("button").Single(b => b.TextContent.Trim() == answer).ClickAsync(click);
            await opening;
            Assert.Equal("Правка", page.Find(".resource-data textarea").TextContent);
            if (answer != "Удалить")
                Assert.Contains(answer == "OK" ? "25" : "15", page.Find("#resource-units").TextContent);
        }
        Assert.Empty(page.FindAll(edit));
        page.Find(".resource-data textarea").Input("Образец");
        Assert.False(page.FindComponent<ResourceCard>().Instance.Modified);
        Assert.Single(db.CommandLog);
        Assert.Equal(3, remote.CommandLog.Count);
    }

    /// <summary>Отказ от очистки и общий сброс сохраняют старую упаковку без точности.</summary>
    [Fact]
    public async Task ClearUnitAndReset()
    {
        await using var ctx = new BunitContext();
        var row = Row(220, "Образец");
        row["Editable"] = true;
        row["UnitId"] = 1;
        var db = Prepare(ctx, [Script.Rows(row)], "");
        var units = Script.Rows(Script.Row(("Id", 1), ("Name", "шт"), ("Okei", "796")));
        var extra = Script.Rows(Script.Row(("Id", 43), ("UnitId", 2), ("Name", "коробка"), ("Amount", 1.2345m), ("Equivalent", 20m)));
        using var remote = new ScriptedConnection(new([units, Script.Rows(), extra]), false);
        ctx.Services.AddSingleton(new ResourceDetails(new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote)));
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        const string edit = "button[aria-label='Изменить единицу']";
        page.WaitForElement(edit);
        var click = new Microsoft.AspNetCore.Components.Web.MouseEventArgs();
        foreach (var answer in new[] { "Отмена", "Да" })
        {
            var unit = page.FindComponent<Clayzor.Lib.Web.Controls.Components.Select.ClaySelect<ResourceOption, int?>>();
            var opening = page.InvokeAsync(() => unit.Instance.ValueChanged.InvokeAsync(null));
            provider.WaitForAssertion(() => Assert.Contains("Продолжить?", provider.Markup));
            await provider.FindAll("button").Single(b => b.TextContent.Trim() == answer).ClickAsync(click);
            await opening;
            if (answer == "Да")
            {
                Assert.Empty(page.FindAll(edit));
                Assert.True(page.FindComponent<ResourceCard>().Instance.Modified);
                var reset = page.FindAll("button").Single(b => b.TextContent.Trim() == "Отмена").ClickAsync(click);
                provider.WaitForAssertion(() => Assert.Contains("Отменить правки", provider.Markup));
                await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Отменить правки").ClickAsync(click);
                await reset;
            }
            page.WaitForElement(edit);
            Assert.Contains("796", page.Find(".resource-unit-line").TextContent);
            Assert.Contains("коробка", page.Find("#resource-units").TextContent);
            Assert.False(page.FindComponent<ResourceCard>().Instance.Modified);
        }
        Assert.Single(db.CommandLog);
        Assert.Equal(3, remote.CommandLog.Count);
    }

    /// <summary>Форма и сервер отклоняют одинаковые недопустимые значения до записи.</summary>
    [Theory]
    [InlineData("", "", "0")]
    [InlineData("  ", "", "0")]
    [InlineData("Ёлка", "Ё", "0")]
    [InlineData("Ёлка", "Газ", "0")]
    [InlineData("Ёлка", "", "")]
    [InlineData("Ёлка", "", "-1")]
    [InlineData("Ёлка", "", "9")]
    public async Task ValidateFinalInput(string name, string latin, string precision)
    {
        await using var ctx = new BunitContext();
        var row = Row(220, "Образец");
        row["Editable"] = true;
        row["Scale"] = 0;
        var db = Prepare(ctx, [Script.Rows(row)], "");
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input(name);
        page.FindAll(".resource-data textarea")[1].Input(latin);
        page.Find(".resource-unit-line input").Input(precision);
        await page.FindAll("button").Single(b => b.TextContent.Trim() == "Применить")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        var error = Assert.Throws<FormatException>(() => ResourceNode.ValidateCard(name, latin, precision));
        Assert.Contains(error.Message, page.Find(".mud-alert").TextContent);
        Assert.True(page.FindComponent<ResourceCard>().Instance.Modified);
        Assert.Single(db.CommandLog);
        Assert.Equal(("Ёлка", "Fir", 0), ResourceNode.ValidateCard("Ёлка", "Fir", "0"));
    }

    /// <summary>Ошибочные поля и попытка замены самим собой не вызывают запись.</summary>
    [Fact]
    public async Task CardRejectsInvalidInput()
    {
        using var conn = new ScriptedConnection(new(), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => conn);
        var row = new ResourceNode { Id = 7, Parent = 1, Editable = true };
        foreach (var (name, latin, scale) in new[] { (" ", "", "0"), ("Газ", "Ё", "1"), ("Газ", "", "9"), ("Газ", "", "") })
            await Assert.ThrowsAsync<FormatException>(() => row.SaveCardAsync(db, db, 4, ResourceAction.Open, name, latin, scale));
        Assert.False(await row.DeleteCardAsync(db, db, db, 4, 7));
        Assert.Empty(conn.CommandLog);
    }

    /// <summary>Просмотр доступен для предка и подгруженного узла вне совпадений поиска.</summary>
    [Fact]
    public async Task BrowseFilteredBranch()
    {
        await using var ctx = new BunitContext();
        var dollar = Row(184, "доллар", 1);
        dollar["HasChildren"] = true;
        var db = Prepare(ctx, [Script.Rows(Row(1, "Деньги", null, false), dollar),
            Script.Rows(dollar), Script.Rows(Row(186, "Французский франк", 184))], "search=долл");
        var page = RenderSearch(ctx);
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("[role=treeitem]").Count), TimeSpan.FromSeconds(4));
        var tree = page.FindComponent<ClayTreeView>().Instance;
        await page.InvokeAsync(() => tree.CollapseNodeAsync("1"));
        await page.InvokeAsync(() => tree.ExpandNodeAsync("1"));
        await page.InvokeAsync(() => tree.ExpandNodeAsync("184"));
        Assert.Contains("Французский франк", page.Find(".clay-tree").TextContent);
        foreach (var (id, name) in new[] { (184, "доллар"), (186, "Французский франк"), (1, "Деньги") })
        {
            page.FindAll("[data-clay-tree-caption]").Single(x => x.TextContent.Contains(name)).Click();
            page.WaitForAssertion(() => Assert.Contains(name, page.Find(".clay-tree-panel-details").TextContent));
            Assert.Equal(id, page.FindComponent<ResourcePermissions>().Instance.ResourceId);
        }
        Assert.Equal(3, db.CommandLog.Count);
    }

    /// <summary>Узел пути не возвращается. При смене фильтра прежняя строка сразу теряет действие выбора.</summary>
    [Fact]
    public async Task SelectionIsLimitedToCurrentMatches()
    {
        await using var ctx = new BunitContext();
        var conn = Prepare(ctx, [Script.Rows(Row(1, "Нефть", null, false), Row(2, "Газ", 1)), Script.Rows(Row(2, "Газ", 1), Row(3, "Бензин", 1)), Script.Rows()],
            "return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost&search=Газ");
        var page = RenderSearch(ctx);
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("[role=treeitem]").Count), TimeSpan.FromSeconds(4));
        Assert.Single(conn.CommandLog);
        Assert.Single(page.FindAll(".clay-tree button").Where(x => x.GetAttribute("aria-label") == "Выбрать ресурс"));
        var tree = page.FindComponent<ClayTreeView>();
        Assert.Equal("Газ", tree.Instance.QuickSearchText);
        Assert.Equal("Газ", page.Find(".resources-search input").GetAttribute("value"));
        Assert.False(tree.Instance.HasActiveFilter);
        Assert.Contains("(отфильтровано)", page.Markup);
        Assert.DoesNotContain("Бензин", page.Markup);
        Assert.Single(page.FindAll(".clay-tree-mark--match"));
        await page.InvokeAsync(() => tree.Instance.CollapseNodeAsync("1"));
        Assert.Single(page.FindAll("[role=treeitem]"));
        await page.InvokeAsync(() => tree.Instance.ExpandNodeAsync("1"));
        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll("[role=treeitem]").Count));
        Assert.Contains("Бензин", page.Markup);
        var extra = page.FindAll("[data-clay-tree-caption]").Single(x => x.TextContent.Contains("Бензин"));
        extra.Click();
        page.FindAll("[data-clay-tree-caption]").Single(x => x.TextContent.Contains("Бензин")).DoubleClick();
        Assert.Empty(page.FindAll(".clay-tree-panel-details button[aria-label='Выбрать']"));
        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.DoesNotContain("(отфильтровано)", page.Markup);
        Assert.Single(page.FindAll(".clay-tree button").Where(x => x.GetAttribute("aria-label") == "Выбрать ресурс"));
        Assert.Equal(2, conn.CommandLog.Count);
        Assert.Equal(1, conn.ParameterLog.Last()["ParentId"]);
        Assert.Single(page.FindAll(".resources-search input"));
        Assert.Equal(3, tree.Instance.Options.FilterColumns!.Count);
        Assert.DoesNotContain("Искать вхождение", page.Markup);
        await page.InvokeAsync(() => tree.Instance.QuickSearchAsync("Новый"));
        page.WaitForAssertion(() => Assert.Equal("Ресурсы не найдены. Измените условия или сбросьте поиск.",
            Assert.Single(page.FindAll(".clay-tree-empty")).TextContent.Trim()));
        Assert.Empty(page.FindAll(".clay-search-summary"));
        Assert.DoesNotContain("Нет данных", page.Find(".clay-tree").TextContent);
        Assert.DoesNotContain(page.FindAll(".clay-tree button"), x => x.GetAttribute("aria-label") == "Выбрать ресурс");
        Assert.Equal(3, conn.CommandLog.Count);
    }

    /// <summary>Очистка быстрого поиска из адреса возвращает корни. Отдельная кнопка настройки не появляется.</summary>
    [Fact]
    public async Task BuiltInClearRestoresRootLevel()
    {
        await using var ctx = new BunitContext();
        var conn = Prepare(ctx, [Script.Rows(Row(7, "Газ")), Script.Rows(Row(1, "Корень"))], "search=Газ");
        var page = RenderSearch(ctx);
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".clay-tree-mark--match")), TimeSpan.FromSeconds(4));
        var search = page.FindComponent<ClayTreeQuickSearch>();
        Assert.Same(page.FindComponent<ClayTreeView>().Instance, search.Instance.Tree);
        Assert.Empty(page.FindAll("button[aria-label='Удалить фильтр']"));
        var field = search.FindComponent<MudBlazor.MudTextField<string>>();
        Assert.True(field.Instance.Clearable);
        Assert.Equal(MudBlazor.Icons.Material.Filled.Search, field.Instance.AdornmentIcon);
        await page.InvokeAsync(() => field.Instance.OnClearButtonClick.InvokeAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        page.WaitForAssertion(() => Assert.Contains("Корень", page.Markup));
        Assert.Empty(search.Instance.Tree!.QuickSearchText);
        Assert.DoesNotContain("Поиск изменён", page.Markup);
        Assert.Equal(2, conn.CommandLog.Count);
    }

    /// <summary>Пока A выполняется, новый быстрый поиск начинает Б. Завершение A не меняет дерево Б.</summary>
    [Fact]
    public async Task NewSearchWins()
    {
        await using var ctx = new BunitContext();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var conn = Prepare(ctx, [Script.Rows(Row(1, "Начало")),
            new() { Rows = [Row(1, "Прежний")], Started = started, Release = release },
            Script.Rows(Row(2, "Последний"))], "");
        var page = RenderSearch(ctx);
        page.WaitForAssertion(() => Assert.Contains("Начало", page.Markup), TimeSpan.FromSeconds(4));
        var tree = page.FindComponent<ClayTreeView>().Instance;
        var slow = page.InvokeAsync(() => tree.QuickSearchAsync("А"));
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await page.InvokeAsync(() => tree.QuickSearchAsync("Б"));
        }
        finally { release.TrySetResult(); }
        await slow;
        page.WaitForAssertion(() => Assert.Contains("Последний", page.Markup), TimeSpan.FromSeconds(4));
        Assert.DoesNotContain("Прежний", page.Markup);
        Assert.Equal(3, conn.CommandLog.Count);
    }

    /// <summary>Операторы штатного фильтра дерева сохраняют границы области и параметризацию значений.</summary>
    [Theory]
    [InlineData(ColumnFilterOperator.Contains, "%газ%")]
    [InlineData(ColumnFilterOperator.StartsWith, "газ%")]
    public async Task NativeFilter(ColumnFilterOperator op, string expected)
    {
        var connection = new ScriptedConnection(new([Script.Rows(Row(1, "газ"))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var query = new ResourceQuery(ResourceScope.Search("1", null), new(false, false, []), "", false, HasTreeFilter: true);
        var filter = new ClayFilterGroupNode { Nodes = [new ColumnFilter { Column = "Name", Operator = op, Value = "газ" }] };
        var result = await ResourceSearch.ReadAsync(db, db, query, default,
            args => ClayCompositeSqlBuilder.Build(filter, args, new HashSet<string> { "Name" }));
        Assert.Equal(1, Assert.Single(result.Matches));
        var sql = Assert.Single(connection.CommandLog);
        Assert.Contains("Name LIKE @p0", sql);
        Assert.Contains("r.L>=a.L AND r.R<=a.R", sql);
        Assert.Equal("<r id='1' mode='16'/>", connection.ParameterLog.Single()["Roots"]);
        Assert.DoesNotContain("газ", sql);
        Assert.Equal(expected, Assert.Single(connection.ParameterLog)["p0"]);
    }

    /// <summary>Штатная панель открывает общий диалог, повторный запрос сохраняет условия, очистка снимает их.</summary>
    [Fact]
    public async Task StandardTreeDialog()
    {
        await using var ctx = new BunitContext();
        var rows = Script.Rows(Row(1, "Газ"));
        var conn = Prepare(ctx, [rows, rows, rows, rows], "");
        var dialogs = ctx.Services.GetRequiredService<MudBlazor.IDialogService>();
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var popup = new TaskCompletionSource<MudBlazor.IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        dialogs.DialogInstanceAddedAsync += reference => { popup.TrySetResult(reference); return Task.CompletedTask; };
        var page = RenderSearch(ctx);
        page.WaitForAssertion(() => Assert.Contains("Газ", page.Markup), TimeSpan.FromSeconds(4));
        var tree = page.FindComponent<ClayTreeView>().Instance;
        var opening = page.InvokeAsync(tree.OpenFilterDialogAsync);
        var dialog = await popup.Task.WaitAsync(TimeSpan.FromSeconds(4));
        provider.WaitForAssertion(() => Assert.Single(provider.FindComponents<ClayFilterDialog>()));
        var filter = new ClayFilterGroupNode { Nodes = [new ColumnFilter
            { Column = "Name", Operator = ColumnFilterOperator.StartsWith, Value = "Газ" }] };
        await provider.InvokeAsync(() => dialog.Close(MudBlazor.DialogResult.Ok(filter)));
        await opening.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(tree.HasActiveFilter);
        Assert.Equal("Газ%", conn.ParameterLog.Last()["p0"]);
        await page.Find("button[aria-label='Обновить дерево']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        page.WaitForAssertion(() =>
        {
            Assert.Equal(3, conn.CommandLog.Count);
            Assert.Equal("Газ%", conn.ParameterLog.Last()["p0"]);
        }, TimeSpan.FromSeconds(4));
        await page.InvokeAsync(tree.ClearFilterAsync);
        page.WaitForAssertion(() =>
        {
            Assert.Equal(4, conn.CommandLog.Count);
            Assert.False(tree.HasActiveFilter);
            Assert.False(conn.ParameterLog.Last().ContainsKey("p0"));
        }, TimeSpan.FromSeconds(4));
    }

    /// <summary>Начальная загрузка получает корни, изменение строки не обращается к SQL до Enter.</summary>
    [Fact]
    public async Task LazyAndEnter()
    {
        await using var ctx = new BunitContext();
        var root = Row(1, "Корень");
        root["HasChildren"] = true;
        root["LatinName"] = "Excluded Latin caption";
        var found = Row(7, "Газ");
        found["Total"] = 121;
        var conn = Prepare(ctx, [Script.Rows(root), Script.Rows(Row(2, "Потомок", 1)), Script.Rows(found)], "");
        var page = RenderSearch(ctx);
        page.WaitForAssertion(() => Assert.Contains("Корень", page.Markup), TimeSpan.FromSeconds(4));
        Assert.DoesNotContain("Excluded Latin caption", page.Markup);
        Assert.Equal("(1)", page.Find(".resource-code").TextContent);
        Assert.Single(conn.CommandLog);
        Assert.Contains("r.Parent=@ParentId", conn.CommandLog[0]);
        Assert.Equal(DBNull.Value, conn.ParameterLog[0]["ParentId"]);
        var tree = page.FindComponent<ClayTreeView>().Instance;
        Assert.True(tree.Options.EnableDragDrop);
        Assert.NotNull(tree.Options.ReorderNodeAsync);
        Assert.NotNull(tree.Options.ReparentNodeAsync);
        await page.InvokeAsync(() => tree.ExpandNodeAsync("1"));
        Assert.Contains("Потомок", page.Markup);
        Assert.Equal(1, conn.ParameterLog[1]["ParentId"]);
        Assert.Single(ctx.JSInterop.Invocations["clayGridInline.focusFirst"]);
        var input = page.Find(".resources-search input");
        Assert.Single(page.FindComponents<ClayTreeQuickSearch>());
        Assert.True(string.IsNullOrEmpty(input.GetAttribute("value")));
        Assert.Equal("Быстрый поиск", input.GetAttribute("placeholder"));
        input.Input("Г");
        input.Input("Газ");
        Assert.Empty(page.FindAll(".resources-search > button[aria-label='Очистить фильтр и поиск']"));
        Assert.Empty(page.FindAll("[aria-label='Удалить фильтр']"));
        await Task.Delay(400);
        Assert.Equal(2, conn.CommandLog.Count);
        await page.Find(".resources-search input").KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Enter" });
        page.WaitForAssertion(() => Assert.Contains("Показаны первые 100", page.Markup));
        Assert.Equal(3, conn.CommandLog.Count);
        Assert.Equal(100, conn.ParameterLog.Last()["Limit"]);
        Assert.Equal("<w>гaз</w>", conn.ParameterLog.Last()["Words"]);
        Assert.DoesNotContain("fn_ReplaceRusLat", conn.CommandLog.Last());
        Assert.Contains("CHARINDEX(N' '+t.Word,N' '+r.РесурсRL)", conn.CommandLog.Last());
        Assert.Contains("Найдено ресурсов: 121", page.Find(".clay-tree-panel-pane .clay-tree-toolbar-info").TextContent);
    }

    /// <summary>Проверяет ветви штатных команд перемещения без записи в Справочники.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(false, -1)]
    [InlineData(true, 0)]
    public async Task Movement(bool reorder, int outcome)
    {
        using var conn = new ScriptedConnection(new([new() { Scalar = outcome }]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => conn);
        var source = new ResourceNode { Id = 3, Parent = 1, Left = 2, Right = 7 };
        var other = new ResourceNode { Id = 8, Parent = 1, Left = 8, Right = 9 };
        var descendant = new ResourceNode { Id = 5, Parent = 3, Left = 3, Right = 4 };
        var root = new ResourceNode { Id = 1, Left = 1, Right = 10 };
        Assert.NotNull(await ResourceSearch.MoveAsync(db, 27, root, other, false, default));
        Assert.NotNull(await ResourceSearch.MoveAsync(db, 27, source, source, false, default));
        Assert.NotNull(await ResourceSearch.MoveAsync(db, 27, source, descendant, false, default));
        Assert.NotNull(await ResourceSearch.MoveAsync(db, 0, source, other, reorder, default));
        Assert.Empty(conn.CommandLog);
        var failure = await ResourceSearch.MoveAsync(db, 27, source, other, reorder, default);
        Assert.Equal(outcome == 1, failure == null);
        var parameters = Assert.Single(conn.ParameterLog);
        Assert.Equal(27, parameters["Actor"]);
        Assert.False(parameters.ContainsKey("Login"));
        Assert.False(parameters.ContainsKey("ActorGuid"));
        var command = Assert.Single(conn.CommandLog);
        Assert.Contains("КодСотрудника=@Actor", command);
        Assert.DoesNotContain("Инвентаризация.dbo.Сотрудники", command);
        Assert.DoesNotContain("SUSER_", command);
        Assert.Equal(reorder, parameters["Reorder"]);
        Assert.Equal(3, parameters["Id"]);
        Assert.Equal(8, parameters["Target"]);
        Assert.Equal(2, parameters["ExpectedLeft"]);
        Assert.Equal(8, parameters["TargetLeft"]);
        Assert.Contains("vwРесурсыТекущегоСотрудника_Редактирование", Assert.Single(conn.CommandLog));
    }

    /// <summary>Ошибка пустой конфигурации указывает конкретное подключение справочника.</summary>
    [Fact]
    public void MissingResourceConnection()
    {
        var config = new ConfigurationBuilder().Build();
        Assert.Contains("DS_resource", Assert.Throws<InvalidOperationException>(() => config.RequireConnection("DS_resource")).Message);
    }

    /// <summary>Проверяет оба подключения и отказ без расширения выдачи при потере слова.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WordNormalizationBelongsToUsers(bool complete)
    {
        var response = complete ? Script.Rows(Script.Row(("Word", "tect"))) : Script.Rows();
        using var local = new ScriptedConnection(new([response]), false);
        using var remote = new ScriptedConnection(new([Script.Rows()]), false);
        using var users = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => local);
        using var resources = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var query = new ResourceQuery(new(), new(false, false, []), "Тест", false);
        if (complete)
        {
            await ResourceSearch.ReadAsync(resources, users, query, default);
            Assert.Equal("<w>tect</w>", Assert.Single(remote.ParameterLog)["Words"]);
            Assert.DoesNotContain("Инвентаризация.", Assert.Single(remote.CommandLog));
        }
        else
        {
            await Assert.ThrowsAsync<FormatException>(() => ResourceSearch.ReadAsync(resources, users, query, default));
            Assert.Empty(remote.CommandLog);
        }
        Assert.Contains("dbo.fn_ReplaceRusLat", Assert.Single(local.CommandLog));
        Assert.Equal("<w>Тест</w>", Assert.Single(local.ParameterLog)["Words"]);
    }

    /// <summary>При resID SQL не запрашивает соседей на каждом уровне пути.</summary>
    [Fact]
    public async Task RestoreSelectedBranchWithoutSiblings()
    {
        await using var ctx = new BunitContext();
        var root = Row(1, "Корень", null, false);
        var middle = Row(2, "Родитель", 1, false);
        var selected = Row(3, "Цель", 2);
        foreach (var row in new[] { root, middle, selected }) row["HasChildren"] = true;
        var db = Prepare(ctx, [Script.Rows(root, middle, selected), Script.Rows(Row(4, "Потомок", 3))], "resID=3");
        var page = RenderSearch(ctx);
        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll("[role=treeitem]").Count), TimeSpan.FromSeconds(4));
        Assert.NotNull(page.Find("[data-clay-tree-node='3'][aria-selected='true']"));
        Assert.Equal(2, db.CommandLog.Count);
        Assert.Equal(3, db.ParameterLog.Last()["ParentId"]);
    }

    /// <summary>Просмотр прав не разрешает запись и не смешивает сотрудника с логином справочника.</summary>
    [Fact]
    public async Task ReadOnlyGrantsInSearch()
    {
        await using var ctx = new BunitContext();
        var rows = Script.Rows(Row(1, "Ресурс"));
        var conn = Prepare(ctx, [rows, Script.Rows(Script.Row(("value", 0))),
            Script.Rows(Script.Row(("КодСотрудника", 33), ("Сотрудник", "Обладатель права"),
                ("МожетДаватьПрава", (byte)0), ("Наследуется", 1)))], "resID=1");
        using var directory = new ScriptedConnection(new([Script.Rows()]), false);
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory));
        var page = RenderSearch(ctx);
        page.WaitForAssertion(() => Assert.Contains("Права на редактирование", page.Markup));
        await page.InvokeAsync(() => page.FindComponent<MudBlazor.MudTabs>().Instance.ActivatePanelAsync(3));
        page.WaitForAssertion(() => Assert.Contains("Обладатель права", page.Find("#resource-rights").TextContent));
        Assert.Equal(2, page.FindAll("#resource-rights [role=checkbox]").Count);
        Assert.All(page.FindAll("#resource-rights [role=checkbox]"), item => Assert.True(item.HasAttribute("aria-disabled")));
        Assert.Equal(4, Assert.Single(directory.ParameterLog)["Actor"]);
        Assert.Equal(3, conn.CommandLog.Count);
    }

    /// <summary>Изменения списка организаций локальны для диалога, при отмене исходные лица остаются.</summary>
    [Fact]
    public async Task CancelPeopleDialog()
    {
        await using var ctx = new BunitContext();
        Prepare(ctx, [], "");
        var rows = Script.Rows(Script.Row(("КодЛица", 21), ("Кличка", "Вторая")),
                               Script.Row(("КодЛица", 17), ("Кличка", "Первая")));
        using var directory = new ScriptedConnection(new([rows]), false);
        ctx.Services.AddSingleton(new Clayzor.Lib.Web.DBSelect.Persons.PersonSelectDataSource(
            new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory)));
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var initial = ResourcePersons.Parse("17,21-0-1");
        var dialog = await ctx.Services.GetRequiredService<MudBlazor.IDialogService>().ShowAsync<FilterOrgs>(
            "Организации", new MudBlazor.DialogParameters { ["Initial"] = initial });
        provider.WaitForAssertion(() => Assert.Contains("Вторая", provider.Markup));
        Assert.True(provider.Markup.IndexOf("Первая", StringComparison.Ordinal) < provider.Markup.IndexOf("Вторая", StringComparison.Ordinal));
        Assert.Contains("Связаны со всеми", provider.Markup);
        await provider.FindAll("button[aria-label='Удалить из списка']").First().ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.DoesNotContain("Связаны со всеми", provider.Markup);
        Assert.DoesNotContain("Первая", provider.Markup);
        await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Очистить")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Empty(provider.FindAll(".resource-org-row"));
        Assert.Contains("Только неиспользуемые ресурсы", provider.Markup);
        Assert.Equal("false", provider.Find("[role=checkbox]").GetAttribute("aria-checked"));
        await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Отмена").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.True((await dialog.Result)!.Canceled);
        Assert.Equal([17, 21], initial.Ids.ToArray());
        Assert.True(initial.Enabled && initial.All);
        Assert.Single(directory.CommandLog);
    }

    private const string PickerUrl = "return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost";

    /// <summary>Пока дерево не обновлено, загруженная строка не выдаётся ни стрелкой, ни двойным щелчком.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnsavedCriteriaPreventReturn(bool changeText)
    {
        await using var ctx = new BunitContext();
        var rows = Script.Rows(Row(7, "Газ"));
        var settings = new System.Data.DataTable();
        settings.Columns.Add("Name", typeof(string));
        settings.Columns.Add("Value", typeof(string));
        settings.Rows.Add("ResourceOrgList", "17");
        var prefs = new ScriptEntry { ReaderFactory = () => settings.CreateDataReader() };
        var connection = Prepare(ctx, [rows, Script.Rows()], PickerUrl, prefs);
        var provider = ctx.Render<MudBlazor.MudDialogProvider>();
        var page = RenderSearch(ctx);
        const string arrow = "button[aria-label='Выбрать ресурс']";
        page.WaitForElement(arrow, TimeSpan.FromSeconds(4));
        var oldChoice = page.FindComponents<ClayButton>().Single(b => b.Instance.Text == "Выбрать ресурс").Instance.OnClick;
        if (changeText) page.Find(".resources-search input").Input("Вода");
        else
        {
            var opening = page.Find("button[aria-label='Фильтр по организациям']").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            provider.WaitForAssertion(() => Assert.Contains("Первая", provider.Markup));
            provider.Find(".resource-org-filter [role=checkbox]").Click();
            await provider.FindAll("button").Single(b => b.TextContent.Trim() == "OK")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            await opening;
            page.WaitForAssertion(() => Assert.Equal(2, connection.CommandLog.Count));
        }
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(arrow)));
        if (changeText) page.Find("[data-clay-tree-caption]").DoubleClick();
        await page.InvokeAsync(() => oldChoice.InvokeAsync());
        Assert.Equal(changeText ? 1 : 2, connection.CommandLog.Count);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Повторный ввод во время перепроверки отменяет прежний ответ даже при восстановлении строки.</summary>
    [Fact]
    public async Task SelectionDoesNotSurviveAnInputRoundTrip()
    {
        await using var ctx = new BunitContext();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = Prepare(ctx, [Script.Rows(Row(7, "Газ")),
            new() { Rows = [Row(7, "Газ")], Started = started, Release = release }], PickerUrl);
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        var page = RenderSearch(ctx);
        var choose = page.WaitForElement("button[aria-label='Выбрать ресурс']", TimeSpan.FromSeconds(4))
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            page.Find(".resources-search input").Input("Вода");
            page.Find(".resources-search input").Input("");
        }
        finally { release.TrySetResult(); }
        await choose.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(2, connection.CommandLog.Count);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Стрелка Search.aspx возвращает строковый код без подписи, как RenderNodeButton V3.</summary>
    /// <summary>Обе отметки уходят одной передачей с подписями после повторной проверки.</summary>
    [Fact]
    public async Task MultipleTreeItems()
    {
        await using var ctx = new BunitContext();
        var rows = Script.Rows(Row(10, "Один"), Row(30, "Два"));
        Prepare(ctx, [rows, Script.Rows(Row(30, "Два")), rows, rows], "return=2&returnFormat=items&requestId=12345678123456781234567812345678&returnOrigin=http://localhost:5020");
        ctx.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(true);
        var page = RenderSearch(ctx);
        foreach (var name in new[] { "Два", "Один" })
            await page.WaitForElement($"input[aria-label='{name}']", TimeSpan.FromSeconds(5))
                .ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });
        await page.FindAll(".clay-dialog-actions button").Single(b => b.TextContent.Trim()=="OK").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        var result = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        var json = System.Text.Json.JsonSerializer.SerializeToElement(result.Arguments[1]);
        Assert.Equal(2, json.GetArrayLength());
        Assert.Equal(10, json[0].GetProperty("value").GetInt32());
        Assert.Equal("Один", json[0].GetProperty("label").GetString());
        Assert.Equal(30, json[1].GetProperty("value").GetInt32());
        Assert.Equal("Два", json[1].GetProperty("label").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MvcSearchButtonUsesLegacyPayload(bool trusted)
    {
        await using var ctx = new BunitContext();
        var rows = Script.Rows(Row(42, "Кириллица + \"кавычки\""));
        const string control = "Поле + 1";
        var origin = trusted ? "http://localhost" : "http://foreign.invalid";
        Prepare(ctx, [rows, rows], "return=1&control=" + Uri.EscapeDataString(control) +
            "&callbackkey=token&callbackUrl=" + Uri.EscapeDataString(origin + "/app/DialogResult.ashx"));
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(true);
        var page = RenderSearch(ctx);
        await page.WaitForElement("button[aria-label='Выбрать ресурс']", TimeSpan.FromSeconds(4))
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        if (!trusted)
        {
            Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
            Assert.Contains("Не удалось передать ресурс", page.Markup);
            return;
        }
        var result = Assert.Single(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Equal(control, result.Arguments[1]);
        Assert.Equal("token", result.Arguments[2]);
        Assert.Equal(false, result.Arguments[3]);
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(result.Arguments[4]);
        Assert.Equal(1, payload.GetArrayLength());
        Assert.Equal("42", payload[0].GetProperty("value").GetString());
        Assert.Equal("Кириллица + \"кавычки\"", payload[0].GetProperty("label").GetString());
    }
}
