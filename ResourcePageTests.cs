using Clayzor.Lib.Entities.Resources;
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
    private static ScriptEntry Actor() => Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор")));
    private static Dictionary<string, object?> Row(int id, string name, int? parent = null, bool match = true) =>
        Script.Row(("Id", id), ("Name", name), ("TextMatch", match), ("Parent", (object?)parent ?? DBNull.Value),
            ("Left", id), ("Right", parent.HasValue ? id + 1 : id + 10));

    private static ScriptedConnection Prepare(BunitContext ctx, IEnumerable<ScriptEntry> resourceRows, string query)
    {
        DapperColumnMapper.Initialize();
        var users = new ScriptedConnection(new([Actor(), Script.Rows(), Actor(), Actor(), Actor()]), false);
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
        ctx.Services.AddScoped<ClayTreeMemoryStateStore>();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddSingleton(new DbManager("Server=fixture", errors, () => resources));
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=fixture", errors, () => users));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        var nav = new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Search.aspx?" + query);
        ctx.Services.AddSingleton<NavigationManager>(nav);
        return resources;
    }

    /// <summary>Узел пути не возвращается. При смене фильтра прежняя строка сразу теряет действие выбора.</summary>
    [Fact]
    public async Task SelectionIsLimitedToCurrentMatches()
    {
        await using var ctx = new BunitContext();
        var conn = Prepare(ctx, [Script.Rows(Row(1, "Нефть", null, false), Row(2, "Газ", 1)), Script.Rows(Row(2, "Газ", 1), Row(3, "Бензин", 1)), Script.Rows()],
            "return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost&search=Газ");
        var page = ctx.Render<Home>();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("[role=treeitem]").Count), TimeSpan.FromSeconds(4));
        Assert.Single(conn.CommandLog);
        Assert.Single(page.FindAll(".clay-tree button").Where(x => x.GetAttribute("aria-label") == "Выбрать ресурс"));
        var tree = page.FindComponent<ClayTreeView>();
        Assert.True(tree.Instance.HasActiveFilter);
        Assert.Contains("(отфильтровано)", page.Markup);
        Assert.DoesNotContain("Бензин", page.Markup);
        Assert.Single(page.FindAll(".clay-tree-mark--match"));
        await page.InvokeAsync(() => tree.Instance.CollapseNodeAsync("1"));
        Assert.Single(page.FindAll("[role=treeitem]"));
        await page.InvokeAsync(() => tree.Instance.ExpandNodeAsync("1"));
        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll("[role=treeitem]").Count));
        Assert.Contains("Бензин", page.Markup);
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
        var page = ctx.Render<Home>();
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
        var result = await ResourceSearch.ReadAsync(db, query, default,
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
        var page = ctx.Render<Home>();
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
        var page = ctx.Render<Home>();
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
        input.Input("Г");
        input.Input("Газ");
        await Task.Delay(400);
        Assert.Equal(2, conn.CommandLog.Count);
        await page.Find(".resources-search").KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Enter" });
        page.WaitForAssertion(() => Assert.Contains("Показаны первые 100", page.Markup));
        Assert.Equal(3, conn.CommandLog.Count);
        Assert.Equal(100, conn.ParameterLog.Last()["Limit"]);
        Assert.Equal("<w>Газ</w>", conn.ParameterLog.Last()["Words"]);
        Assert.Contains("fn_ReplaceRusLat", conn.CommandLog.Last());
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
        Assert.NotNull(await ResourceSearch.MoveAsync(db, 4, "test", root, other, false, default));
        Assert.NotNull(await ResourceSearch.MoveAsync(db, 4, "test", source, source, false, default));
        Assert.NotNull(await ResourceSearch.MoveAsync(db, 4, "test", source, descendant, false, default));
        Assert.Empty(conn.CommandLog);
        var failure = await ResourceSearch.MoveAsync(db, 4, "test", source, other, reorder, default);
        Assert.Equal(outcome == 1, failure == null);
        var parameters = Assert.Single(conn.ParameterLog);
        Assert.Equal(reorder, parameters["Reorder"]);
        Assert.Equal(3, parameters["Id"]);
        Assert.Equal(8, parameters["Target"]);
        Assert.Equal(2, parameters["ExpectedLeft"]);
        Assert.Equal(8, parameters["TargetLeft"]);
        Assert.Contains("vwРесурсыТекущегоСотрудника_Редактирование", Assert.Single(conn.CommandLog));
    }
}
