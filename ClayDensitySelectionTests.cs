using Clayzor.Lib.Web.Controls.Themes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed class ClayDensitySelectionTests
{
    [Theory]
    [InlineData(null, ClayDensityPreference.Comfortable)]
    [InlineData("", ClayDensityPreference.Comfortable)]
    [InlineData("unknown", ClayDensityPreference.Comfortable)]
    [InlineData("compact", ClayDensityPreference.Compact)]
    [InlineData("extra-compact", ClayDensityPreference.ExtraCompact)]
    public void PreferenceFallback(string? stored, ClayDensityPreference expected) =>
        Assert.Equal(expected, ClayDensityCatalog.Parse(stored));

    [Fact]
    public void TwoModesRoundTrip()
    {
        Assert.Equal(3, ClayDensityCatalog.Available.Count);
        foreach (var preference in ClayDensityCatalog.Available)
            Assert.Equal(preference, ClayDensityCatalog.Parse(preference.Serialize()));
    }

    [Fact]
    public async Task MissingValueUsesConfiguredDefaultWithoutWritingIt()
    {
        var store = new PreferenceStore();
        using var state = new ClayDensityState(NullLogger<ClayDensityState>.Instance, store, ClayDensityPreference.Compact);

        await state.InitializeAsync();
        await state.SelectAsync(ClayDensityPreference.Compact);

        Assert.Equal(ClayDensityPreference.Compact, state.Preference);
        Assert.Equal(1, store.LoadCount);
        Assert.Empty(store.Writes);
    }

    [Fact]
    public async Task LatestChoiceWinsAndDuplicateSelectionDoesNotWrite()
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new PreferenceStore
        {
            OnSave = (value, _) => value == "comfortable" ? first.Task : Task.CompletedTask,
        };
        using var state = new ClayDensityState(
            NullLogger<ClayDensityState>.Instance, store, ClayDensityPreference.Compact);
        await state.InitializeAsync();

        var comfortable = state.SelectAsync(ClayDensityPreference.Comfortable);
        var compact = state.SelectAsync(ClayDensityPreference.Compact);

        Assert.Equal(ClayDensityPreference.Compact, state.Preference);
        Assert.Equal(["comfortable"], store.Writes);
        first.SetResult();
        await Task.WhenAll(comfortable, compact);
        await state.SelectAsync(ClayDensityPreference.Compact);
        Assert.Equal(["comfortable", "compact"], store.Writes);
    }

    /// <summary>Интерактивный circuit использует prerender-плотность без повторного SQL-чтения.</summary>
    [Fact]
    public async Task PersistedDensitySkipsStoreRead()
    {
        var store = new PreferenceStore();
        using var state = new ClayDensityState(NullLogger<ClayDensityState>.Instance, store, ClayDensityPreference.Comfortable);
        state.RestorePersisted("compact");

        await state.InitializeAsync();

        Assert.Equal(ClayDensityPreference.Compact, state.Preference);
        Assert.Equal(0, store.LoadCount);
    }

    [Fact]
    public void CompactGridButtonsUseSharedActionTokens()
    {
        var root = FindRoot();
        var css = File.ReadAllText(Path.Combine(root, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "css", "clay.css"));
        var start = css.LastIndexOf(":root:is([data-density=\"compact\"], [data-density=\"extra-compact\"]) {", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = css.IndexOf("\n}", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var compact = css[start..end];

        Assert.Contains(".clay-grid :is(.clay-grid-toolbar, .grouping-tray, .filter-tray, .mud-table-head) .mud-icon-button", compact);
        Assert.Contains("width: var(--clay-grid-action-size) !important;", compact);
        Assert.Contains("min-width: var(--clay-grid-action-size) !important;", compact);
        Assert.Contains("height: var(--clay-grid-action-size) !important;", compact);
        Assert.Contains("padding: var(--clay-grid-action-padding) !important;", compact);
        Assert.Contains(".clay-grid .clay-grid-paginator .mud-icon-button .mud-svg-icon", compact);
        Assert.Contains("font-size: var(--clay-grid-action-icon-size);", compact);
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Clayzor.sln")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Clayzor.sln");
    }

    private sealed class PreferenceStore : IClayDensityPreferenceStore
    {
        public int LoadCount { get; private set; }
        public List<string> Writes { get; } = [];
        public Func<string, CancellationToken, Task> OnSave { get; set; } = (_, _) => Task.CompletedTask;

        public Task<string?> LoadAsync(CancellationToken cancellationToken)
        {
            LoadCount++;
            return Task.FromResult<string?>(null);
        }

        public Task SaveAsync(string value, CancellationToken cancellationToken)
        {
            Writes.Add(value);
            return OnSave(value, cancellationToken);
        }
    }
}
