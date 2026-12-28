using System.Net.Http.Json;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Themes;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests;

[CollectionDefinition("PersonsBrowser04", DisableParallelization = true)]
public sealed class PersonsBrowser04Collection;

/// <summary>Проверяет серверную изоляцию до запуска браузерных сценариев Browser 04 R2.</summary>
[Collection("PersonsBrowser04")]
public sealed class PersonsBrowser04IsolationTests
{
    /// <summary>Настройки записываются в фикстуру, а реальные получатели недостижимы.</summary>
    [Fact]
    public async Task HostUsesOnlySyntheticTransportsForSettingsAndBackgroundPaths()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        using (var scope = host.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredKeyedService<DbManager>("DS_user");
            var original = PersonEditorPreferences.Default with { PageSize = 30 };
            var current = original with { PageSize = 20 };
            var saved = await PersonSettingsData.SaveAsync(users, 20, original, current);
            Assert.True(saved.Success);
            Assert.Equal(["PersonPageSize"], saved.Saved);
            var theme = scope.ServiceProvider.GetRequiredService<IClayThemePreferenceStore>();
            await theme.SaveAsync("classic:dark", CancellationToken.None);
            Assert.Equal("classic:dark", await theme.LoadAsync(CancellationToken.None));
            var density = scope.ServiceProvider.GetRequiredService<IClayDensityPreferenceStore>();
            await density.SaveAsync("compact", CancellationToken.None);
            Assert.Equal("compact", await density.LoadAsync(CancellationToken.None));
            var independentFactory = scope.ServiceProvider.GetRequiredService<Func<DbManager, DbManager>>();
            using var independent = independentFactory(users);
            var types = await PersonContactData.ReadTypesAsync(independent, [], []);
            Assert.Empty(types);
        }

        using var http = new HttpClient { BaseAddress = new Uri(host.BaseAddress) };
        var manifest = await http.GetFromJsonAsync<JsonElement>($"/__browser04/isolation?token={host.Token}");
        Assert.True(manifest.GetProperty("isolated").GetBoolean());
        Assert.Equal("ScriptedConnection", manifest.GetProperty("transport").GetString());
        Assert.Equal(0, manifest.GetProperty("realRecipientCalls").GetInt32());
        Assert.Equal(0, manifest.GetProperty("realSqlConnections").GetInt32());
        Assert.Equal("in-memory", manifest.GetProperty("serverSettings").GetString());
        Assert.True(manifest.GetProperty("syntheticWrites").GetInt32() >= 1);
        Assert.True(manifest.GetProperty("connectionFactories").GetProperty("users").GetInt32() >= 1);
        Assert.True(manifest.GetProperty("connectionFactories").GetProperty("persons-independent").GetInt32() >= 1);
        Assert.Equal(0, manifest.GetProperty("unknownCommands").GetArrayLength());
    }
}
