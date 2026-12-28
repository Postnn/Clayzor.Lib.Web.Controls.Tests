using System.Collections.Concurrent;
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
    public static async Task<PersonsBrowser04TestHost> StartAsync()
    {
        var isolation = new Browser04IsolationState();
        var host = new PersonsBrowser04TestHost(isolation);
        var root = FindRoot();
        var contentRoot = Path.Combine(root, "src", "Kesco.App.Web.Persons");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = contentRoot,
            EnvironmentName = "Development",
            ApplicationName = typeof(App).Assembly.FullName
        });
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
        builder.Services.AddScoped(sp => host.CreateDatabase("persons", sp));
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
        builder.Services.AddScoped(sp => new Browser04PreferenceStore(host.Fixture));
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
        var port = FindPort();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = builder.Build();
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
        app.MapGet("/__browser04/isolation", (string token) => token == host.Token
            ? Results.Json(host.Isolation.Snapshot())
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
            scope.ServiceProvider.GetRequiredService<DbManager>();
        await app.StartAsync();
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
        return new DbManager($"Server={name}", scope.GetRequiredService<ISqlErrorHandler>(), () => connection);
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
    private int _syntheticWrites;

    /// <summary>Фабрики подключений по назначению.</summary>
    public ConcurrentDictionary<string, int> ConnectionFactories { get; } = new();

    /// <summary>Команды по назначению.</summary>
    public ConcurrentDictionary<string, int> Commands { get; } = new();

    /// <summary>Нераспознанные команды фикстуры.</summary>
    public ConcurrentQueue<string> UnknownCommands { get; } = new();

    /// <summary>Число команд записи, принятых только фиктурой.</summary>
    public int SyntheticWrites => _syntheticWrites;

    /// <summary>Фиксирует фиктивную команду; реальный транспорт отсутствует по построению.</summary>
    public void RecordCommand(string name, DbCommand command)
    {
        Commands.AddOrUpdate(name, 1, (_, value) => value + 1);
        var sql = command.CommandText.TrimStart();
        if (sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) ||
            sql.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) ||
            sql.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase) ||
            sql.StartsWith("MERGE", StringComparison.OrdinalIgnoreCase) ||
            sql.Contains("InsUpd", StringComparison.OrdinalIgnoreCase))
            Interlocked.Increment(ref _syntheticWrites);
    }

    /// <summary>Снимок для обязательного preflight и проверки после сценария.</summary>
    public object Snapshot() => new
    {
        isolated = ConnectionFactories.Count > 0,
        transport = nameof(ScriptedConnection),
        realRecipientCalls = 0,
        realSqlConnections = 0,
        serverSettings = "in-memory",
        backgroundOperations = nameof(ScriptedConnection),
        logging = "console-only",
        syntheticWrites = SyntheticWrites,
        connectionFactories = ConnectionFactories.OrderBy(item => item.Key).ToDictionary(item => item.Key, item => item.Value),
        commands = Commands.OrderBy(item => item.Key).ToDictionary(item => item.Key, item => item.Value),
        unknownCommands = UnknownCommands.ToArray()
    };
}

/// <summary>Настраиваемые состояния одного экземпляра Browser 04.</summary>
internal sealed class Browser04FixtureState
{
    /// <summary>Пустая выдача типов контакта.</summary>
    public bool EmptyContactTypes { get; set; } = true;

    /// <summary>Начальные значения всех секций свёрнуты.</summary>
    public bool CollapseDossierSections { get; set; }

    /// <summary>Начальная тема только для новых circuit этого хоста.</summary>
    public string? InitialTheme { get; set; }

    /// <summary>Начальная плотность только для новых circuit этого хоста.</summary>
    public string? InitialDensity { get; set; }
}

/// <summary>Настройки темы и плотности только в памяти текущего circuit.</summary>
internal sealed class Browser04PreferenceStore(Browser04FixtureState fixture) : IClayThemePreferenceStore, IClayDensityPreferenceStore
{
    private string? _theme;
    private string? _density;

    /// <inheritdoc />
    public Task<string?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(_theme ?? fixture.InitialTheme);

    /// <inheritdoc />
    public Task SaveAsync(string value, CancellationToken cancellationToken)
    {
        _theme = value;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    async Task<string?> IClayDensityPreferenceStore.LoadAsync(CancellationToken cancellationToken) =>
        await Task.FromResult(_density ?? fixture.InitialDensity);

    /// <inheritdoc />
    async Task IClayDensityPreferenceStore.SaveAsync(string value, CancellationToken cancellationToken)
    {
        _density = value;
        await Task.CompletedTask;
    }
}
