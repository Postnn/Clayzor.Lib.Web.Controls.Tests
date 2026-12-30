using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Браузерные регрессии #168 на настоящих страницах Persons и синтетических серверных данных.</summary>
[Collection("PersonsBrowser04")]
public sealed class PersonsBrowser04Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>B04-01: команда печати формирует читаемый A4 PDF с коротким и длинным досье.</summary>
    [ChromeFixtureFact]
    public Task B0401DossierPrintContainsSectionsAndAllRows() =>
        RunAsync("b0401-print", "Dossier.aspx?id=2", "browser04-r10-print.json", includeHidden: true);

    /// <summary>B04-01: короткое досье печатается на одном непустом листе A4.</summary>
    [ChromeFixtureFact]
    public Task B0401ShortDossierPrintIsSingleReadablePage() =>
        RunAsync("b0401-print-short", "Dossier.aspx?id=1", "browser04-r10-print-short.json");

    /// <summary>B04-01: свёрнутые на экране доступные секции входят в печать тёмной темы без фоновой графики.</summary>
    [ChromeFixtureFact]
    public Task B0401CollapsedSectionsPrintOnWhiteBackground() =>
        RunAsync("b0401-print-collapsed", "Dossier.aspx?id=2", "browser04-r10-print-collapsed.json", collapsed: true);

    /// <summary>B04-01: повторная печать ставится в очередь без перекрытия активного сеанса.</summary>
    [ChromeFixtureFact]
    public Task B0401RepeatedPrintReplacesOnlyActiveRoot() =>
        RunAsync("b0401-print-repeat", "Dossier.aspx?id=2", "browser04-r10-print-repeat.json");

    /// <summary>B04-01 R5: смена лица по SPA отменяет A до печати B без переноса содержимого.</summary>
    [ChromeFixtureFact]
    public Task B0401PersonChangeCancelsActivePrintBeforeNextPrint() =>
        RunAsync("b0401-print-lifecycle", "Dossier.aspx?id=1", "browser04-r10-print-lifecycle.json");

    /// <summary>B04-01: исключение native print очищает подписку и допускает явный повтор.</summary>
    [ChromeFixtureFact]
    public Task B0401NativePrintFailureCleansAndRetries() =>
        RunAsync("b0401-print-failure", "Dossier.aspx?id=1", "browser04-r10-print-failure.json");

    /// <summary>B04-01: пустое досье не вызывает системную печать и не создаёт root.</summary>
    [ChromeFixtureFact]
    public Task B0401EmptyDossierDoesNotPrint() =>
        RunAsync("b0401-print-empty", "Dossier.aspx?id=1", "browser04-r10-print-empty.json", emptyDossier: true);

    /// <summary>B04-02: достоверный Enter активирует нативную кнопку и меню ровно один раз.</summary>
    [ChromeFixtureFact]
    public Task B0402NativeEnterOpensMenuOnce() =>
        RunAsync("b0402-enter", "Dossier.aspx?id=1", "browser04-r10-enter.json");

    /// <summary>B04-03: пустой справочник не создает фиктивный адрес и оставляет сохранение недоступным.</summary>
    [ChromeFixtureFact]
    public Task B0403EmptyTypesDoNotCreateAddressOrAllowSave() =>
        RunAsync("b0403-contact-empty", "Contact.aspx?id=0&idClient=42&personContactType=54",
            "browser04-r10-contact-empty.json", emptyTypes: true);

    /// <summary>B04-04: мобильные фильтры имеют собственную прокрутку и не перекрывают результаты.</summary>
    [ChromeFixtureFact]
    public Task B0404MobileFiltersDoNotOverlapResults() =>
        RunAsync("b0404-search-mobile", "Search.aspx?execute=1", "browser04-r10-search-mobile.json");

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
        var outputDirectory = Path.Combine(Path.GetTempPath(), "clayzor-persons-browser04-r10", $"{name}-{runId:N}");
        var start = new ProcessStartInfo("node")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(root, "promts", "Persons_Clayzor_Migration", "evidence", "browser04-r10.mjs"));
        start.ArgumentList.Add($"{host.BaseAddress}/{relativeUrl}");
        start.ArgumentList.Add(name);
        var scenarioPath = Path.Combine(root, "promts", "Persons_Clayzor_Migration", "evidence", scenario);
        start.ArgumentList.Add(scenarioPath);
        var scenarioBytes = await File.ReadAllBytesAsync(scenarioPath);
        Assert.True(Array.IndexOf(scenarioBytes, (byte)'\r') < 0, $"Сценарий R10 должен быть LF: {scenarioPath}");
        var scenarioSha256 = Convert.ToHexString(SHA256.HashData(scenarioBytes)).ToLowerInvariant();
        start.Environment["CLAYZOR_BROWSER"] = browser;
        start.Environment["CLAYZOR_ISOLATION_TOKEN"] = host.Token;
        start.Environment["CLAYZOR_BROWSER_OUTPUT"] = outputDirectory;
        start.Environment["CLAYZOR_BROWSER_RUN_ID"] = runId.ToString();
        output.WriteLine($"Browser04-RunId: {runId}");
        output.WriteLine($"Browser04-ScenarioSha256: {runId} {scenarioSha256}");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Node не запущен.");
        await RunRunnerProcessAsync(new RunnerProcess(process), name, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(10),
            () => CapturePostflightAsync(host, outputDirectory),
            (error, stage) => CapturePostflightAsync(host, outputDirectory, runId.ToString(), name, stage, error.ToString()));
        var result = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(outputDirectory, $"{name}.json"))).RootElement;
        Assert.Equal(runId.ToString(), result.GetProperty("execution").GetProperty("runId").GetString());
        Assert.Equal(Path.GetFileName(scenarioPath), result.GetProperty("execution").GetProperty("scenarioFile").GetString());
        Assert.Equal(scenarioSha256, result.GetProperty("execution").GetProperty("scenarioSha256").GetString());
    }

    /// <summary>Ограничивает завершение runner и сохраняет независимый postflight при любом сбое.</summary>
    internal static async Task RunRunnerProcessAsync(IBrowser04RunnerProcess runner, string name, TimeSpan timeout,
        TimeSpan cleanupTimeout, Func<Task<string>> capturePostflightAsync,
        Func<Exception, string, Task<string>>? captureFailureAsync = null)
    {
        Exception? primary = null;
        var stage = "wait-exit";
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
                {
                    stage = "exit-code";
                    primary = new InvalidOperationException($"Browser04 {name}: exit={runner.ExitCode}");
                }
            }
            catch (Exception error)
            {
                primary = error;
            }
        }

        var cleanupErrors = new List<string>();
        var stdout = "";
        var stderr = "";
        var outputRead = primary is null;
        if (primary is null)
        {
            stdout = await ReadBounded(stdoutTask, cleanupTimeout, "stdout", cleanupErrors);
            stderr = await ReadBounded(stderrTask, cleanupTimeout, "stderr", cleanupErrors);
            if (cleanupErrors.Count == 0) return;
            stage = "stdout";
            primary = new TimeoutException($"Browser04 {name}: вывод runner не завершился");
        }
        try
        {
            if (!runner.HasExited)
                await Task.Run(() => runner.Kill(entireProcessTree: true)).WaitAsync(cleanupTimeout);
        }
        catch (Exception error)
        {
            cleanupErrors.Add($"Kill: {error}");
        }
        var waitErrors = new List<string>();
        var stdoutErrors = new List<string>();
        var stderrErrors = new List<string>();
        var waitTask = outputRead ? Task.CompletedTask : WaitBounded(runner, cleanupTimeout, waitErrors);
        var stdoutTaskBounded = outputRead ? Task.FromResult(stdout) : ReadBounded(stdoutTask, cleanupTimeout, "stdout", stdoutErrors);
        var stderrTaskBounded = outputRead ? Task.FromResult(stderr) : ReadBounded(stderrTask, cleanupTimeout, "stderr", stderrErrors);
        await Task.WhenAll(waitTask, stdoutTaskBounded, stderrTaskBounded);
        cleanupErrors.AddRange(waitErrors);
        cleanupErrors.AddRange(stdoutErrors);
        cleanupErrors.AddRange(stderrErrors);
        stdout = stdoutTaskBounded.Result;
        stderr = stderrTaskBounded.Result;
        string postflight;
        try
        {
            postflight = captureFailureAsync is null
                ? await Task.Run(capturePostflightAsync).WaitAsync(cleanupTimeout)
                : await Task.Run(() => captureFailureAsync(primary, stage)).WaitAsync(cleanupTimeout);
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

    private static async Task WaitBounded(IBrowser04RunnerProcess runner, TimeSpan timeout, List<string> errors)
    {
        try
        {
            using var cleanup = new CancellationTokenSource(timeout);
            await runner.WaitForExitAsync(cleanup.Token);
        }
        catch (Exception error)
        {
            errors.Add($"WaitForExit: {error}");
        }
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
    internal static async Task<string> CapturePostflightAsync(PersonsBrowser04TestHost host, string output,
        string? runId = null, string? scenario = null, string? stage = null, string? primaryError = null)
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
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { runId, scenario, stage, primaryError, seal, postflight, final, errors },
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
