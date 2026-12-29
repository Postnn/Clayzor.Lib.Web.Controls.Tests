using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Controls.Themes;
using Clayzor.Lib.Web.DBSelect.Employees;
using Clayzor.Lib.Web.DBSelect.Persons;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Локальный хост Browser 04 только с фиктивными получателями и хранилищами в памяти.</summary>
internal sealed class PersonsBrowser04TestHost : IAsyncDisposable
{
    private WebApplication? _app;

    private PersonsBrowser04TestHost(Browser04IsolationState isolation)
    {
        Isolation = isolation;
    }

    /// <summary>Настраиваемые состояния только этого экземпляра хоста.</summary>
    public Browser04FixtureState Fixture { get; } = new();

    /// <summary>Адрес собственного экземпляра на loopback.</summary>
    public string BaseAddress { get; private set; } = "";

    /// <summary>Случайный маркер обязательной проверки изоляции.</summary>
    public string Token { get; } = Guid.NewGuid().ToString("N");

    /// <summary>Счётчики и состояние серверной изоляции.</summary>
    public Browser04IsolationState Isolation { get; }

    /// <summary>Запускает хост на первом свободном порту разрешённого диапазона.</summary>
    public static async Task<PersonsBrowser04TestHost> StartAsync(
        Action<IServiceCollection>? configureServices = null, Browser04IsolationState? isolation = null)
    {
        isolation ??= new Browser04IsolationState();
        var host = new PersonsBrowser04TestHost(isolation);
        var root = FindRoot();
        var contentRoot = Path.Combine(root, "src", "Kesco.App.Web.Persons");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = contentRoot,
            EnvironmentName = "Development",
            ApplicationName = typeof(App).Assembly.FullName
        });
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.WebHost.UseStaticWebAssets();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DS_person"] = "Server=blocked-persons",
            ["ConnectionStrings:DS_user"] = "Server=blocked-users",
            ["ConnectionStrings:DS_doc"] = "Server=blocked-documents",
            ["ClayDraft:Enabled"] = "false",
            ["URI_user_form"] = "http://127.0.0.1/Users/user",
            ["URI_user_search"] = "http://127.0.0.1/Users/Search",
            ["URI_theme_search"] = "http://127.0.0.1/Themes/Search",
            ["URI_area_search"] = "http://127.0.0.1/Area.aspx",
            ["URI_styles"] = "", ["URI_wiki_help"] = "", ["URI_help_clayGrid"] = "",
            ["URI_person_form"] = "", ["URI_juridical_form"] = "", ["URI_natural_form"] = "",
            ["URI_requisites_form"] = "", ["URI_resource_form"] = "", ["URI_store_person"] = "",
            ["URI_bank_search"] = "", ["URI_Report"] = "", ["Clay:DevelopmentConnections"] = ""
        });
        var claySettings = new ClayAppSettings { ConnectionString = "Server=blocked-persons", ApplicationName = "Browser04" };
        builder.Services.AddSingleton(claySettings);
        DapperColumnMapper.Initialize();
        builder.Services.AddScoped<ClayErrorService>();
        builder.Services.AddScoped<ISqlErrorHandler>(sp => sp.GetRequiredService<ClayErrorService>());
        builder.Services.AddScoped(sp => host.CreateDatabase("persons-default", sp));
        builder.Services.AddKeyedScoped("DS_user", (sp, _) => host.CreateDatabase("users", sp));
        builder.Services.AddKeyedScoped("DS_person", (sp, _) => host.CreateDatabase("persons", sp));
        builder.Services.AddKeyedScoped("DS_doc", (sp, _) => host.CreateDatabase("documents", sp));
        builder.Services.AddTransient(sp => new PersonSelectDataSource(host.CreateDatabase("persons-lookup", sp)));
        builder.Services.AddKeyedScoped("project", (sp, _) =>
            new PersonFilterLookupDataSource(host.CreateDatabase("persons-project", sp), PersonFilterLookupKind.BusinessProject));
        builder.Services.AddKeyedScoped("country", (sp, _) =>
            new PersonFilterLookupDataSource(host.CreateDatabase("users-country", sp), PersonFilterLookupKind.Country));
        builder.Services.AddKeyedScoped("theme", (sp, _) =>
            new PersonFilterLookupDataSource(host.CreateDatabase("persons-theme", sp), PersonFilterLookupKind.Theme));
        builder.Services.AddKeyedScoped("incorporationForm", (sp, _) =>
            new PersonFilterLookupDataSource(host.CreateDatabase("persons-incorporation", sp), PersonFilterLookupKind.IncorporationForm));
        builder.Services.AddScoped(sp => new EmployeeSelectDataSource(host.CreateDatabase("users-employees", sp)));
        builder.Services.AddScoped<Func<DbManager, DbManager>>(sp => db => host.CreateDatabase("persons-independent", sp));
        builder.Services.AddClayEntityPresence();
        builder.Services.AddScoped<ClayDbReconnectService>();
        builder.Services.AddScoped<ClayFormWindowService>();
        builder.Services.AddScoped<ClaySelectAdvancedSearchService>();
        builder.Services.AddSingleton<ClayDialogRegistry>();
        builder.Services.AddScoped<PersonDialogCoordinator>();
        builder.Services.AddScoped<Clayzor.Lib.Entities.Persons.PersonEditorSession>();
        builder.Services.AddScoped<PersonSelectionSession>();
        builder.Services.AddScoped<PersonTypeSelectionSession>();
        builder.Services.AddScoped<PersonSaveOperationSession>();
        builder.Services.AddSingleton(builder.Configuration.BindClayDraftSettings());
        builder.Services.AddScoped<ClayDraftService>();
        builder.Services.AddAuthorization(options => options.FallbackPolicy = options.DefaultPolicy);
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddInventoryThemePreferences(
            _ => Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity("Browser04"))),
            _ => new ClayAppSettings { ConnectionString = "Server=blocked-theme" });
        builder.Services.RemoveAll<IClayThemePreferenceStore>();
        builder.Services.RemoveAll<IClayDensityPreferenceStore>();
        builder.Services.AddScoped(sp => new Browser04PreferenceStore(host.Fixture, host.Isolation));
        builder.Services.AddScoped<IClayThemePreferenceStore>(sp => sp.GetRequiredService<Browser04PreferenceStore>());
        builder.Services.AddScoped<IClayDensityPreferenceStore>(sp => sp.GetRequiredService<Browser04PreferenceStore>());
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddMudServices();
        builder.Services.AddMudExtensions(cfg => cfg.WithDefaultDialogOptions(options =>
        {
            options.DragMode = MudBlazor.Extensions.MudDialogDragMode.Simple;
            options.Animations = [];
            options.AnimateClose = false;
        }));
        builder.Services.AddHttpContextAccessor();
        configureServices?.Invoke(builder.Services);
        var port = FindPort();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = builder.Build();
        try
        {
        UseFixtureAssets(app, root);
        app.UseStaticFiles();
        app.UseClayStaticFiles();
        app.UseAntiforgery();
        app.Use(async (context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "DOMAIN\\browser04")], "Browser04"));
            await next();
        });
        app.UseAuthorization();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/__browser04"))
            {
                await next();
                return;
            }
            using var operation = host.Isolation.TrackBackgroundOperation();
            await next();
        });
        app.MapGet("/__browser04/isolation", (string token) => token == host.Token
            ? Results.Json(host.Isolation.Snapshot())
            : Results.StatusCode(StatusCodes.Status403Forbidden));
        app.MapGet("/__browser04/postflight", (string token) => token == host.Token
            ? Results.Json(host.Isolation.CompletePostflight())
            : Results.StatusCode(StatusCodes.Status403Forbidden));
        app.MapGet("/__browser04/drain", (string token) => token == host.Token
            ? Results.Json(host.Isolation.SealPostflight())
            : Results.StatusCode(StatusCodes.Status403Forbidden));
        app.MapGet("/__browser04/preferences", (string token, string? theme, string? density) =>
        {
            if (token != host.Token) return Results.StatusCode(StatusCodes.Status403Forbidden);
            host.Fixture.InitialTheme = theme;
            host.Fixture.InitialDensity = density;
            return Results.Ok();
        });
        app.MapGet("/favicon.ico", () => Results.NoContent());
        PersonDialogEndpoints.Map(app);
        PersonInfoEndpoints.Map(app);
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        host._app = app;
        using (var scope = app.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            services.GetRequiredService<DbManager>();
            services.GetRequiredKeyedService<DbManager>("DS_user");
            services.GetRequiredKeyedService<DbManager>("DS_person");
            services.GetRequiredKeyedService<DbManager>("DS_doc");
            services.GetRequiredService<PersonSelectDataSource>();
            services.GetRequiredKeyedService<PersonFilterLookupDataSource>("project");
            services.GetRequiredKeyedService<PersonFilterLookupDataSource>("country");
            services.GetRequiredKeyedService<PersonFilterLookupDataSource>("theme");
            services.GetRequiredKeyedService<PersonFilterLookupDataSource>("incorporationForm");
            services.GetRequiredService<EmployeeSelectDataSource>();
            var defaultManagers = services.GetServices<DbManager>().ToArray();
            if (defaultManagers.Length == 0) throw new InvalidOperationException("Browser04: обычный DbManager не зарегистрирован.");
            foreach (var manager in defaultManagers) isolation.ConfirmManagerBinding("default", manager, "persons-default");
            isolation.ConfirmManagerBinding("DS_user", services.GetRequiredKeyedService<DbManager>("DS_user"), "users");
            isolation.ConfirmManagerBinding("DS_person", services.GetRequiredKeyedService<DbManager>("DS_person"), "persons");
            isolation.ConfirmManagerBinding("DS_doc", services.GetRequiredKeyedService<DbManager>("DS_doc"), "documents");
            var independent = services.GetRequiredService<Func<DbManager, DbManager>>()(services.GetRequiredKeyedService<DbManager>("DS_person"));
            isolation.ConfirmManagerBinding("independent", independent, "persons-independent");
            if (defaultManagers.Any(manager => ReferenceEquals(manager, independent)))
                throw new InvalidOperationException("Browser04: независимый DbManager делит scoped-подключение.");
            if (services.GetRequiredService<IClayThemePreferenceStore>() is not Browser04PreferenceStore ||
                services.GetRequiredService<IClayDensityPreferenceStore>() is not Browser04PreferenceStore)
                throw new InvalidOperationException("Browser04: настройки не изолированы в памяти.");
        }
        isolation.ConfirmPreferenceStores();
        isolation.ConfirmRequiredTransports();
        isolation.ConfirmLogging(app.Services.GetServices<ILoggerProvider>().Select(provider => provider.GetType().Name));
        isolation.ConfirmRecipientPolicy(builder.Configuration.AsEnumerable()
            .Where(item => item.Key.StartsWith("URI_", StringComparison.Ordinal)).Select(item => item.Value));
        await app.StartAsync();
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
        host.BaseAddress = $"http://127.0.0.1:{port}";
        return host;
    }

    /// <summary>Создаёт область сервисов собственного хоста для изолированной проверки.</summary>
    public IServiceScope CreateScope() => _app is null
        ? throw new InvalidOperationException("Хост не запущен.")
        : _app.Services.CreateScope();

    /// <summary>Останавливает только собственный хост.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_app is null) return;
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }

    private DbManager CreateDatabase(string name, IServiceProvider scope)
    {
        Isolation.ConnectionFactories.AddOrUpdate(name, 1, (_, value) => value + 1);
        var connection = new ScriptedConnection(new(), false)
        {
            TrackOperation = () => Isolation.TrackBackgroundOperation(),
            Respond = command =>
            {
                Isolation.RecordCommand(name, command);
                try
                {
                    return Browser04SyntheticData.Respond(name, command, Fixture);
                }
                catch (InvalidOperationException)
                {
                    Isolation.UnknownCommands.Enqueue($"{name}: {command.CommandText}");
                    throw;
                }
            }
        };
        var guarded = Isolation.GuardConnection(name, connection);
        var manager = new DbManager($"Server={name}", scope.GetRequiredService<ISqlErrorHandler>(), () => guarded);
        Isolation.RegisterManagerBinding(name, manager);
        return manager;
    }

    private static void UseFixtureAssets(WebApplication app, string root)
    {
        var manifestPath = Path.Combine(AppContext.BaseDirectory, "Kesco.App.Web.Persons.staticwebassets.runtime.json");
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var roots = manifest.RootElement.GetProperty("ContentRoots").EnumerateArray()
            .Select(item => item.GetString()!).ToArray();
        string FromManifest(string suffix) => roots.Single(path =>
            path.Replace('\\', '/').Contains(suffix, StringComparison.OrdinalIgnoreCase));
        UseFiles("/_framework", FromManifest("/_framework/"));
        UseFiles("/_content/MudBlazor", FromManifest("/mudblazor/"));
        UseFiles("/_content/MudBlazor.Extensions", FromManifest("/mudblazor.extensions/"));
        UseFiles("/_content/Clayzor", Path.Combine(root, "src", "Clayzor.Lib.Web.Controls", "wwwroot"));

        void UseFiles(string requestPath, string physicalPath)
        {
            var provider = new PhysicalFileProvider(physicalPath);
            app.Lifetime.ApplicationStopped.Register(provider.Dispose);
            app.UseStaticFiles(new StaticFileOptions { FileProvider = provider, RequestPath = requestPath });
        }
    }

    private static int FindPort()
    {
        for (var port = 15240; port <= 15249; port++)
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                listener.Stop();
                return port;
            }
            catch (SocketException) { }
        }
        throw new InvalidOperationException("Свободных портов 15240–15249 нет.");
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Clayzor.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Clayzor.sln");
    }
}

