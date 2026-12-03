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
    public void PreferenceFallback(string? stored, ClayDensityPreference expected) =>
        Assert.Equal(expected, ClayDensityCatalog.Parse(stored));

    [Fact]
    public void TwoModesRoundTrip()
    {
        Assert.Equal(2, ClayDensityCatalog.Available.Count);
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
