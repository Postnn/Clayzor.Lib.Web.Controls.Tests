using MudBlazor.Extensions;
using MudBlazor;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree.DataSources;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Clayzor.Lib.Web.Controls.Components.Tree.State;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки серверного быстрого поиска ClayTreeView.</summary>
public sealed class ClayTreeQuickSearchTests
{
    /// <summary>Ввод, пауза, потеря фокуса и повтор клавиши не запускают запрос. Enter отправляет всю строку.</summary>
    [Fact]
    public async Task InputWaitsForEnterAndClearResetsSearch()
    {
        await using var context = CreateContext();
        var source = new RecordingSource();
        var tree = context.Render<ClayTreeView>(p => p
            .Add(c => c.Options, Options())
            .Add(c => c.DataSource, source));
        Assert.Equal("Нет данных", tree.WaitForElement(".clay-tree-empty").TextContent.Trim());
        var search = context.Render<ClayTreeQuickSearch>(p => p.Add(c => c.Tree, tree.Instance));
        search.Find("input").Input("Мос");
        await Task.Delay(400);
        search.Find("input").Blur();
        Assert.Null(source.LastSql);
        search.Find("input").Input("Москва");
        await search.Find("input").KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Enter", Repeat = true });
        Assert.Null(source.LastSql);
        await search.Find("input").KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("%Москва%", source.LastParameters.Get<string>("p0"));
        Assert.Equal("Москва", tree.Instance.QuickSearchText);
        var field = search.FindComponent<MudBlazor.MudTextField<string>>();
        await search.InvokeAsync(() => field.Instance.OnClearButtonClick.InvokeAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        Assert.Empty(tree.Instance.QuickSearchText);
        Assert.Empty(tree.Instance.RootNodes);
    }

    [Fact]
    public async Task QuickSearch_CombinesWithCustomFilterAndClearRestoresCustomFilter()
    {
        await using var context = CreateContext();
        var source = new RecordingSource();
        var tree = context.Render<ClayTreeView>(parameters => parameters
            .Add(component => component.Options, Options())
            .Add(component => component.DataSource, source));
        tree.WaitForElement(".clay-tree-empty");
        tree.Instance.ApplyQueryFilter("?codearea=7");

        await tree.InvokeAsync(() => tree.Instance.QuickSearchAsync("Москва"));

        tree.WaitForAssertion(() => Assert.NotNull(source.LastSql));
        Assert.Contains("Id = @p0", source.LastSql);
        Assert.Contains("Text LIKE @p1", source.LastSql);
        Assert.Contains(" AND ", source.LastSql);
        Assert.Equal("7", source.LastParameters.Get<string>("p0"));
        Assert.Equal("%Москва%", source.LastParameters.Get<string>("p1"));
        Assert.Equal(1, tree.Instance.ActiveFilterCount);
        Assert.Equal("match", Assert.Single(tree.Instance.RootNodes).Id);

        await tree.InvokeAsync(() => tree.Instance.QuickSearchAsync(""));

        tree.WaitForAssertion(() => Assert.DoesNotContain("[Text]", source.LastSql));
        Assert.Empty(tree.Instance.QuickSearchText);
        Assert.Equal(1, tree.Instance.ActiveFilterCount);
        Assert.Equal("match", Assert.Single(tree.Instance.RootNodes).Id);
    }

    [Fact]
    public async Task QuickSearch_WithoutCustomFilterShowsAndHidesMarks()
    {
        await using var context = CreateContext();
        var tree = context.Render<ClayTreeView>(parameters => parameters
            .Add(component => component.Options, Options())
            .Add(component => component.DataSource, new RecordingSource()));
        tree.WaitForElement(".clay-tree-empty");
        Assert.False(((IClayTreeView)tree.Instance).MarksVisible);

        await tree.InvokeAsync(() => tree.Instance.QuickSearchAsync("Москва"));

        Assert.True(((IClayTreeView)tree.Instance).MarksVisible);
        tree.WaitForElement(".clay-tree-mark--match");

        await tree.InvokeAsync(() => tree.Instance.QuickSearchAsync(""));

        Assert.False(((IClayTreeView)tree.Instance).MarksVisible);
        Assert.DoesNotContain("clay-tree-mark--match", tree.Markup);
    }

    [Fact]
    public async Task QuickSearch_LateEarlierResponseDoesNotOverwriteLatestInput()
    {
        await using var context = CreateContext();
        var source = new DeferredSource();
        var tree = context.Render<ClayTreeView>(parameters => parameters
            .Add(component => component.Options, Options())
            .Add(component => component.DataSource, source));
        tree.WaitForElement(".clay-tree-empty");

        var first = tree.InvokeAsync(() => tree.Instance.QuickSearchAsync("Старый"));
        await source.FirstRequest.Task.WaitAsync(TimeSpan.FromSeconds(2));
        typeof(ClayTreeView).GetField("_quickSearchRevision", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(tree.Instance, 2);
        source.Requests[0].SetResult(Result("old"));
        await first.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(tree.Instance.RootNodes);

        await tree.InvokeAsync(() => tree.Instance.QuickSearchAsync("Новый"));

        Assert.Equal("new", Assert.Single(tree.Instance.RootNodes).Id);
    }

    /// <summary>Выбор в диалоге, серверная проверка типа и отказ после отзыва доступа.</summary>
    [Fact]
    public async Task NamedConditionInTree()
    {
        await using var context = CreateContext();
        context.Services.AddMudExtensions();
        var popovers = context.Render<MudPopoverProvider>();
        var dialogs = context.Render<MudDialogProvider>();
        var source = new RecordingSource();
        var allowed = true;
        var calls = 0;
        var tree = context.Render<ClayTreeView>(p => p.Add(c => c.Options, Options())
            .Add(c => c.DataSource, source)
            .Add(c => c.ConditionType, "МестаХранения")
            .Add(c => c.Conditions, new ClayNamedCondition[] { new("МестаХранения", 7, "Есть дети"), new("Склады", 7, "Чужой тип") })
            .Add(c => c.ResolveConditionsAsync, (ids, token) =>
            {
                calls++;
                Assert.Equal(7, Assert.Single(ids));
                var map = new Dictionary<int,string>();
                if (allowed) map.Add(7, "R > L + 1");
                return Task.FromResult<IReadOnlyDictionary<int,string>>(map);
            }));
        tree.WaitForElement(".clay-tree-empty");
        var opening = tree.InvokeAsync(() => tree.Instance.OpenFilterDialogAsync());
        dialogs.WaitForElement(".clay-filter-group--root");
        Assert.Equal(new[] { "Сбросить", "OK", "Отмена" },
            dialogs.FindAll(".mud-dialog-actions button").Select(x => x.TextContent.Trim()));
        dialogs.FindAll("button").Single(x => x.TextContent.Contains("Доп. условие")).Click();
        popovers.WaitForElement(".mud-menu-item");
        Assert.DoesNotContain("Чужой тип", popovers.Markup);
        await popovers.FindAll(".mud-menu-item").Single(x => x.TextContent.Contains("Есть дети"))
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        dialogs.WaitForElement(".clay-filter-leaf");
        dialogs.WaitForAssertion(() => Assert.False(dialogs.FindAll(".mud-dialog-actions button")
            .Single(x => x.TextContent.Trim()=="OK").HasAttribute("disabled")));
        await dialogs.FindAll(".mud-dialog-actions button").Single(x => x.TextContent.Trim()=="OK")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await opening.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, calls);
        Assert.Contains("R > L + 1", source.LastSql);
        Assert.Contains("Есть дети", tree.Instance.FilterTooltip);
        Assert.Equal(1, tree.Instance.ActiveFilterCount);
        await tree.InvokeAsync(() => tree.Instance.QuickSearchAsync("тест"));
        Assert.Contains(" AND ", source.LastSql);
        var prior = source.LastSql;
        allowed = false;
        await tree.InvokeAsync(() => tree.Instance.QuickSearchAsync("другое"));
        Assert.Equal(3, calls);
        Assert.Equal(prior, source.LastSql);
        Assert.Empty(tree.Instance.RootNodes);
        Assert.Contains("условие недоступно", tree.Markup);
        await tree.InvokeAsync(() => tree.Instance.ClearFilterAsync());
        Assert.DoesNotContain("R > L", source.LastSql);
        Assert.Single(tree.Instance.RootNodes);
    }

    /// <summary>Ошибка 229 не должна выглядеть как пустая выдача. Повтор с тем же текстом читает свежий узел.</summary>
    [Fact]
    public async Task ResidenceReadRetryRendered()
    {
        await using var context = CreateContext();
        var remote = new ScriptedConnection(new([Script.Error(SqlExceptionFactory.Create(229)),
            Script.Rows(Script.Row(("Id",1),("Name","Новое"),("Parent",0),("L",1),("R",2),("Matched",true)))]),false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var source = new Kesco.App.Web.Residences.Services.ResidenceTree(new ResidenceData(db,db,7),
            [new(){Id=1,Name="Старое",L=1,R=2}],1,true,new(),()=>Task.CompletedTask);
        var options=Options();
        var tree=context.Render<ClayTreeView>(p=>p.Add(x=>x.Options,options).Add(x=>x.DataSource,source));
        tree.WaitForElement(".clay-tree-node-row");
        await tree.InvokeAsync(()=>tree.Instance.QuickSearchAsync("Новое"));
        tree.WaitForElement(".clay-tree-error");
        Assert.Empty(tree.FindAll(".clay-tree-empty"));
        Assert.Null(source.Matches);
        options.RootId=2;
        tree.Render(p=>p.Add(x=>x.Options,options).Add(x=>x.DataSource,source));
        tree.WaitForAssertion(()=>Assert.Contains("Новое",tree.Find(".clay-tree-node-row").TextContent));
        Assert.Empty(tree.FindAll(".clay-tree-error"));
        Assert.Equal("Новое",tree.Instance.QuickSearchText);
        Assert.Equal(2,remote.CommandLog.Count);
    }

    private static BunitContext CreateContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddSingleton<ISqlErrorHandler, FakeSqlErrorHandler>();
        context.Services.AddSingleton(new DbManager("Server=test"));
        context.Services.AddSingleton<IClayTreeStateStore, EmptyState>();
        return context;
    }

    private static ClayTreeOptions Options() => new()
    {
        TreeId = "quick-search",
        SelectSql = "unused",
        HierarchyMode = ClayTreeHierarchyMode.ParentKey,
        Schema = new ClayTreeSchema { IdColumn = "Id", TextColumn = "Text", ParentColumn = "ParentId" },
        PersistExpandedState = false,
        FilterColumns =
        [
            new() { SqlName = "Id", DisplayName = "Код", ColumnType = ColumnType.Number, UrlKey = "codearea" },
            new() { SqlName = "Text", DisplayName = "Название", ColumnType = ColumnType.Text },
        ],
    };

    private static ClayTreeLoadResult Result(string id) =>
        new([new ClayTreeNode { Id = id, RawId = id, Text = id, IsMatch = true }]);

    private sealed class EmptyState : IClayTreeStateStore
    {
        public Task<ClayTreeState?> LoadAsync(string treeId, CancellationToken ct = default) => Task.FromResult<ClayTreeState?>(null);
        public Task SaveAsync(string treeId, ClayTreeState state, CancellationToken ct = default) => Task.CompletedTask;
    }

    private class RecordingSource : IClayTreeDataSource
    {
        public string? LastSql { get; protected set; }
        public DynamicParameters LastParameters { get; protected set; } = new();

        public virtual Task<ClayTreeLoadResult> LoadLevelAsync(ClayTreeLoadRequest request, CancellationToken ct = default) =>
            Task.FromResult(new ClayTreeLoadResult([]));

        public virtual Task<ClayTreeLoadResult> LoadFilteredAsync(string whereClause, DynamicParameters dp, int max, CancellationToken ct = default)
        {
            LastSql = whereClause;
            LastParameters = dp;
            return Task.FromResult(Result("match"));
        }
    }

    private sealed class DeferredSource : RecordingSource
    {
        public List<TaskCompletionSource<ClayTreeLoadResult>> Requests { get; } = [];
        public TaskCompletionSource FirstRequest { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<ClayTreeLoadResult> LoadFilteredAsync(string whereClause, DynamicParameters dp, int max, CancellationToken ct = default)
        {
            if (Requests.Count > 0)
                return Task.FromResult(Result("new"));
            var request = new TaskCompletionSource<ClayTreeLoadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Requests.Add(request);
            FirstRequest.TrySetResult();
            return request.Task;
        }
    }
}