/// <summary>Серверные доказательства изоляции Browser 04.</summary>
internal sealed class Browser04IsolationState
{
    private static readonly HashSet<string> AllowedTransports = new(StringComparer.Ordinal)
    {
        "persons", "users", "documents", "persons-lookup", "persons-project", "users-country",
        "persons-theme", "persons-incorporation", "users-employees", "persons-independent", "persons-default"
    };
    private readonly ConcurrentDictionary<DbManager, string> _managerBindings = new();
    private int _syntheticWrites;
    private int _connectionAttempts;
    private int _openConnections;
    private int _preferenceLoads;
    private int _preferenceSaves;
    private int _openConnectionsAtSeal;
    private int _forcedConnectionCloses;
    private bool _preferencesConfirmed;
    private bool _requiredTransportsConfirmed;
    private bool _recipientPolicyConfirmed;
    private bool _sealed;
    private bool _postflightCompleted;
    private int _backgroundOperationsPending;
    private readonly ConcurrentDictionary<Browser04GuardedConnection, byte> _connections = new();
    private IReadOnlyList<string> _loggingProviders = [];

    /// <summary>Фабрики подключений по назначению.</summary>
    public ConcurrentDictionary<string, int> ConnectionFactories { get; } = new();

    /// <summary>Фактически созданные guarded-обёртки по назначению.</summary>
    public ConcurrentDictionary<string, int> GuardedTransports { get; } = new();

