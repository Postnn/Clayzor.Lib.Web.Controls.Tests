using System.Data;
using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Themes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

[CollectionDefinition("PersonsBrowser04", DisableParallelization = true)]
public sealed class PersonsBrowser04Collection;

/// <summary>Проверяет серверную изоляцию до запуска браузерных сценариев Browser 04 R4.</summary>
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
        Assert.Equal(11, manifest.GetProperty("backgroundOperations").GetArrayLength());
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

    /// <summary>Подмена каждой обязательной привязки DI отклоняется до Open.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("DS_person")]
    [InlineData("DS_user")]
    [InlineData("DS_doc")]
    [InlineData("independent")]
    public async Task ForeignDiBindingFailsBeforeOpen(string? binding)
    {
        var isolation = new Browser04IsolationState();
        var connection = new CountingConnection();
        var expected = binding is null ? "persons-default" : binding == "independent" ? "persons-independent" :
            binding == "DS_person" ? "persons" : binding == "DS_user" ? "users" : "documents";
        void Configure(IServiceCollection services)
        {
            if (binding == "independent")
            {
                services.RemoveAll<Func<DbManager, DbManager>>();
                services.AddScoped<Func<DbManager, DbManager>>(_ => _ => new DbManager("Server=blocked-di-stub",
                    new FakeSqlErrorHandler(), () => connection));
                return;
            }
            var descriptor = services.Single(item => item.ServiceType == typeof(DbManager) &&
                (binding is null ? item.ServiceKey is null : item.ServiceKey?.Equals(binding) == true));
            services.Remove(descriptor);
            if (binding is null)
                services.AddScoped(_ => new DbManager("Server=blocked-di-stub", new FakeSqlErrorHandler(), () => connection));
            else
                services.AddKeyedScoped(binding, (_, _) => new DbManager("Server=blocked-di-stub",
                    new FakeSqlErrorHandler(), () => connection));
        }
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PersonsBrowser04TestHost.StartAsync(Configure, isolation));
        Assert.Contains(expected, error.Message);
        Assert.Equal(0, connection.OpenCount);
        var snapshot = JsonSerializer.SerializeToDocument(isolation.Snapshot()).RootElement;
        Assert.Equal(0, snapshot.GetProperty("connectionAttempts").GetInt32());
        Assert.False(snapshot.GetProperty("isolated").GetBoolean());
        Assert.NotEqual(0, snapshot.GetProperty("blockedTransports").GetArrayLength());
    }

    /// <summary>Внешний тайм-аут сохраняет серверный postflight даже без runner.</summary>
    [Fact]
    public async Task ExternalTimeoutCapturePreservesMeasuredPostflight()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-browser04-timeout", Guid.NewGuid().ToString("N"));
        var message = await PersonsBrowser04Tests.CapturePostflightAsync(host, output);
        var file = Path.Combine(output, "postflight-timeout.json");
        Assert.Contains("postflight-timeout.json", message);
        var evidence = JsonDocument.Parse(await File.ReadAllTextAsync(file)).RootElement;
        Assert.True(evidence.GetProperty("final").GetProperty("postflightCompleted").GetBoolean());
        Assert.Equal(0, evidence.GetProperty("final").GetProperty("backgroundOperationsPending").GetInt32());
    }

    /// <summary>Postflight ждёт не только выдачу ScriptEntry, но и фактическое завершение SQL-команды.</summary>
    [Fact]
    public async Task DelayedSqlCommandKeepsOperationPendingUntilReaderCompletes()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var isolation = new Browser04IsolationState();
        await using var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            new ScriptEntry { Rows = [], Started = started, Release = release }
        ]), false) { TrackOperation = () => isolation.TrackBackgroundOperation() };
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1";
        var pending = command.ExecuteReaderAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var inFlight = JsonSerializer.SerializeToDocument(isolation.CompletePostflight()).RootElement;
        Assert.Equal(1, inFlight.GetProperty("backgroundOperationsPending").GetInt32());
        Assert.False(inFlight.GetProperty("postflightCompleted").GetBoolean());
        release.SetResult();
        await pending;
        var completed = JsonSerializer.SerializeToDocument(isolation.Snapshot()).RootElement;
        Assert.Equal(0, completed.GetProperty("backgroundOperationsPending").GetInt32());
        Assert.True(completed.GetProperty("postflightCompleted").GetBoolean());
    }

    /// <summary>Postflight требует фактического завершения отслеженной серверной операции.</summary>
    [Fact]
    public void BackgroundOperationMustFinishBeforePostflightCompletes()
    {
        var isolation = new Browser04IsolationState();
        var operation = isolation.TrackBackgroundOperation();
        var pending = JsonSerializer.SerializeToDocument(isolation.Snapshot()).RootElement;
        Assert.Equal(1, pending.GetProperty("backgroundOperationsPending").GetInt32());
        Assert.False(JsonSerializer.SerializeToDocument(isolation.CompletePostflight()).RootElement.GetProperty("postflightCompleted").GetBoolean());
        operation.Dispose();
        operation.Dispose();
        var completed = JsonSerializer.SerializeToDocument(isolation.Snapshot()).RootElement;
        Assert.Equal(0, completed.GetProperty("backgroundOperationsPending").GetInt32());
        Assert.True(completed.GetProperty("postflightCompleted").GetBoolean());
    }

    /// <summary>Ошибка Kill не мешает внешней записи измерений после тайм-аута Node.</summary>
    [Fact]
    public async Task ExternalPostflightIsWrittenWhenKillThrowsOnNodeTimeout()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-browser04-timeout", Guid.NewGuid().ToString("N"));
        var runner = new RunnerStub { NeverExit = true, KillError = new InvalidOperationException("KILL_SENTINEL") };
        var error = await Assert.ThrowsAsync<TimeoutException>(() =>
            PersonsBrowser04Tests.RunRunnerProcessAsync(runner, "stub", TimeSpan.FromMilliseconds(30),
                TimeSpan.FromMilliseconds(30), () => PersonsBrowser04Tests.CapturePostflightAsync(host, output))
            .WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("KILL_SENTINEL", error.Message);
        var evidence = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "postflight-timeout.json"))).RootElement;
        Assert.False(evidence.GetProperty("seal").GetProperty("postflightCompleted").GetBoolean());
        Assert.True(evidence.GetProperty("final").GetProperty("postflightCompleted").GetBoolean());
    }

    /// <summary>Незакрытый pipe и зависший Node ограничены внешним бюджетом очистки.</summary>
    [Fact]
    public async Task ExternalPostflightIsWrittenWhenNodeAndStdoutNeverFinish()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-browser04-timeout", Guid.NewGuid().ToString("N"));
        var runner = new RunnerStub { NeverExit = true, Stdout = new TaskCompletionSource<string>().Task };
        await Assert.ThrowsAsync<TimeoutException>(() =>
            PersonsBrowser04Tests.RunRunnerProcessAsync(runner, "stub", TimeSpan.FromMilliseconds(30),
                TimeSpan.FromMilliseconds(30), () => PersonsBrowser04Tests.CapturePostflightAsync(host, output))
            .WaitAsync(TimeSpan.FromSeconds(5)));
        var evidence = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "postflight-timeout.json"))).RootElement;
        Assert.True(evidence.GetProperty("final").GetProperty("postflightCompleted").GetBoolean());
    }

    /// <summary>Ненулевой выход Node также вызывает независимый postflight.</summary>
    [Fact]
    public async Task ExternalPostflightIsWrittenOnNonZeroExit()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-browser04-timeout", Guid.NewGuid().ToString("N"));
        var runner = new RunnerStub { HasExited = true, ExitCode = 1 };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PersonsBrowser04Tests.RunRunnerProcessAsync(runner, "stub", TimeSpan.FromSeconds(1),
                TimeSpan.FromMilliseconds(30), () => PersonsBrowser04Tests.CapturePostflightAsync(host, output)));
        Assert.Contains("exit=1", error.Message);
        Assert.True(File.Exists(Path.Combine(output, "postflight-timeout.json")));
    }

    /// <summary>Успешный код Node с зависшим stdout также ограничен и сохраняет postflight.</summary>
    [Fact]
    public async Task ExternalPostflightIsWrittenOnZeroExitWithHungStdout()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-browser04-timeout", Guid.NewGuid().ToString("N"));
        var runner = new RunnerStub { HasExited = true, ExitCode = 0, Stdout = new TaskCompletionSource<string>().Task };
        var error = await Assert.ThrowsAsync<TimeoutException>(() =>
            PersonsBrowser04Tests.RunRunnerProcessAsync(runner, "stub", TimeSpan.FromSeconds(1),
                TimeSpan.FromMilliseconds(30), () => PersonsBrowser04Tests.CapturePostflightAsync(host, output))
            .WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, error.Message.Split("stdout:").Length - 1);
        Assert.True(File.Exists(Path.Combine(output, "postflight-timeout.json")));
    }

    /// <summary>Внешний сбой runner сохраняет runId, сценарий, стадию и первичную причину.</summary>
    [Fact]
    public async Task ExternalFailureCaptureContainsRunIdentityAndPrimaryError()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-browser04-timeout", Guid.NewGuid().ToString("N"));
        var runId = Guid.NewGuid();
        var runner = new RunnerStub { HasExited = true, ExitCode = 1 };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PersonsBrowser04Tests.RunRunnerProcessAsync(runner, "b0402-enter", TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(50),
                () => PersonsBrowser04Tests.CapturePostflightAsync(host, output),
                (error, stage) => PersonsBrowser04Tests.CapturePostflightAsync(host, output, runId.ToString(), "b0402-enter", stage, error.ToString())));
        var evidence = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "postflight-timeout.json"))).RootElement;
        Assert.Equal(runId.ToString(), evidence.GetProperty("runId").GetString());
        Assert.Equal("b0402-enter", evidence.GetProperty("scenario").GetString());
        Assert.Equal("exit-code", evidence.GetProperty("stage").GetString());
        Assert.Contains("exit=1", evidence.GetProperty("primaryError").GetString());
    }

    /// <summary>Синхронно зависший Kill ограничен и не мешает внешнему postflight.</summary>
    [Fact]
    public async Task BlockingKillIsBoundedAndPostflightIsWritten()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-browser04-timeout", Guid.NewGuid().ToString("N"));
        using var gate = new ManualResetEvent(false);
        var runner = new RunnerStub { NeverExit = true, KillGate = gate, Stdout = new TaskCompletionSource<string>().Task };
        try
        {
            await Assert.ThrowsAsync<TimeoutException>(() =>
                PersonsBrowser04Tests.RunRunnerProcessAsync(runner, "stub", TimeSpan.FromMilliseconds(30),
                    TimeSpan.FromMilliseconds(50), () => PersonsBrowser04Tests.CapturePostflightAsync(host, output))
                .WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(File.Exists(Path.Combine(output, "postflight-timeout.json")));
        }
        finally
        {
            gate.Set();
        }
    }

    /// <summary>Синхронно блокирующийся capture ограничен и не маскирует первичную ошибку.</summary>
    [Fact]
    public async Task BlockingCaptureDoesNotMaskPrimaryFailure()
    {
        using var gate = new ManualResetEvent(false);
        var runner = new RunnerStub { WaitError = new InvalidOperationException("PRIMARY_RUNNER_SENTINEL") };
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                PersonsBrowser04Tests.RunRunnerProcessAsync(runner, "stub", TimeSpan.FromSeconds(1),
                    TimeSpan.FromMilliseconds(50), () => { gate.WaitOne(); return Task.FromResult("captured"); })
                .WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("PRIMARY_RUNNER_SENTINEL", error.InnerException?.Message);
        }
        finally
        {
            gate.Set();
        }
    }

    /// <summary>Ошибки завершения и записи не заменяют первичную ошибку runner.</summary>
    [Fact]
    public async Task CleanupAndCaptureExceptionsDoNotMaskPrimaryRunnerFailure()
    {
        var runner = new RunnerStub
        {
            WaitError = new InvalidOperationException("PRIMARY_RUNNER_SENTINEL"),
            KillError = new InvalidOperationException("KILL_MASK_SENTINEL")
        };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PersonsBrowser04Tests.RunRunnerProcessAsync(runner, "stub", TimeSpan.FromSeconds(1),
                TimeSpan.FromMilliseconds(30), () => throw new InvalidOperationException("CAPTURE_MASK_SENTINEL")));
        Assert.Equal("PRIMARY_RUNNER_SENTINEL", error.InnerException?.Message);
        Assert.Contains("KILL_MASK_SENTINEL", error.Message);
        Assert.Contains("CAPTURE_MASK_SENTINEL", error.Message);
    }

    /// <summary>Повторный внешний capture не затирает первый снимок открытых соединений.</summary>
    [Fact]
    public async Task RepeatedExternalCapturePreservesFirstOpenConnectionsAtSeal()
    {
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        using var connection = host.Isolation.GuardConnection("users", new ScriptedConnection(new(), false));
        connection.Open();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-browser04-timeout", Guid.NewGuid().ToString("N"));
        await PersonsBrowser04Tests.CapturePostflightAsync(host, output);
        await PersonsBrowser04Tests.CapturePostflightAsync(host, output);
        var evidence = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "postflight-timeout.json"))).RootElement;
        Assert.Equal(1, evidence.GetProperty("seal").GetProperty("openConnectionsAtSeal").GetInt32());
        Assert.Equal(0, evidence.GetProperty("final").GetProperty("openConnections").GetInt32());
    }

    private sealed class RunnerStub : IBrowser04RunnerProcess
    {
        public bool HasExited { get; set; }
        public int ExitCode { get; set; }
        internal bool NeverExit { get; set; }
        internal Exception? WaitError { get; set; }
        internal Exception? KillError { get; set; }
        internal ManualResetEvent? KillGate { get; set; }
        internal Task<string> Stdout { get; set; } = Task.FromResult("");
        internal Task<string> Stderr { get; set; } = Task.FromResult("");
        public Task WaitForExitAsync(CancellationToken cancellationToken)
        {
            if (WaitError is not null) throw WaitError;
            return NeverExit ? Task.Delay(Timeout.Infinite, cancellationToken) : Task.CompletedTask;
        }
        public void Kill(bool entireProcessTree)
        {
            KillGate?.WaitOne();
            if (KillError is not null) throw KillError;
        }
        public Task<string> ReadStdoutToEndAsync() => Stdout;
        public Task<string> ReadStderrToEndAsync() => Stderr;
    }

    private sealed class CountingConnection : DbConnection
    {
        private ConnectionState _state;
        internal int OpenCount { get; private set; }
        public override string ConnectionString { get; set; } = "Server=blocked-di-stub";
        public override string Database => "blocked";
        public override string DataSource => "blocked-di-stub";
        public override string ServerVersion => "1.0";
        public override ConnectionState State => _state;
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() => _state = ConnectionState.Closed;
        public override void Open()
        {
            OpenCount++;
            _state = ConnectionState.Open;
        }
        public override Task OpenAsync(CancellationToken cancellationToken)
        {
            OpenCount++;
            _state = ConnectionState.Open;
            return Task.CompletedTask;
        }
        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
        protected override DbTransaction BeginDbTransaction(IsolationLevel il) => throw new NotSupportedException();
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
        var sealedSnapshot = JsonSerializer.SerializeToDocument(isolation.Snapshot()).RootElement;
        Assert.False(sealedSnapshot.GetProperty("postflightCompleted").GetBoolean());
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
