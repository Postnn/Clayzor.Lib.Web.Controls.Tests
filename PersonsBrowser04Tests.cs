using System.Diagnostics;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Браузерные регрессии #168 на настоящих страницах Persons и синтетических серверных данных.</summary>
[Collection("PersonsBrowser04")]
public sealed class PersonsBrowser04Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>B04-01: команда печати формирует читаемый A4 PDF с коротким и длинным досье.</summary>
    [ChromeFixtureFact]
    public Task B0401DossierPrintContainsSectionsAndAllRows() =>
        RunAsync("b0401-print", "Dossier.aspx?id=2", "browser04-r7-print.json", includeHidden: true);

    /// <summary>B04-01: короткое досье печатается на одном непустом листе A4.</summary>
    [ChromeFixtureFact]
    public Task B0401ShortDossierPrintIsSingleReadablePage() =>
        RunAsync("b0401-print-short", "Dossier.aspx?id=1", "browser04-r7-print-short.json");

    /// <summary>B04-01: свёрнутые на экране доступные секции входят в печать тёмной темы без фоновой графики.</summary>
    [ChromeFixtureFact]
    public Task B0401CollapsedSectionsPrintOnWhiteBackground() =>
        RunAsync("b0401-print-collapsed", "Dossier.aspx?id=2", "browser04-r7-print-collapsed.json", collapsed: true);

    /// <summary>B04-01: повторная печать ставится в очередь без перекрытия активного сеанса.</summary>
    [ChromeFixtureFact]
    public Task B0401RepeatedPrintReplacesOnlyActiveRoot() =>
        RunAsync("b0401-print-repeat", "Dossier.aspx?id=2", "browser04-r7-print-repeat.json");

    /// <summary>B04-01 R5: смена лица по SPA отменяет A до печати B без переноса содержимого.</summary>
    [ChromeFixtureFact]
    public Task B0401PersonChangeCancelsActivePrintBeforeNextPrint() =>
        RunAsync("b0401-print-lifecycle", "Dossier.aspx?id=1", "browser04-r7-print-lifecycle.json");

    /// <summary>B04-01: исключение native print очищает подписку и допускает явный повтор.</summary>
    [ChromeFixtureFact]
    public Task B0401NativePrintFailureCleansAndRetries() =>
        RunAsync("b0401-print-failure", "Dossier.aspx?id=1", "browser04-r7-print-failure.json");

    /// <summary>B04-01: пустое досье не вызывает системную печать и не создаёт root.</summary>
    [ChromeFixtureFact]
    public Task B0401EmptyDossierDoesNotPrint() =>
        RunAsync("b0401-print-empty", "Dossier.aspx?id=1", "browser04-r7-print-empty.json", emptyDossier: true);

    /// <summary>B04-02: достоверный Enter активирует нативную кнопку и меню ровно один раз.</summary>
    [ChromeFixtureFact]
    public Task B0402NativeEnterOpensMenuOnce() =>
        RunAsync("b0402-enter", "Dossier.aspx?id=1", "browser04-r7-enter.json");

    /// <summary>B04-03: пустой справочник не создает фиктивный адрес и оставляет сохранение недоступным.</summary>
    [ChromeFixtureFact]
    public Task B0403EmptyTypesDoNotCreateAddressOrAllowSave() =>
        RunAsync("b0403-contact-empty", "Contact.aspx?id=0&idClient=42&personContactType=54",
            "browser04-r7-contact-empty.json", emptyTypes: true);

    /// <summary>B04-04: мобильные фильтры имеют собственную прокрутку и не перекрывают результаты.</summary>
    [ChromeFixtureFact]
    public Task B0404MobileFiltersDoNotOverlapResults() =>
        RunAsync("b0404-search-mobile", "Search.aspx?execute=1", "browser04-r7-search-mobile.json");

    private async Task RunAsync(string name, string relativeUrl, string scenario, bool emptyTypes = false,
        bool collapsed = false, bool includeHidden = false, bool emptyDossier = false)
    {
        var root = FindRoot();
        var browser = Environment.GetEnvironmentVariable("CLAYZOR_BROWSER");
        Assert.True(File.Exists(browser), "CLAYZOR_BROWSER must name installed Google Chrome.");
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        host.Fixture.EmptyContactTypes = emptyTypes;
        host.Fixture.CollapseDossierSections = collapsed;
        host.Fixture.IncludePrintHiddenRows = includeHidden;
        host.Fixture.EmptyDossier = emptyDossier;
        var runId = Guid.NewGuid();
        var outputDirectory = Path.Combine(Path.GetTempPath(), "clayzor-persons-browser04-r7", $"{name}-{runId:N}");
        var start = new ProcessStartInfo("node")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(root, "promts", "Persons_Clayzor_Migration", "evidence", "browser04-r7.mjs"));
        start.ArgumentList.Add($"{host.BaseAddress}/{relativeUrl}");
        start.ArgumentList.Add(name);
        start.ArgumentList.Add(Path.Combine(root, "promts", "Persons_Clayzor_Migration", "evidence", scenario));
        start.Environment["CLAYZOR_BROWSER"] = browser;
        start.Environment["CLAYZOR_ISOLATION_TOKEN"] = host.Token;
        start.Environment["CLAYZOR_BROWSER_OUTPUT"] = outputDirectory;
        start.Environment["CLAYZOR_BROWSER_RUN_ID"] = runId.ToString();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Node не запущен.");
        await RunRunnerProcessAsync(new RunnerProcess(process), name, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(10),
            () => CapturePostflightAsync(host, outputDirectory));
        var result = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(outputDirectory, $"{name}.json"))).RootElement;
        Assert.Equal(runId.ToString(), result.GetProperty("execution").GetProperty("runId").GetString());
        output.WriteLine($"Browser04-RunId: {runId}");
    }

    /// <summary>Ограничивает завершение runner и сохраняет независимый postflight при любом сбое.</summary>
    internal static async Task RunRunnerProcessAsync(IBrowser04RunnerProcess runner, string name, TimeSpan timeout,
        TimeSpan cleanupTimeout, Func<Task<string>> capturePostflightAsync)
    {
        Exception? primary = null;
        var stdoutTask = Task.FromResult("");
        var stderrTask = Task.FromResult("");
        try
        {
            stdoutTask = runner.ReadStdoutToEndAsync();
            stderrTask = runner.ReadStderrToEndAsync();
        }
        catch (Exception error)
        {
            primary = error;
        }
        if (primary is null)
        {
            try
            {
                using var deadline = new CancellationTokenSource(timeout);
                await runner.WaitForExitAsync(deadline.Token);
                if (runner.ExitCode != 0)
                    primary = new InvalidOperationException($"Browser04 {name}: exit={runner.ExitCode}");
            }
            catch (Exception error)
            {
                primary = error;
            }
        }

        var cleanupErrors = new List<string>();
        var stdout = await ReadBounded(stdoutTask, cleanupTimeout, "stdout", cleanupErrors);
        var stderr = await ReadBounded(stderrTask, cleanupTimeout, "stderr", cleanupErrors);
        if (primary is null && cleanupErrors.Count > 0)
            primary = new TimeoutException($"Browser04 {name}: вывод runner не завершился");
        if (primary is null) return;
        try
        {
            if (!runner.HasExited) runner.Kill(entireProcessTree: true);
        }
        catch (Exception error)
        {
            cleanupErrors.Add($"Kill: {error}");
        }
        try
        {
            using var cleanup = new CancellationTokenSource(cleanupTimeout);
            await runner.WaitForExitAsync(cleanup.Token);
        }
        catch (Exception error)
        {
            cleanupErrors.Add($"WaitForExit: {error}");
        }
        string postflight;
        try
        {
            postflight = await capturePostflightAsync().WaitAsync(cleanupTimeout);
        }
        catch (Exception error)
        {
            postflight = $"Postflight не удалось сохранить: {error}";
        }
        var details = $"{stdout}\n{stderr}\n{postflight}\n{string.Join("\n", cleanupErrors)}";
        if (primary is OperationCanceledException or TimeoutException)
            throw new TimeoutException($"Browser04 {name}: таймаут\n{details}", primary);
        throw new InvalidOperationException($"Browser04 {name}: {primary.Message}\n{details}", primary);
    }

    private static async Task<string> ReadBounded(Task<string> read, TimeSpan timeout, string name, List<string> errors)
    {
        try
        {
            return await read.WaitAsync(timeout);
        }
        catch (Exception error)
        {
            errors.Add($"{name}: {error}");
            return $"{name} недоступен";
        }
    }

    /// <summary>Независимо сохраняет доступные стадии изоляции после внешнего тайм-аута.</summary>
    internal static async Task<string> CapturePostflightAsync(PersonsBrowser04TestHost host, string output)
    {
        object? seal = null;
        object? postflight = null;
        object? final = null;
        var errors = new List<string>();
        try { seal = host.Isolation.SealPostflight(); } catch (Exception error) { errors.Add($"seal: {error}"); }
        try { postflight = host.Isolation.CompletePostflight(); } catch (Exception error) { errors.Add($"postflight: {error}"); }
        try { final = host.Isolation.Snapshot(); } catch (Exception error) { errors.Add($"final: {error}"); }
        try
        {
            Directory.CreateDirectory(output);
            var file = Path.Combine(output, "postflight-timeout.json");
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { seal, postflight, final, errors },
                new JsonSerializerOptions { WriteIndented = true }));
            return $"Postflight: {file}";
        }
        catch (Exception error)
        {
            return $"Postflight не удалось сохранить: {error}";
        }
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Clayzor.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Clayzor.sln");
    }

    private sealed class RunnerProcess(Process process) : IBrowser04RunnerProcess
    {
        public bool HasExited => process.HasExited;
        public int ExitCode => process.ExitCode;
        public Task WaitForExitAsync(CancellationToken cancellationToken) => process.WaitForExitAsync(cancellationToken);
        public void Kill(bool entireProcessTree) => process.Kill(entireProcessTree);
        public Task<string> ReadStdoutToEndAsync() => process.StandardOutput.ReadToEndAsync();
        public Task<string> ReadStderrToEndAsync() => process.StandardError.ReadToEndAsync();
    }
}

/// <summary>Контролируемый процесс Node для проверки внешнего тайм-аута без Chrome.</summary>
internal interface IBrowser04RunnerProcess
{
    /// <summary>Признак завершения процесса.</summary>
    bool HasExited { get; }
    /// <summary>Код выхода процесса.</summary>
    int ExitCode { get; }
    /// <summary>Ожидает завершение процесса.</summary>
    Task WaitForExitAsync(CancellationToken cancellationToken);
    /// <summary>Завершает дерево процессов.</summary>
    void Kill(bool entireProcessTree);
    /// <summary>Читает стандартный вывод.</summary>
    Task<string> ReadStdoutToEndAsync();
    /// <summary>Читает стандартную ошибку.</summary>
    Task<string> ReadStderrToEndAsync();
}