    /// <summary>Команды по назначению.</summary>
    public ConcurrentDictionary<string, int> Commands { get; } = new();

    /// <summary>Нераспознанные команды фикстуры.</summary>
    public ConcurrentQueue<string> UnknownCommands { get; } = new();

    /// <summary>Отклонённые транспорты или получатели.</summary>
    public ConcurrentQueue<string> BlockedTransports { get; } = new();

    /// <summary>Число команд записи, принятых только фиктурой.</summary>
    public int SyntheticWrites => _syntheticWrites;

    /// <summary>Допускает только известный ScriptedConnection и отклоняет подмену до Open.</summary>
    public DbConnection GuardConnection(string name, DbConnection? connection)
    {
        if (AllowedTransports.Contains(name) && connection is ScriptedConnection)
        {
            GuardedTransports.AddOrUpdate(name, 1, (_, value) => value + 1);
            return new Browser04GuardedConnection(name, (ScriptedConnection)connection, this);
        }
        var description = $"{name}: {(connection?.GetType().FullName ?? "null")}";
        BlockedTransports.Enqueue(description);
        throw new InvalidOperationException($"Browser04: запрещённый или отсутствующий транспорт {description}.");
    }

    /// <summary>Подтверждает изоляцию настроек фактическим типом хранилища.</summary>
    public void ConfirmPreferenceStores() => _preferencesConfirmed = true;

