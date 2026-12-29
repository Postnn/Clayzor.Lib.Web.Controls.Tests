using System.Diagnostics;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Браузерные регрессии #168 на настоящих страницах Persons и синтетических серверных данных.</summary>
[Collection("PersonsBrowser04")]
public sealed class PersonsBrowser04Tests
{
    /// <summary>B04-01: команда печати формирует читаемый A4 PDF с коротким и длинным досье.</summary>
    [ChromeFixtureFact]
    public Task B0401DossierPrintContainsSectionsAndAllRows() =>
        RunAsync("b0401-print", "Dossier.aspx?id=2", "browser04-r6-print.json", includeHidden: true);

    /// <summary>B04-01: короткое досье печатается на одном непустом листе A4.</summary>
    [ChromeFixtureFact]
    public Task B0401ShortDossierPrintIsSingleReadablePage() =>
        RunAsync("b0401-print-short", "Dossier.aspx?id=1", "browser04-r6-print-short.json");

    /// <summary>B04-01: свёрнутые на экране доступные секции входят в печать тёмной темы без фоновой графики.</summary>
    [ChromeFixtureFact]
    public Task B0401CollapsedSectionsPrintOnWhiteBackground() =>
        RunAsync("b0401-print-collapsed", "Dossier.aspx?id=2", "browser04-r6-print-collapsed.json", collapsed: true);

    /// <summary>B04-01: повторная печать удаляет старый root и не даёт старому callback очистить новый.</summary>
    [ChromeFixtureFact]
    public Task B0401RepeatedPrintReplacesOnlyActiveRoot() =>
        RunAsync("b0401-print-repeat", "Dossier.aspx?id=2", "browser04-r6-print-repeat.json");

    /// <summary>B04-01 R5: смена лица по SPA отменяет A до печати B без переноса содержимого.</summary>
    [ChromeFixtureFact]
    public Task B0401PersonChangeCancelsActivePrintBeforeNextPrint() =>
        RunAsync("b0401-print-lifecycle", "Dossier.aspx?id=1", "browser04-r6-print-lifecycle.json");

    /// <summary>B04-01: исключение native print очищает подписку и допускает явный повтор.</summary>
    [ChromeFixtureFact]
    public Task B0401NativePrintFailureCleansAndRetries() =>
        RunAsync("b0401-print-failure", "Dossier.aspx?id=1", "browser04-r6-print-failure.json");

    /// <summary>B04-01: пустое досье не вызывает системную печать и не создаёт root.</summary>
    [ChromeFixtureFact]
    public Task B0401EmptyDossierDoesNotPrint() =>
        RunAsync("b0401-print-empty", "Dossier.aspx?id=1", "browser04-r6-print-empty.json", emptyDossier: true);

    /// <summary>B04-02: достоверный Enter активирует нативную кнопку и меню ровно один раз.</summary>
    [ChromeFixtureFact]
    public Task B0402NativeEnterOpensMenuOnce() =>
        RunAsync("b0402-enter", "Dossier.aspx?id=1", "browser04-r6-enter.json");

    /// <summary>B04-03: пустой справочник не создает фиктивный адрес и оставляет сохранение недоступным.</summary>
    [ChromeFixtureFact]
    public Task B0403EmptyTypesDoNotCreateAddressOrAllowSave() =>
        RunAsync("b0403-contact-empty", "Contact.aspx?id=0&idClient=42&personContactType=54",
            "browser04-r6-contact-empty.json", emptyTypes: true);

    /// <summary>B04-04: мобильные фильтры имеют собственную прокрутку и не перекрывают результаты.</summary>
    [ChromeFixtureFact]
    public Task B0404MobileFiltersDoNotOverlapResults() =>
        RunAsync("b0404-search-mobile", "Search.aspx?execute=1", "browser04-r6-search-mobile.json");

    private static async Task RunAsync(string name, string relativeUrl, string scenario, bool emptyTypes = false,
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
        var output = Path.Combine(Path.GetTempPath(), "clayzor-persons-browser04-r6", $"{name}-{runId:N}");
        var start = new ProcessStartInfo("node")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(root, "promts", "Persons_Clayzor_Migration", "evidence", "browser04-r6.mjs"));
        start.ArgumentList.Add($"{host.BaseAddress}/{relativeUrl}");
        start.ArgumentList.Add(name);
        start.ArgumentList.Add(Path.Combine(root, "promts", "Persons_Clayzor_Migration", "evidence", scenario));
        start.Environment["CLAYZOR_BROWSER"] = browser;
        start.Environment["CLAYZOR_ISOLATION_TOKEN"] = host.Token;
        start.Environment["CLAYZOR_BROWSER_OUTPUT"] = output;
        start.Environment["CLAYZOR_BROWSER_RUN_ID"] = runId.ToString();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Node не запущен.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException error) when (timeout.IsCancellationRequested)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                }
                var postflight = await CapturePostflightAsync(host, output);
                throw new TimeoutException($"Browser04 {name}: таймаут\n{await stdoutTask}\n{await stderrTask}\n{postflight}", error);
            }
            var (stdout, stderr) = (await stdoutTask, await stderrTask);
            Assert.True(process.ExitCode == 0, $"Browser04 {name}: exit={process.ExitCode}\n{stdout}\n{stderr}");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
    }

    internal static async Task<string> CapturePostflightAsync(PersonsBrowser04TestHost host, string output)
    {
        try
        {
            Directory.CreateDirectory(output);
            var evidence = new
            {
                seal = host.Isolation.SealPostflight(),
                postflight = host.Isolation.CompletePostflight(),
                final = host.Isolation.Snapshot()
            };
            var file = Path.Combine(output, "postflight-timeout.json");
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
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
}
