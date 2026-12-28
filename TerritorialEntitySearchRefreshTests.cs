using System.Security.Claims;
using System.Text.Json;
using Clayzor.Lib.Web.Controls.Components.Select;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.TerritorialEntity;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Inventory.Components;
using Kesco.App.Web.Inventory.Components.Pages.TerritorialEntity;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет callback карточки на реальной форме поиска и дереве с подменённой БД.</summary>
public sealed class TerritorialEntitySearchRefreshTests
{
    /// <summary>В новом окне с общей ссылкой SQL подтверждает территорию в области до выбора грида.</summary>
    [Theory]
    [InlineData("phone", "КодТерритории", true)]
    [InlineData("children", "Parent", true)]
    [InlineData("phone", "КодТерритории", false)]
    public async Task SharedTerritoryLinkRestoresOnlyInScope(string mode, string column, bool inScope)
    {
        var script = new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Id", 4))), Script.Rows(),
            Script.Rows(Script.Row(("TerritoryUpdate", true))),
            inScope ? Script.Rows(Script.Row(("Id", 5))) : Script.Rows(),
        ]);
        if (inScope)
            script.Enqueue(Script.Rows(LookupRow("Проверенная область", 3)));
        script.Enqueue(Script.Rows(TreeRow("Корень")));
        if (inScope)
            script.Enqueue(Script.Rows(Script.Row(("Id", 5))));
        await using var context = CreateSearchContext(script, $"?rootids=5&sharedArea=5&sharedPane={mode}&sharedId=7");
        var form = context.Render<TerritorialEntitySearch>();

        if (inScope)
        {
            form.WaitForAssertion(() => Assert.Contains("Проверенная область", form.Find(".type-equipment-models h2").TextContent));
            var options = GridOptions(form);
            Assert.Equal(column, options.DynamicContext!.Column);
            Assert.Equal(5, options.DynamicContext.Value);
            Assert.Equal("5", options.SharedHostContext!["rootids"]);
            Assert.Equal(mode, options.SharedHostContext["sharedPane"]);
        }
        else
        {
            form.WaitForAssertion(() => Assert.Contains("Территория из общей ссылки недоступна", form.Markup));
            Assert.Empty(form.FindAll(".type-equipment-models h2"));
        }
        Assert.Empty(context.JSInterop.Invocations["sessionStorage.getItem"]);
    }

    /// <summary>Отметка потомка снимает отметку предка, в том числе не загруженного в текущем уровне.</summary>
    [Fact]
    public async Task CheckingDescendantReplacesOffscreenAncestor()
    {
        var (context, script, form, tree) = RenderSearch(
            returnQuery: $"&return=2&selectedids=5&requestId={Guid.NewGuid():N}&returnOrigin=http%3A%2F%2Flocalhost", initialChecked: true);
        await using var testContext = context;
        Assert.True(tree.Options.IsChecked!(tree.RootNodes.Single()));
        var child = new Clayzor.Lib.Web.Controls.Components.Tree.Models.ClayTreeNode { Id = "8", RawId = 8 };
        script.Enqueue(Script.Rows(
            Script.Row(("Id", 5), ("Left", 1), ("Right", 8)),
            Script.Row(("Id", 8), ("Left", 2), ("Right", 3))));

        await form.InvokeAsync(() => tree.Options.ToggleCheckedAsync!(child));

        Assert.False(tree.Options.IsChecked!(tree.RootNodes.Single()));
        Assert.True(tree.Options.IsChecked(child));

        var sibling = new Clayzor.Lib.Web.Controls.Components.Tree.Models.ClayTreeNode { Id = "9", RawId = 9 };
        script.Enqueue(Script.Rows(
            Script.Row(("Id", 8), ("Left", 2), ("Right", 3)),
            Script.Row(("Id", 9), ("Left", 4), ("Right", 5))));
        await form.InvokeAsync(() => tree.Options.ToggleCheckedAsync!(sibling));
        Assert.True(tree.Options.IsChecked(child));
        Assert.True(tree.Options.IsChecked(sibling));

        script.Enqueue(Script.Rows(
            Script.Row(("Id", 5), ("Left", 1), ("Right", 8)),
            Script.Row(("Id", 8), ("Left", 2), ("Right", 3)),
            Script.Row(("Id", 9), ("Left", 4), ("Right", 5))));
        await form.InvokeAsync(() => tree.Options.ToggleCheckedAsync!(tree.RootNodes.Single()));
        Assert.True(tree.Options.IsChecked(tree.RootNodes.Single()));
        Assert.False(tree.Options.IsChecked(child));
        Assert.False(tree.Options.IsChecked(sibling));
        Assert.Empty(script);
    }

    /// <summary>Отмена снимает отметки и закрывает окно, но не передаёт пустой результат.</summary>
    [Fact]
    public async Task CancelMultipleDoesNotSubmitEmptySelection()
    {
        var (context, script, form, tree) = RenderSearch(
            returnQuery: $"&return=2&selectedids=5&requestId={Guid.NewGuid():N}&returnOrigin=http%3A%2F%2Flocalhost", initialChecked: true);
        await using var testContext = context;
        var button = form.FindAll("button").Single(item => item.TextContent.Trim() == "Отмена");
        await button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.False(tree.Options.IsChecked!(tree.RootNodes.Single()));
        Assert.Single(context.JSInterop.Invocations["sessionStorage.removeItem"]);
        Assert.Single(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
        Assert.Empty(context.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.Empty(script);
    }

    /// <summary>Обе формы возврата должны сохранить конфликтующий выбор до решения пользователя.</summary>
    [Theory]
    [InlineData("ids")]
    [InlineData("items")]
    public async Task PreventNestedReturn(string format)
    {
        var (context, script, form, tree) = RenderSearch(
            returnQuery: $"&return=2&selectedids=5,8&returnFormat={format}&requestId={Guid.NewGuid():N}&returnOrigin=http%3A%2F%2Flocalhost", initialChecked: true);
        await using var testContext = context;
        script.Enqueue(Script.Rows(TreeRow("Область"), Script.Row(("Id", 8), ("Text","Ветвь"), ("Type",3), ("Left",2), ("Right",3), ("ParentId",5), ("HasChildren",false))));
        await form.FindAll("button").Single(item => item.TextContent.Trim()=="OK").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Empty(context.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.True(tree.Options.IsChecked!(tree.RootNodes.Single()));
        Assert.Contains("предка или потомка", string.Join(" ",form.FindAll(".mud-alert").Select(x=>x.TextContent)));
        Assert.Empty(script);
    }

    /// <summary>Отклонённый callback не считается успехом и не закрывает окно.</summary>
    [Fact]
    public async Task FailedReturnShowsErrorAndKeepsSelection()
    {
        var (context, script, form, tree) = RenderSearch(
            returnQuery: $"&return=2&selectedids=5&requestId={Guid.NewGuid():N}&returnOrigin=http%3A%2F%2Flocalhost", initialChecked: true);
        await using var testContext = context;
        script.Enqueue(Script.Rows(TreeRow("Область")));
        context.JSInterop.Setup<bool>("claySelectAdvancedSearch.returnValue", _ => true).SetResult(false);
        var button = form.FindAll("button").Single(item => item.TextContent.Trim() == "OK");
        await button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var error = form.FindComponents<MudAlert>().Single(alert => alert.Markup.Contains("Не удалось вернуть выбор"));
        Assert.Equal(Severity.Error, error.Instance.Severity);
        Assert.True(tree.Options.IsChecked!(tree.RootNodes.Single()));
        Assert.Empty(context.JSInterop.Invocations["clayModelEquipmentForm.close"]);
    }

    /// <summary>Отказ первоначального чтения отличается от пустого дерева и допускает повторить загрузку.</summary>
    [Fact]
    public async Task InitialReadFailureShowsErrorAndCanBeRetried()
    {
        var script = new Queue<ScriptEntry>([Script.Error(new InvalidOperationException())]);
        await using var context = CreateSearchContext(script, "?root=5");
        var form = context.Render<TerritorialEntitySearch>();
        form.WaitForAssertion(() =>
        {
            var error = form.FindComponents<MudAlert>().Single(alert => alert.Markup.Contains("Не удалось загрузить дерево"));
            Assert.Equal(Severity.Error, error.Instance.Severity);
        });
        Assert.Empty(form.FindComponents<ClayTreeView>());
        script.Enqueue(Script.Rows(Script.Row(("Id", 4))));
        script.Enqueue(Script.Rows());
        script.Enqueue(Script.Rows(Script.Row(("TerritoryUpdate", true))));
        script.Enqueue(Script.Rows(TreeRow("Территория")));
        await form.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить загрузку")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        form.WaitForAssertion(() => Assert.Single(form.FindComponent<ClayTreeView>().Instance.RootNodes));
        Assert.DoesNotContain("Не удалось загрузить дерево", form.Markup);
        Assert.Empty(script);
    }

    /// <summary>Замена всего родителя за диалогом не оставляет старым соседям право на запись.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReorderConfirmsOnlyCurrentLevel(bool replace)
    {
        var (context, script, form, tree) = RenderSearch(unrestricted: true);
        await using var testContext = context;
        context.Render<MudDialogProvider>();
        var next = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += dialog =>
        {
            next.TrySetResult(dialog);
            return Task.CompletedTask;
        };
        var root = tree.RootNodes.Single();
        var children = root.Children;
        children.Clear();
        for (int id=1; id<=3; id++)
            children.Add(new(){Id=id.ToString(),RawId=id,Parent=root,Left=id*2,Right=id*2+1});
        root.LoadedAllChildren=true;
        var calls = 0;
        tree.Options.ReorderRelativeAsync = (source,target,anchor,after) =>
        {
            calls++;
            Assert.Equal("3",source.Id);
            Assert.Equal("2",target.Id);
            Assert.Same(target,anchor);
            Assert.False(after);
            return Task.FromResult(false);
        };
        var method = typeof(ClayTreeView).GetMethod("DoReorderAsync",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        var drop = form.InvokeAsync(() => (Task)method.Invoke(tree,[children[2],children[1],"before"])!);
        var confirm = await next.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (replace)
        {
            script.Enqueue(Script.Rows(TreeRow("Новое поколение")));
            await form.InvokeAsync(tree.LoadRootsAsync);
            Assert.NotSame(root,tree.RootNodes.Single());
        }
        await form.InvokeAsync(() => confirm.Close(DialogResult.Ok(true)));
        await drop.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(replace ? 0 : 1,calls);
    }

    /// <summary>Отмена подтверждения переноса оставляет оба узла на месте и не запускает запись.</summary>
    [Fact]
    public async Task CancelledTreeDropDoesNotStartWriteOrRefresh()
    {
        var (context, script, form, tree) = RenderSearch(unrestricted: true);
        await using var testContext = context;
        context.Render<MudDialogProvider>();
        var next = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += dialog =>
        {
            next.TrySetResult(dialog);
            return Task.CompletedTask;
        };
        var source = tree.RootNodes.Single();
        var target = new Clayzor.Lib.Web.Controls.Components.Tree.Models.ClayTreeNode
        {
            Id = "9", RawId = 9, Text = "Цель", Left = 10, Right = 11,
        };
        var drop = form.InvokeAsync(async () =>
        {
            tree.OnDragStart(source);
            await tree.OnDropAsync(target);
        });
        var confirm = await next.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await form.InvokeAsync(() => confirm.Close(DialogResult.Cancel()));
        await drop.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(source, tree.RootNodes.Single());
        Assert.False(tree.IsDragging);
        Assert.Empty(script);
        Assert.Empty(context.JSInterop.Invocations["sessionStorage.removeItem"]);
    }

    /// <summary>Запоздалый результат старого узла не заменяет выбранный во время обновления список.</summary>
    [Fact]
    public async Task LateRefreshCannotReplaceNewlySelectedTerritory()
    {
        var (context, script, form, tree) = RenderSearch();
        await using var testContext = context;
        await form.InvokeAsync(() => tree.HandleNodeClick(tree.RootNodes.Single()));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Enqueue(Script.Rows(Script.Row(("Id", 5))));
        script.Enqueue(new ScriptEntry
        {
            Rows = [LookupRow("Устаревший ответ", 3)],
            Started = started,
            Release = release,
        });
        script.Enqueue(Script.Rows(TreeRow("Корень"), TreeRow("Новая территория", id: 8)));
        script.Enqueue(Script.Rows(Script.Row(("Id", 8))));
        var refresh = form.InvokeAsync(form.Instance.RefreshFromChildAsync);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            var next = new Clayzor.Lib.Web.Controls.Components.Tree.Models.ClayTreeNode
            {
                Id = "8", RawId = 8, Text = "Новая территория",
            };
            await form.InvokeAsync(() => tree.HandleNodeClick(next));
            Assert.Equal(8, GridOptions(form).DynamicContext!.Value);
        }
        finally
        {
            release.TrySetResult();
            await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(8, GridOptions(form).DynamicContext!.Value);
        Assert.DoesNotContain("Устаревший ответ", form.Markup);
        Assert.Contains("Новая территория", form.Find(".type-equipment-models h2").TextContent);
    }

    /// <summary>Смена сотрудника до переноса запрещает запись и визуально является ошибкой.</summary>
    [Fact]
    public async Task MoveWithChangedEmployeeShowsErrorBeforeWrite()
    {
        var (context, script, form, tree) = RenderSearch(unrestricted: true);
        await using var testContext = context;
        Assert.True(tree.Options.EnableDragDrop);
        script.Enqueue(Script.Rows(Script.Row(("Id", 7))));

        var moved = await form.InvokeAsync(() => tree.Options.ReparentNodeAsync!(tree.RootNodes.Single(), null));

        Assert.False(moved);
        var error = form.FindComponents<MudAlert>().Single(alert => alert.Markup.Contains("Сотрудник для переноса не подтверждён"));
        Assert.Equal(Severity.Error, error.Instance.Severity);
        Assert.Empty(script);
    }

    [Fact]
    public async Task FilterActionIsFirstInSharedToolbarAndInternalToolbarDisabled()
    {
        var (context, _, form, tree) = RenderSearch();
        await using var testContext = context;

        var actions = form.Find(".territorial-search-tree-actions").InnerHtml;
        var filterIndex = actions.IndexOf("aria-label=\"Фильтр\"", StringComparison.Ordinal);
        var addIndex = actions.IndexOf("aria-label=\"Новая территория\"", StringComparison.Ordinal);
        var refreshIndex = actions.IndexOf("aria-label=\"Обновить дерево\"", StringComparison.Ordinal);

        Assert.True(filterIndex >= 0);
        Assert.True(addIndex < 0 || filterIndex < addIndex);
        Assert.True(refreshIndex < 0 || filterIndex < refreshIndex);
        Assert.False(tree.Options.ShowFilterToolbar);
        Assert.Empty(form.FindAll(".clay-tree-toolbar"));
    }

    [Fact]
    public async Task ChildSaveRefreshesLiveMetadataGridWithoutChangingParentFilter()
    {
        var (context, script, form, tree) = RenderSearch();
        await using var testContext = context;
        await form.InvokeAsync(() => tree.HandleNodeClick(tree.RootNodes.Single()));
        var originalGrid = GridOptions(form);
        script.Enqueue(Script.Rows(Script.Row(("Id", 5))));
        script.Enqueue(Script.Rows(LookupRow("Переименованная область", 3)));
        script.Enqueue(Script.Rows(TreeRow("Переименованная область")));
        script.Enqueue(Script.Rows(Script.Row(("Id", 5))));

        await form.InvokeAsync(form.Instance.RefreshFromChildAsync);

        Assert.Contains("Переименованная область", form.Find(".type-equipment-models h2").TextContent);
        Assert.Same(originalGrid, GridOptions(form));
        Assert.Equal("Переименованная область", tree.RootNodes.Single().Text);
        Assert.Equal(["5"], ((IClayTreeView)tree).SelectedIds.ToArray());
        Assert.Empty(script);
    }

    [Fact]
    public async Task ChildRenameReloadsTheExpandedLevelAndTheUnchangedMetadataContext()
    {
        var (context, script, form, tree) = RenderSearch(hasChildren: true);
        await using var testContext = context;
        script.Enqueue(Script.Rows(TreeRow("Район", id: 8, parentId: 5)));
        await form.InvokeAsync(() => ((IClayTreeView)tree).ExpandAsync("5"));
        await form.InvokeAsync(() => tree.HandleNodeClick(tree.RootNodes.Single()));
        var originalGrid = GridOptions(form);
        script.Enqueue(Script.Rows(Script.Row(("Id", 5))));
        script.Enqueue(Script.Rows(LookupRow("Область", 3)));
        script.Enqueue(Script.Rows(TreeRow("Область", hasChildren: true)));
        script.Enqueue(Script.Rows(Script.Row(("Id", 5))));
        script.Enqueue(Script.Rows(TreeRow("Переименованный район", id: 8, parentId: 5)));

        await form.InvokeAsync(form.Instance.RefreshFromChildAsync);

        Assert.Equal("Переименованный район", tree.RootNodes.Single().Children.Single().Text);
        Assert.Contains("5", tree.ExpandedIds);
        Assert.Equal(["5"], ((IClayTreeView)tree).SelectedIds.ToArray());
        Assert.Same(originalGrid, GridOptions(form));
        Assert.Empty(script);
    }

    [Fact]
    public async Task RefreshUsesPhoneCodesWhenTheActiveTerritoryBecomesACity()
    {
        var (context, script, form, tree) = RenderSearch();
        await using var testContext = context;
        await form.InvokeAsync(() => tree.HandleNodeClick(tree.RootNodes.Single()));
        script.Enqueue(Script.Rows(Script.Row(("Id", 5))));
        script.Enqueue(Script.Rows(LookupRow("Город", 4)));
        script.Enqueue(Script.Rows(TreeRow("Город", type: 4)));
        script.Enqueue(Script.Rows(Script.Row(("Id", 5))));

        await form.InvokeAsync(form.Instance.RefreshFromChildAsync);

        Assert.Equal("Телефонные коды в Город", form.Find(".type-equipment-models h2").TextContent.Trim());
        var options = GridOptions(form);
        Assert.Equal(9993, options.DynamicGridId);
        Assert.Equal("КодТерритории", options.DynamicContext!.Column);
        Assert.Equal(5, options.DynamicContext.Value);
        Assert.Empty(script);
    }

    [Fact]
    public async Task RefreshClosesThePaneWhenTheActiveTerritoryLeavesTheRootScope()
    {
        var (context, script, form, tree) = RenderSearch();
        await using var testContext = context;
        await form.InvokeAsync(() => tree.HandleNodeClick(tree.RootNodes.Single()));
        script.Enqueue(Script.Rows());
        script.Enqueue(Script.Rows());

        await form.InvokeAsync(form.Instance.RefreshFromChildAsync);

        Assert.Empty(form.FindAll(".type-equipment-models"));
        Assert.Empty(tree.RootNodes);
        Assert.Empty(script);
    }

    [Fact]
    public async Task SelectionUsesDynamicContextWithoutIframeOrForcedUrlFilter()
    {
        var (context, script, form, tree) = RenderSearch();
        await using var testContext = context;

        await form.InvokeAsync(() => tree.HandleNodeClick(tree.RootNodes.Single()));

        var options = GridOptions(form);
        Assert.Empty(form.FindAll("iframe"));
        Assert.True(options.Dynamic);
        Assert.Equal(1030, options.DynamicGridId);
        Assert.Equal("Parent", options.DynamicContext!.Column);
        Assert.Equal(5, options.DynamicContext.Value);
        Assert.Equal("parent", options.DynamicContext.CreateParameter);
        Assert.False(options.RegisterChildRefresh);
        Assert.Empty(script);
    }

    /// <summary>Фактический поиск возвращает single, multiple и явно подтверждённый пустой набор.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SearchSendsExactSelectionToAcknowledgedOpener(bool multiple, bool initialChecked)
    {
        await using var opener = new BunitContext();
        opener.JSInterop.Mode = JSRuntimeMode.Loose;
        await using var service = new ClaySelectAdvancedSearchService(opener.JSInterop.JSRuntime);
        int[]? accepted = null;
        Task<ClaySelectReturnDecision> Accept(int[] ids)
        {
            accepted = ids;
            return Task.FromResult(ClaySelectReturnDecision.Accepted);
        }

        const string url = "http://localhost/TerritorialEntity/TerritorialEntity_search";
        var selection = multiple
            ? service.OpenAcknowledgedMultipleIdsAsync(url, (ids, _) => Accept(ids))
            : service.OpenAcknowledgedAsync<TerritorialEntityLookup, int?>(url, (result, _) => Accept([result.Value!.Value]));
        var open = Assert.Single(opener.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var requestId = Assert.IsType<string>(open.Arguments[1]);
        var query = $"&return={(multiple ? 2 : 1)}&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost" +
            (initialChecked ? "&selectedids=5" : "");
        var (context, script, form, tree) = RenderSearch(returnQuery: query, initialChecked: initialChecked);
        await using var sender = context;
        const string method = "claySelectAdvancedSearch.returnValue";
        var returned = sender.JSInterop.Setup<bool>(method, _ => true);
        if (!multiple || initialChecked)
            script.Enqueue(Script.Rows(TreeRow("Область")));
        var submit = multiple
            ? form.FindAll("button").Single(button => button.TextContent.Trim() == "OK")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs())
            : form.InvokeAsync(() => tree.Options.CustomMenuItems.Single().OnExecute(tree.RootNodes.Single()));

        try
        {
            form.WaitForAssertion(() => Assert.Single(sender.JSInterop.Invocations[method]));
            var invocation = Assert.Single(sender.JSInterop.Invocations[method]);
            Assert.Equal(requestId, invocation.Arguments[0]);
            var value = invocation.Arguments[1]!;
            Assert.Null(accepted);
            Assert.False(selection.IsCompleted);
            var decision = await service.ApplyAsync(requestId, 1, JsonSerializer.SerializeToElement(value, value.GetType()));
            Assert.Equal("Accepted", decision);
            Assert.True(await selection);
            Assert.Equal(multiple && !initialChecked ? [] : new[] { 5 }, accepted);
            Assert.Empty(script);
        }
        finally
        {
            returned.SetResult(accepted is not null);
            await submit;
            await service.CancelAsync(requestId);
        }
    }

    private static (BunitContext Context, Queue<ScriptEntry> Script, IRenderedComponent<TerritorialEntitySearch> Form, ClayTreeView Tree) RenderSearch(
        bool hasChildren = false, string? returnQuery = null, bool initialChecked = false, bool unrestricted = false)
    {
        var script = new Queue<ScriptEntry>();
        script.Enqueue(Script.Rows(Script.Row(("Id", 4))));
        script.Enqueue(Script.Rows());
        script.Enqueue(Script.Rows(Script.Row(("TerritoryUpdate", true))));
        if (initialChecked)
            script.Enqueue(returnQuery?.Contains("selectedids=5,8") == true
                ? Script.Rows(Script.Row(("Id", 5)), Script.Row(("Id", 8)))
                : Script.Rows(Script.Row(("Id", 5))));
        if (unrestricted)
            script.Enqueue(Script.Rows());
        script.Enqueue(Script.Rows(TreeRow("Область", hasChildren: hasChildren)));
        var context = CreateSearchContext(script, unrestricted ? "" : "?root=5" + returnQuery);
        var form = context.Render<TerritorialEntitySearch>();
        form.WaitForAssertion(() =>
        {
            var loadedTree = form.FindComponent<ClayTreeView>().Instance;
            Assert.True(loadedTree.RootNodes.Count == 1, form.Markup);
        });
        return (context, script, form, form.FindComponent<ClayTreeView>().Instance);
    }

    private static BunitContext CreateSearchContext(Queue<ScriptEntry> script, string query)
    {
        var connection = new ScriptedConnection(script, emulateEquipmentIdentity: false);
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var errorHandler = new FakeSqlErrorHandler();
        context.Services.AddSingleton<ISqlErrorHandler>(errorHandler);
        context.Services.AddScoped(_ => new DbManager("Server=fixture", errorHandler, () => connection));
        context.Services.AddSingleton<AuthenticationStateProvider, SearchAuthentication>();
        context.Services.AddScoped<ClayFormWindowService>();
        context.Services.AddScoped<ClayDraftService>();
        context.Services.AddMudServices();
        context.Services.AddClayTree(new ConfigurationBuilder().Build());
        context.ComponentFactories.AddStub<ClayInventoryMainMenu>();
        // Razor captures a typed @ref; a generic Stub<T> cannot stand in for it.
        context.ComponentFactories.Add(new MetadataGridFactory());
        context.Services.AddSingleton(new Clayzor.Lib.Web.Settings.ClayAppSettings());
        context.Services.AddSingleton<Clayzor.Lib.Web.Controls.ClayErrorService>();
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddOptions<Clayzor.Lib.Web.Controls.Components.Grid.Dynamic.ClayGridDynamicSettings>();
        context.Render<MudPopoverProvider>();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("/TerritorialEntity/TerritorialEntity_search" + query);
        return context;
    }

    private static ClayGridOptions GridOptions(IRenderedComponent<TerritorialEntitySearch> form) =>
        (ClayGridOptions)typeof(TerritorialEntitySearch)
            .GetField("_gridOptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(form.Instance)!;

    private static Dictionary<string, object?> TreeRow(string name, int type = 3, int id = 5, int? parentId = null,
        bool hasChildren = false) =>
        Script.Row(("Id", id), ("Text", name), ("Type", type), ("Left", 1), ("Right", 4),
            ("ParentId", parentId), ("HasChildren", hasChildren));

    private static Dictionary<string, object?> LookupRow(string name, int type) =>
        Script.Row(("Id", 5), ("Name", name), ("Type", type));

    private sealed class MetadataGridFactory : IComponentFactory
    {
        public bool CanCreate(Type type) => type == typeof(ClayGrid<IClayGridRow>);
        public IComponent Create(Type type) => new MetadataGrid();
    }

    private sealed class MetadataGrid : ClayGrid<IClayGridRow>
    {
        public override Task SetParametersAsync(ParameterView parameters)
        {
            parameters.SetParameterProperties(this);
            return Task.CompletedTask;
        }
    }

    private sealed class SearchAuthentication : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(
            new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "test"))));
    }
}