    /// <summary>Регистрирует фактическую привязку менеджера к транспорту.</summary>
    public void RegisterManagerBinding(string name, DbManager manager) => _managerBindings[manager] = name;

    /// <summary>Требует точное совпадение привязки DI и транспорта до Open.</summary>
    public void ConfirmManagerBinding(string binding, DbManager manager, string expectedTransport)
    {
        if (_managerBindings.TryGetValue(manager, out var actual) && actual == expectedTransport) return;
        BlockedTransports.Enqueue($"{binding}: ожидался {expectedTransport}");
        throw new InvalidOperationException($"Browser04: неверная привязка {binding}, ожидался {expectedTransport}.");
    }

    /// <summary>Подтверждает создание всех обязательных именованных фабрик.</summary>
    public void ConfirmRequiredTransports()
    {
        var missing = AllowedTransports.Except(GuardedTransports.Keys, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0) throw new InvalidOperationException($"Browser04: не подтверждены транспорты {string.Join(", ", missing)}.");
        _requiredTransportsConfirmed = true;
    }

    /// <summary>Подтверждает фактические провайдеры логирования.</summary>
    public void ConfirmLogging(IEnumerable<string> providers)
    {
        _loggingProviders = providers.OrderBy(item => item, StringComparer.Ordinal).ToArray();
        if (_loggingProviders is not ["ConsoleLoggerProvider"])
            throw new InvalidOperationException($"Browser04: недопустимое логирование {string.Join(", ", _loggingProviders)}.");
    }

