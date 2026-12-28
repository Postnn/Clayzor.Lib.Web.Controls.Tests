using System.Diagnostics;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Браузерные регрессии #168 на настоящих страницах Persons и синтетических серверных данных.</summary>
[Collection("PersonsBrowser04")]
public sealed class PersonsBrowser04Tests
{
    /// <summary>B04-01: команда печати формирует читаемый A4 PDF с коротким и длинным досье.</summary>
    [ChromeFixtureFact]
    public Task B0401DossierPrintContainsSectionsAndAllRows() =>
        RunAsync("b0401-print", "Dossier.aspx?id=2", "browser04-r2-print.json");

    /// <summary>B04-01: короткое досье печатается на одном непустом листе A4.</summary>
    [ChromeFixtureFact]
    public Task B0401ShortDossierPrintIsSingleReadablePage() =>
        RunAsync("b0401-print-short", "Dossier.aspx?id=1", "browser04-r2-print-short.json");

    /// <summary>B04-02: достоверный Enter активирует нативную кнопку и меню ровно один раз.</summary>
    [ChromeFixtureFact]
    public Task B0402NativeEnterOpensMenuOnce() =>
        RunAsync("b0402-enter", "Dossier.aspx?id=1", "browser04-r2-enter.json");

    /// <summary>B04-03: пустой справочник не создает фиктивный адрес и оставляет сохранение недоступным.</summary>
    [ChromeFixtureFact]
    public Task B0403EmptyTypesDoNotCreateAddressOrAllowSave() =>
        RunAsync("b0403-contact-empty", "Contact.aspx?id=0&idClient=42&personContactType=54",
            "browser04-r2-contact-empty.json", emptyTypes: true);

    /// <summary>B04-04: мобильные фильтры имеют собственную прокрутку и не перекрывают результаты.</summary>
    [ChromeFixtureFact]
    public Task B0404MobileFiltersDoNotOverlapResults() =>
        RunAsync("b0404-search-mobile", "Search.aspx?execute=1", "browser04-r2-search-mobile.json");

    private static async Task RunAsync(string name, string relativeUrl, string scenario, bool emptyTypes = false)
    {
        var root = FindRoot();
        var browser = Environment.GetEnvironmentVariable("CLAYZOR_BROWSER");
        Assert.True(File.Exists(browser), "CLAYZOR_BROWSER must name installed Google Chrome.");
        Browser04SyntheticData.EmptyContactTypes = emptyTypes;
        await using var host = await PersonsBrowser04TestHost.StartAsync();
        var output = Path.Combine(Path.GetTempPath(), "clayzor-persons-browser04-r2", name);
        var start = new ProcessStartInfo("node")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(root, "promts", "Persons_Clayzor_Migration", "evidence", "browser04-r2.mjs"));
        start.ArgumentList.Add($"{host.BaseAddress}/{relativeUrl}");
        start.ArgumentList.Add(name);
        start.ArgumentList.Add(Path.Combine(root, "promts", "Persons_Clayzor_Migration", "evidence", scenario));
        start.Environment["CLAYZOR_BROWSER"] = browser;
        start.Environment["CLAYZOR_ISOLATION_TOKEN"] = host.Token;
        start.Environment["CLAYZOR_BROWSER_OUTPUT"] = output;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Node не запущен.");
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"Browser04 {name}: exit={process.ExitCode}\n{stdout}\n{stderr}");
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Clayzor.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Clayzor.sln");
    }
}
