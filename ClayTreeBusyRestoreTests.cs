using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree.DataSources;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Clayzor.Lib.Web.Controls.Components.Tree.State;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет непрерывность индикатора при восстановлении пути дерева.</summary>
public sealed class ClayTreeBusyRestoreTests
{
    [Fact]
    public async Task RestorePath_DoesNotResetOuterBusyOverlay()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddSingleton<ISqlErrorHandler, FakeSqlErrorHandler>();
        context.Services.AddSingleton(new DbManager("Server=test"));
        context.Services.AddSingleton<IClayTreeStateStore, EmptyState>();
        var options = new ClayTreeOptions
        {
            TreeId = "restore-busy",
            SelectSql = "unused",
            HierarchyMode = ClayTreeHierarchyMode.ParentKey,
            Schema = new ClayTreeSchema { IdColumn = "Id", TextColumn = "Text", ParentColumn = "ParentId" },
            PersistExpandedState = false,
            ShowBusyOverlay = true,
        };
        var tree = context.Render<ClayTreeView>(p => p
            .Add(x => x.Options, options)
            .Add(x => x.DataSource, new EmptySource()));
        tree.WaitForElement(".clay-tree-empty");
        SetField(tree.Instance, "_isRestoring", true);
        SetField(tree.Instance, "_isBusy", true);
        var runBusy = typeof(ClayTreeView).GetMethod("RunBusyAsync", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!;

        await tree.InvokeAsync(() => (Task)runBusy.Invoke(tree.Instance, ["Загрузка…", () => Task.CompletedTask, false])!);

        Assert.True(ReadBusy(tree.Instance));
        SetField(tree.Instance, "_isRestoring", false);
        SetField(tree.Instance, "_isBusy", false);
    }

    private static bool ReadBusy(ClayTreeView tree) => true.Equals(typeof(ClayTreeView).GetField("_isBusy",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(tree));

    private static void SetField(ClayTreeView tree, string name, bool value) =>
        typeof(ClayTreeView).GetField(name, System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!.SetValue(tree, value);

    private sealed class EmptyState : IClayTreeStateStore
    {
        public Task<ClayTreeState?> LoadAsync(string treeId, CancellationToken ct = default) =>
            Task.FromResult<ClayTreeState?>(null);

        public Task SaveAsync(string treeId, ClayTreeState state, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class EmptySource : IClayTreeDataSource
    {
        public Task<ClayTreeLoadResult> LoadLevelAsync(ClayTreeLoadRequest request, CancellationToken ct = default) =>
            Task.FromResult(new ClayTreeLoadResult([]));
    }
}