    /// <summary>Разрешает только пустые и loopback-адреса внешних форм.</summary>
    public void ConfirmRecipientPolicy(IEnumerable<string?> addresses)
    {
        foreach (var address in addresses)
        {
            if (string.IsNullOrWhiteSpace(address)) continue;
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri) &&
                (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 && IPAddress.IsLoopback(IPAddress.Parse(uri.Host)) ||
                 uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))) continue;
            BlockedTransports.Enqueue($"recipient: {uri?.Host ?? address}");
            throw new InvalidOperationException($"Browser04: внешний получатель не разрешён: {uri?.Host ?? address}");
        }
        _recipientPolicyConfirmed = true;
    }

    /// <summary>Фиксирует фиктивную команду; реальный транспорт отсутствует по построению.</summary>
    public void RecordCommand(string name, DbCommand command)
    {
        if (_sealed)
        {
            BlockedTransports.Enqueue($"{name}: поздняя команда после postflight");
            throw new InvalidOperationException("Browser04: команда после завершения сценария.");
        }
        Commands.AddOrUpdate(name, 1, (_, value) => value + 1);
        var sql = command.CommandText.TrimStart();
        if (sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) ||
            sql.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) ||
            sql.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase) ||
            sql.StartsWith("MERGE", StringComparison.OrdinalIgnoreCase) ||
            sql.Contains("InsUpd", StringComparison.OrdinalIgnoreCase))
            Interlocked.Increment(ref _syntheticWrites);
    }

    internal void RecordConnectionAttempt()
    {
        if (_sealed)
        {
            BlockedTransports.Enqueue("открытие после postflight");
            throw new InvalidOperationException("Browser04: подключение после завершения сценария.");
        }
        Interlocked.Increment(ref _connectionAttempts);
    }
    internal void RecordConnectionOpened() => Interlocked.Increment(ref _openConnections);
    internal void RecordConnectionClosed() => Interlocked.Decrement(ref _openConnections);
    internal void RecordPreferenceLoad() => Interlocked.Increment(ref _preferenceLoads);
    internal void RecordPreferenceSave() => Interlocked.Increment(ref _preferenceSaves);
    internal void TrackConnection(Browser04GuardedConnection connection) => _connections.TryAdd(connection, 0);
    internal void UntrackConnection(Browser04GuardedConnection connection) => _connections.TryRemove(connection, out _);

    /// <summary>Отслеживает незавершённую серверную операцию до её фактического окончания.</summary>
    public IDisposable TrackBackgroundOperation()
    {
        Interlocked.Increment(ref _backgroundOperationsPending);
        return new BackgroundOperation(this);
    }

    /// <summary>Пломбирует сценарий без закрытия и сохраняет исходное число подключений.</summary>
    public object SealPostflight()
    {
        if (!_sealed) _openConnectionsAtSeal = _openConnections;
        _sealed = true;
        return Snapshot();
    }

    /// <summary>Закрывает синтетические подключения после Chrome и отклоняет любые поздние команды.</summary>
    public object CompletePostflight()
    {
        _sealed = true;
        _forcedConnectionCloses += _openConnections;
        foreach (var connection in _connections.Keys) connection.Close();
        _postflightCompleted = true;
        return Snapshot();
    }

    /// <summary>Снимок для обязательного preflight и проверки после сценария.</summary>
    public object Snapshot() => new
    {
        isolated = _requiredTransportsConfirmed && _recipientPolicyConfirmed && BlockedTransports.IsEmpty && UnknownCommands.IsEmpty,
        postflightCompleted = _postflightCompleted && _openConnections == 0 && _backgroundOperationsPending == 0,
        requiredTransports = _requiredTransportsConfirmed,
        transport = "Browser04GuardedConnection(ScriptedConnection)",
        transportTypes = GuardedTransports.Keys.Select(_ => typeof(Browser04GuardedConnection).Name).Distinct().ToArray(),
        guardedTransports = GuardedTransports.OrderBy(item => item.Key).ToDictionary(item => item.Key, item => item.Value),
        recipientPolicy = _recipientPolicyConfirmed ? "loopback-only" : "unconfirmed",
        serverSettings = _preferencesConfirmed ? "in-memory" : "unconfirmed",
        backgroundOperations = GuardedTransports.OrderBy(item => item.Key).Select(item => item.Key).ToArray(),
        backgroundOperationsPending = _backgroundOperationsPending,
        loggingProviders = _loggingProviders,
        syntheticWrites = SyntheticWrites,
        connectionAttempts = _connectionAttempts,
        openConnections = _openConnections,
        openConnectionsAtSeal = _openConnectionsAtSeal,
        forcedConnectionCloses = _forcedConnectionCloses,
        preferenceLoads = _preferenceLoads,
        preferenceSaves = _preferenceSaves,
        connectionFactories = ConnectionFactories.OrderBy(item => item.Key).ToDictionary(item => item.Key, item => item.Value),
        commands = Commands.OrderBy(item => item.Key).ToDictionary(item => item.Key, item => item.Value),
        unknownCommands = UnknownCommands.ToArray(),
        blockedTransports = BlockedTransports.ToArray()
    };

    private sealed class BackgroundOperation(Browser04IsolationState state) : IDisposable
    {
        private Browser04IsolationState? _state = state;
        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _state, null);
            if (owner is not null) Interlocked.Decrement(ref owner._backgroundOperationsPending);
        }
    }
}

