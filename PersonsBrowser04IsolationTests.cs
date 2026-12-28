using System.Data;
using System.Net.Http.Json;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Themes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;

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
            var loaded = await PersonSettingsData.LoadAsync(users, 20);
            Assert.Equal(30, loaded.PageSize);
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
        Assert.True(manifest.GetProperty("requiredTransports").GetBoolean());
        Assert.Equal("Browser04GuardedConnection(ScriptedConnection)", manifest.GetProperty("transport").GetString());
        Assert.Equal("loopback-only", manifest.GetProperty("recipientPolicy").GetString());
        Assert.Equal("in-memory", manifest.GetProperty("serverSettings").GetString());
        Assert.Equal(10, manifest.GetProperty("backgroundOperations").GetArrayLength());
        Assert.Equal("Browser04GuardedConnection", Assert.Single(manifest.GetProperty("transportTypes").EnumerateArray()).GetString());
        Assert.Equal("ConsoleLoggerProvider", Assert.Single(manifest.GetProperty("loggingProviders").EnumerateArray()).GetString());
        Assert.Equal(2, manifest.GetProperty("connectionAttempts").GetInt32());
        Assert.Equal(0, manifest.GetProperty("openConnections").GetInt32());
        Assert.Equal(2, manifest.GetProperty("preferenceLoads").GetInt32());
        Assert.Equal(2, manifest.GetProperty("preferenceSaves").GetInt32());
        Assert.True(manifest.GetProperty("syntheticWrites").GetInt32() >= 1);
        Assert.True(manifest.GetProperty("connectionFactories").GetProperty("users").GetInt32() >= 1);
        Assert.True(manifest.GetProperty("connectionFactories").GetProperty("persons-independent").GetInt32() >= 1);
        Assert.True(manifest.GetProperty("guardedTransports").GetProperty("persons-independent").GetInt32() >= 1);
        Assert.Equal(0, manifest.GetProperty("unknownCommands").GetArrayLength());
        Assert.Equal(0, manifest.GetProperty("blockedTransports").GetArrayLength());
        Assert.False(manifest.TryGetProperty("realSqlConnections", out _));
        Assert.False(manifest.TryGetProperty("realRecipientCalls", out _));
    }

    /// <summary>Отсутствующая и чужая подмена отклоняется до первого Open.</summary>
    [Fact]
    public void MissingOrForeignTransportFailsBeforeAnyConnectionAttempt()
    {
        var isolation = new Browser04IsolationState();
        Assert.Throws<InvalidOperationException>(() => isolation.ConfirmRequiredTransports());
        Assert.Throws<InvalidOperationException>(() => isolation.GuardConnection("users", null));
        using (var foreign = new SqlConnection("Server=blocked"))
            Assert.Throws<InvalidOperationException>(() => isolation.GuardConnection("users", foreign));
        var snapshot = JsonSerializer.SerializeToDocument(isolation.Snapshot()).RootElement;
        Assert.Equal(2, snapshot.GetProperty("blockedTransports").GetArrayLength());
        Assert.Equal(0, snapshot.GetProperty("connectionAttempts").GetInt32());
        Assert.False(snapshot.GetProperty("isolated").GetBoolean());
    }

    /// <summary>Разрешённый транспорт измеряет Open/Close без заявления о реальных подключениях.</summary>
    [Fact]
    public void GuardMeasuresSyntheticConnectionLifecycle()
    {
        var isolation = new Browser04IsolationState();
        using var connection = isolation.GuardConnection("users", new ScriptedConnection(new(), false));
        connection.Open();
        Assert.Equal(ConnectionState.Open, connection.State);
        connection.Close();
        var snapshot = JsonSerializer.SerializeToDocument(isolation.Snapshot()).RootElement;
        Assert.Equal(1, snapshot.GetProperty("connectionAttempts").GetInt32());
        Assert.Equal(0, snapshot.GetProperty("openConnections").GetInt32());
        Assert.Equal(0, snapshot.GetProperty("blockedTransports").GetArrayLength());
    }

    /// <summary>Postflight закрывает фиктивные подключения и отклоняет позднюю работу.</summary>
    [Fact]
    public void PostflightClosesConnectionsAndRejectsLateCommands()
    {
        var isolation = new Browser04IsolationState();
        using var connection = isolation.GuardConnection("users", new ScriptedConnection(new(), false));
        connection.Open();
        isolation.SealPostflight();
        var snapshot = JsonSerializer.SerializeToDocument(isolation.CompletePostflight()).RootElement;
        Assert.True(snapshot.GetProperty("postflightCompleted").GetBoolean());
        Assert.Equal(1, snapshot.GetProperty("openConnectionsAtSeal").GetInt32());
        Assert.Equal(1, snapshot.GetProperty("forcedConnectionCloses").GetInt32());
        Assert.Equal(0, snapshot.GetProperty("openConnections").GetInt32());
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Throws<InvalidOperationException>(connection.Open);
        Assert.Throws<InvalidOperationException>(() => isolation.RecordCommand("users", connection.CreateCommand()));
        snapshot = JsonSerializer.SerializeToDocument(isolation.Snapshot()).RootElement;
        Assert.Equal(2, snapshot.GetProperty("blockedTransports").GetArrayLength());
    }
}
