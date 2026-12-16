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
public class ResourcePageTests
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
        var opening = button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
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

    private static ScriptedConnection Prepare(BunitContext ctx, IEnumerable<ScriptEntry> resourceRows, string query, ScriptEntry? settings = null)
    {
        DapperColumnMapper.Initialize();
        var users = new ScriptedConnection(new([Actor(), Script.Rows(), settings ?? Script.Rows(),
            Script.Rows(Script.Row(("Word", "гaз"))), Script.Rows(Script.Row(("Word", "новый")))]), false);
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
        page.WaitForAssertion(() => Assert.Contains("Ресурсы не найдены", page.Markup));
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
        page.WaitForAssertion(() => Assert.Contains("Права доступа", page.Markup));
        await page.InvokeAsync(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Права доступа")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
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
            await provider.FindAll("button").Single(b => b.TextContent.Trim() == "ОК")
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
        Assert.Equal("""[{"value":"42","label":""}]""", System.Text.Json.JsonSerializer.Serialize(result.Arguments[4]));
    }
}