/// <summary>Делегирует только фиктивное подключение и измеряет его жизненный цикл.</summary>
internal sealed class Browser04GuardedConnection(string name, ScriptedConnection inner, Browser04IsolationState isolation) : DbConnection
{
    public override string ConnectionString { get => inner.ConnectionString; set => inner.ConnectionString = value; }
    public override string Database => inner.Database;
    public override string DataSource => inner.DataSource;
    public override string ServerVersion => inner.ServerVersion;
    public override ConnectionState State => inner.State;

    public override void Open()
    {
        isolation.RecordConnectionAttempt();
        inner.Open();
        isolation.RecordConnectionOpened();
        isolation.TrackConnection(this);
    }

    public override async Task OpenAsync(CancellationToken cancellationToken)
    {
        isolation.RecordConnectionAttempt();
        await inner.OpenAsync(cancellationToken);
        isolation.RecordConnectionOpened();
        isolation.TrackConnection(this);
    }

    public override void Close()
    {
        if (inner.State == ConnectionState.Closed) return;
        inner.Close();
        isolation.RecordConnectionClosed();
        isolation.UntrackConnection(this);
    }

    public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);
    protected override DbCommand CreateDbCommand() => inner.CreateCommand();
    protected override DbTransaction BeginDbTransaction(IsolationLevel il) => inner.BeginTransaction(il);
    protected override void Dispose(bool disposing) => Close();
}

/// <summary>Настраиваемые состояния одного экземпляра Browser 04.</summary>
internal sealed class Browser04FixtureState
{
    /// <summary>Пустая выдача типов контакта.</summary>
    public bool EmptyContactTypes { get; set; } = true;

    /// <summary>Начальные значения всех секций свёрнуты.</summary>
    public bool CollapseDossierSections { get; set; }

    /// <summary>Дополнительные скрытые и неподдерживаемые строки для отрицательной печати R3.</summary>
    public bool IncludePrintHiddenRows { get; set; }

    /// <summary>Досье без доступных печатаемых секций.</summary>
    public bool EmptyDossier { get; set; }

    /// <summary>Начальная тема только для новых circuit этого хоста.</summary>
    public string? InitialTheme { get; set; }

    /// <summary>Начальная плотность только для новых circuit этого хоста.</summary>
    public string? InitialDensity { get; set; }
}

/// <summary>Настройки темы и плотности только в памяти текущего circuit.</summary>
internal sealed class Browser04PreferenceStore(Browser04FixtureState fixture, Browser04IsolationState isolation) : IClayThemePreferenceStore, IClayDensityPreferenceStore
{
    private string? _theme;
    private string? _density;

    /// <inheritdoc />
    public Task<string?> LoadAsync(CancellationToken cancellationToken)
    {
        isolation.RecordPreferenceLoad();
        return Task.FromResult(_theme ?? fixture.InitialTheme);
    }

    /// <inheritdoc />
    public Task SaveAsync(string value, CancellationToken cancellationToken)
    {
        isolation.RecordPreferenceSave();
        _theme = value;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    async Task<string?> IClayDensityPreferenceStore.LoadAsync(CancellationToken cancellationToken)
    {
        isolation.RecordPreferenceLoad();
        return await Task.FromResult(_density ?? fixture.InitialDensity);
    }

    /// <inheritdoc />
    async Task IClayDensityPreferenceStore.SaveAsync(string value, CancellationToken cancellationToken)
    {
        isolation.RecordPreferenceSave();
        _density = value;
        await Task.CompletedTask;
    }
}
