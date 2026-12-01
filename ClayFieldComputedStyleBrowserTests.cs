using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Themes;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed class ClayFieldComputedStyleBrowserTests
{
    [ChromeFixtureFact]
    public async Task RequiredAndFocusStylesUseProductionMarkupInEveryTheme()
    {
        var browser = Environment.GetEnvironmentVariable("CLAYZOR_BROWSER");
        Assert.True(File.Exists(browser) &&
            FileVersionInfo.GetVersionInfo(browser!).ProductName == "Google Chrome",
            "CLAYZOR_BROWSER must explicitly name the installed Google Chrome executable.");
        var root = FindRoot();
        var mud = FindMudCss();
        var clay = await File.ReadAllTextAsync(Path.Combine(root, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "css", "clay.css"));
        var fixtureRoot = Path.Combine(root, "TestResults", "form03-form05-computed");
        Directory.CreateDirectory(fixtureRoot);
        var failures = new List<string>();
        var fixtures = new List<(ClayThemePreference Theme, string File)>();
        foreach (var theme in ClayThemeCatalog.Available)
        {
            var layout = await RenderFieldsAsync(theme);
            var file = Path.Combine(fixtureRoot, theme.ToString() + ".html");
            await File.WriteAllTextAsync(file, "<!doctype html><meta charset=utf-8><style>" + mud +
                "</style><style>" + clay + "</style><style>*{transition:none!important}</style>" + layout + Probe);
            fixtures.Add((theme, file));
        }

        var results = await ReadChromeAsync(browser!, fixtures.Select(fixture => fixture.File).ToArray());
        foreach (var (theme, file) in fixtures)
        {
            var result = results[file];
            await File.WriteAllTextAsync(Path.ChangeExtension(file, ".json"), result);
            using var parsed = JsonDocument.Parse(result);
            failures.AddRange(parsed.RootElement.GetProperty("errors").EnumerateArray()
                .Select(error => $"{theme}: {error.GetString()}"));
        }
        Assert.Empty(failures);
    }

    private static async Task<string> RenderFieldsAsync(ClayThemePreference theme)
    {
        await using var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Render<MudPopoverProvider>();
        var tokens = ctx.Render<ClayThemeTokenProvider>(args => args
            .Add(x => x.Theme, ClayTheme.Create(theme))
            .Add(x => x.Preference, theme)
            .Add(x => x.IsDarkMode, theme == ClayThemePreference.ClassicDark)
            .Add(x => x.ObserveSystemDarkModeChange, false));
        var result = new StringBuilder(tokens.Markup);
        result.Append($"<template data-clay-theme='{theme.Serialize()}'></template>");
        result.Append("<main class='clay-entity-form' style='background:var(--mud-palette-surface)'>");
        var item = new Choice(1, "Выбран");
        var now = new DateTime(2026, 11, 26);
        foreach (var state in new[] { "empty", "filled", "cleared", "disabled", "readonly" })
        {
            var filled = state is "filled" or "cleared";
            var disabled = state == "disabled";
            var readOnly = state == "readonly";
            T Opt<T>() where T : ClayInputOptions, new() => new()
            { Required = true, Label = "Поле", Disabled = disabled, ReadOnly = readOnly };
            void Add(string name, string markup) =>
                result.Append($"<div data-case='{name}' data-state='{state}'>{markup}</div>");
            var text = ctx.Render<ClayText>(a => a.Add(x => x.Options, Opt<ClayTextOptions>()).Add(x => x.Value, filled ? "Текст" : ""));
            var textbox = ctx.Render<ClayTextBox>(a => a.Add(x => x.Options, Opt<ClayTextBoxOptions>()).Add(x => x.Value, filled ? "Текст" : ""));
            var textarea = ctx.Render<ClayTextArea>(a => a.Add(x => x.Options, Opt<ClayTextAreaOptions>()).Add(x => x.Value, filled ? "Текст" : ""));
            var nativeOptions = Opt<ClayTextAreaOptions>();
            nativeOptions.BrowserManaged = true;
            var native = ctx.Render<ClayTextArea>(a => a.Add(x => x.Options, nativeOptions).Add(x => x.Value, filled ? "Текст" : ""));
            var number = ctx.Render<ClayNumber>(a => a.Add(x => x.Options, Opt<ClayNumberOptions>()).Add(x => x.Value, filled ? 0m : (decimal?)null));
            var date = ctx.Render<ClayDatePicker>(a => a.Add(x => x.Options, Opt<ClayDatePickerOptions>()).Add(x => x.Value, filled ? now : (DateTime?)null));
            var time = ctx.Render<ClayTime>(a => a.Add(x => x.Options, Opt<ClayTimeOptions>()).Add(x => x.Value, filled ? TimeSpan.Zero : (TimeSpan?)null));
            var drop = ctx.Render<ClayDropDownList<Choice, int?>>(a => a.Add(x => x.Options, Opt<ClayDropDownListOptions>())
                .Add(x => x.Items, [item]).Add(x => x.TextSelector, value => value.Name)
                .Add(x => x.ValueSelector, value => value.Id).Add(x => x.Value, filled ? 1 : (int?)null));
            var combo = ctx.Render<ClayComboBox<Choice>>(a => a.Add(x => x.Required, true)
                .Add(x => x.Label, "Поле").Add(x => x.Items, [item]).Add(x => x.Value, filled ? 1 : 0));
            var select = ctx.Render<ClaySelect<Choice, int?>>(a => a
                .Add(x => x.Options, new ClaySelectOptions { Required = true, Label = "Поле", Disabled = disabled, ReadOnly = readOnly })
                .Add(x => x.Items, [item]).Add(x => x.TextSelector, value => value.Name)
                .Add(x => x.ValueSelector, value => value.Id).Add(x => x.Value, filled ? 1 : (int?)null));
            if (state == "cleared")
            {
                text.Render(a => a.Add(x => x.Value, ""));
                textbox.Render(a => a.Add(x => x.Value, ""));
                textarea.Render(a => a.Add(x => x.Value, ""));
                native.Render(a => a.Add(x => x.Value, ""));
                number.Render(a => a.Add(x => x.Value, (decimal?)null));
                date.Render(a => a.Add(x => x.Value, (DateTime?)null));
                time.Render(a => a.Add(x => x.Value, (TimeSpan?)null));
                drop.Render(a => a.Add(x => x.Value, (int?)null));
                combo.Render(a => a.Add(x => x.Value, 0));
                select.Render(a => a.Add(x => x.Value, (int?)null));
            }
            Add("text", text.Markup); Add("textbox", textbox.Markup); Add("textarea", textarea.Markup); Add("native-textarea", native.Markup);
            Add("number", number.Markup); Add("date", date.Markup); Add("time", time.Markup);
            Add("dropdown", drop.Markup); Add("select", select.Markup);
            if (!disabled && !readOnly)
                Add("combo", combo.Markup);
        }
        result.Append("<div data-left-field>");
        result.Append(ctx.Render<ClayText>(a => a.Add(x => x.Options,
            new ClayTextOptions { Label = "Слева", LabelPlacement = ClayLabelPlacement.Left })).Markup);
        result.Append("</div>");
        result.Append("<div data-alignment-field style='display:grid;grid-template-columns:144px 1fr;align-items:start;gap:8px'>");
        result.Append(ctx.Render<ClayText>(a => a.Add(x => x.Options, new ClayTextOptions { Label = "Текст" })).Markup);
        result.Append(ctx.Render<ClaySelect<Choice, int?>>(a => a
            .Add(x => x.Options, new ClaySelectOptions { Label = "Список" })
            .Add(x => x.Items, [item]).Add(x => x.TextSelector, value => value.Name)
            .Add(x => x.ValueSelector, value => value.Id)).Markup);
        result.Append("</div>");
        result.Append("<div data-case='toolbar' data-state='button'>");
        result.Append(ctx.Render<ClayToolbarButton>(a => a.Add(x => x.Options, new ClayToolbarButtonOptions { Text = "Действие" })).Markup);
        result.Append("</div>");
        result.Append("<div class='clay-field'><div class='clay-field-control'><div class='mud-input-control'><div class='mud-input-control-helper-container px-2' data-validation-container><div class='mud-input-helper-text mud-input-error' data-validation='mud'>Заполните поле</div></div></div></div></div>");
        result.Append("<div class='clay-select-validation' data-validation='select'>Выберите значение</div>");
        result.Append("<div class='clay-field-change' data-clay-field-changed><div class='clay-collection-field' data-collection-probe>");
        result.Append("<div class='clay-field-change' data-clean-field>");
        result.Append(ctx.Render<ClayNumber>(a => a.Add(x => x.Value, 1m)).Markup);
        result.Append("</div><div class='clay-field-change' data-clay-field-changed data-dirty-field>");
        result.Append(ctx.Render<ClayNumber>(a => a.Add(x => x.Value, 2m)).Markup);
        result.Append("</div></div></div></main>");
        return result.ToString();
    }

    private static async Task<Dictionary<string, string>> ReadChromeAsync(string chrome, IReadOnlyList<string> files)
    {
        var profile = Path.Combine(Path.GetTempPath(), "clay-fields-" + Guid.NewGuid().ToString("N"));
        var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
        foreach (var option in new[] { "--headless=new", "--disable-background-networking", "--no-first-run",
            "--disable-gpu", "--remote-debugging-port=0", "--remote-debugging-address=127.0.0.1",
            "--user-data-dir=" + profile, "about:blank" })
            start.ArgumentList.Add(option);
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            var portFile = Path.Combine(profile, "DevToolsActivePort");
            var port = 0;
            while (port == 0)
            {
                try
                {
                    if (File.Exists(portFile))
                        int.TryParse((await File.ReadAllLinesAsync(portFile, deadline.Token)).FirstOrDefault(), out port);
                }
                catch (IOException) { }
                if (port == 0)
                    await Task.Delay(50, deadline.Token);
            }
            using var http = new HttpClient();
            string? socket = null;
            while (socket is null)
            {
                using var pages = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/json/list", deadline.Token));
                foreach (var page in pages.RootElement.EnumerateArray())
                    if (page.GetProperty("type").GetString() == "page" && page.GetProperty("url").GetString() == "about:blank")
                        socket = page.GetProperty("webSocketDebuggerUrl").GetString();
                if (socket is null)
                    await Task.Delay(50, deadline.Token);
            }
            using var client = new ClientWebSocket();
            var messageId = 0;
            var buffer = new byte[8192];
            await client.ConnectAsync(new Uri(socket), deadline.Token);
            var results = new Dictionary<string, string>();
            foreach (var file in files)
            {
                await SendCommandAsync("Page.navigate", new { url = new Uri(file).AbsoluteUri });
                while (true)
                {
                    var evaluated = await SendCommandAsync("Runtime.evaluate", new
                    {
                        expression = """location.href === EXPECTED && typeof window.runFixture === "function" || window.fixtureError || null"""
                            .Replace("EXPECTED", JsonSerializer.Serialize(new Uri(file).AbsoluteUri), StringComparison.Ordinal),
                        returnByValue = true,
                    });
                    if (evaluated.GetProperty("result").TryGetProperty("value", out var value) &&
                        value.ValueKind == JsonValueKind.True)
                    {
                        await SendCommandAsync("Input.dispatchKeyEvent", new
                        {
                            type = "keyDown", key = "Tab", code = "Tab", windowsVirtualKeyCode = 9, nativeVirtualKeyCode = 9,
                        });
                        await SendCommandAsync("Input.dispatchKeyEvent", new
                        {
                            type = "keyUp", key = "Tab", code = "Tab", windowsVirtualKeyCode = 9, nativeVirtualKeyCode = 9,
                        });
                        var probed = await SendCommandAsync("Runtime.evaluate", new
                        {
                            expression = "window.runFixture()", returnByValue = true,
                        });
                        results.Add(file, probed.GetProperty("result").GetProperty("value").GetString()!);
                        break;
                    }
                    await Task.Delay(50, deadline.Token);
                }
            }
            return results;

            async Task<JsonElement> SendCommandAsync(string method, object parameters)
            {
                var id = ++messageId;
                var request = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters });
                await client.SendAsync(new ArraySegment<byte>(request), WebSocketMessageType.Text, true, deadline.Token);
                while (true)
                {
                    using var message = new MemoryStream();
                    WebSocketReceiveResult part;
                    do
                    {
                        part = await client.ReceiveAsync(new ArraySegment<byte>(buffer), deadline.Token);
                        if (part.MessageType == WebSocketMessageType.Close)
                            throw new InvalidOperationException("Chrome closed the fixture connection.");
                        message.Write(buffer, 0, part.Count);
                    } while (!part.EndOfMessage);
                    using var response = JsonDocument.Parse(message.ToArray());
                    if (!response.RootElement.TryGetProperty("id", out var replyId) || replyId.GetInt32() != id)
                        continue;
                    if (response.RootElement.TryGetProperty("error", out var error))
                        throw new InvalidOperationException($"{method}: {error}");
                    return response.RootElement.GetProperty("result").Clone();
                }
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
            if (Directory.Exists(profile))
            {
                var resolved = Path.GetFullPath(profile);
                Assert.StartsWith(Path.Combine(Path.GetTempPath(), "clay-fields-"), resolved, StringComparison.OrdinalIgnoreCase);
                try { Directory.Delete(resolved, recursive: true); }
                catch (IOException) { }
            }
        }
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Clayzor.sln")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Clayzor.sln");
    }

    private static string FindMudCss()
    {
        var dependencies = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Clayzor.Lib.Web.Controls.Tests.deps.json")));
        var library = dependencies.RootElement.GetProperty("libraries").EnumerateObject()
            .Single(item => item.Name.StartsWith("MudBlazor/", StringComparison.Ordinal)).Value;
        var cached = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        return File.ReadAllText(Path.Combine(cached, library.GetProperty("path").GetString()!, "staticwebassets", "MudBlazor.min.css"));
    }

    private sealed record Choice(int Id, string Name) : ILookupEntity;

    private const string Probe = """
        <script>
        window.addEventListener("error", event => window.fixtureError = event.message);
        window.runFixture = () => {
        const samples = [], errors = [];
        function rgb(value) { return (value.match(/[\d.]+/g) || []).map(Number); }
        function luminance(value) {
            const [r,g,b] = rgb(value).slice(0,3).map(channel => {
                const unit = channel/255;
                return unit < .04045 ? unit/12.92 : ((unit+.055)/1.055) ** 2.4;
            });
            return .2126*r + .7152*g + .0722*b;
        }
        function background(element) {
            for (let node=element; node; node=node.parentElement) {
                const color=getComputedStyle(node).backgroundColor;
                const channels=rgb(color);
                if (channels.length === 3 || channels[3] > 0) return color;
            }
            return "rgb(255, 255, 255)";
        }
        for (const tile of document.querySelectorAll("[data-case]")) {
            const {case: family,state} = tile.dataset;
            const input = tile.querySelector("textarea,input:not([type=hidden]),[role=combobox][tabindex],button");
            if (!input) { errors.push(family + " " + state + ": no input"); continue; }
            const field = input.closest(".mud-input") || input;
            const bg = background(field);
            const expectedYellow = state === "empty" || state === "cleared";
            const yellow = rgb(bg).join(",") === "255,255,153";
            if (expectedYellow !== yellow) errors.push(family + " " + state + ": background " + bg);
            const value = input.value ?? input.textContent.trim();
            if (state === "filled" && !value) errors.push(family + ": no displayed value");
            if (["text","textbox","textarea","native-textarea","number","dropdown","select"].includes(family) &&
                getComputedStyle(input).paddingLeft !== "14px")
                errors.push(family + " " + state + ": text padding " + getComputedStyle(input).paddingLeft);
            const focusTargets = ["empty","filled","cleared","button"].includes(state);
            const selectTextInset = family === "select"
                ? parseFloat(getComputedStyle(input).paddingLeft) + parseFloat(getComputedStyle(input).borderLeftWidth) : 0;
            let outline, contrast, keyboardVisible, focusWidth;
            if (focusTargets) {
                input.focus();
                if (family === "select") {
                    const focusedInset = parseFloat(getComputedStyle(input).paddingLeft) + parseFloat(getComputedStyle(input).borderLeftWidth);
                    if (focusedInset !== selectTextInset)
                        errors.push(family + " " + state + ": text shifts on focus " + selectTextInset + "/" + focusedInset);
                }
                keyboardVisible = input.matches(":focus-visible");
                const outlines = [field,input].map(item => getComputedStyle(item))
                    .filter(item => item.outlineStyle !== "none" && parseFloat(item.outlineWidth) > 0);
                const border = family === "select" ? input : field.querySelector(".mud-input-outlined-border");
                const borderStyle = border ? getComputedStyle(border) : null;
                const style = outlines[0] ??
                    (borderStyle && parseFloat(borderStyle.borderTopWidth) >= 2 ? borderStyle : null);
                const hasOutline = style && style.outlineStyle !== "none";
                outline = hasOutline ? style.outlineColor : style?.borderTopColor;
                focusWidth = hasOutline ? parseFloat(style.outlineWidth) : parseFloat(style?.borderTopWidth ?? "0");
                const outlineLum = outline ? luminance(outline) : 0;
                const fillLum = luminance(bg);
                contrast = outline ? (Math.max(outlineLum,fillLum)+.05)/(Math.min(outlineLum,fillLum)+.05) : 0;
                if (!keyboardVisible || contrast < 3 || focusWidth !== 2)
                    errors.push(family + " " + state + ": focus " + outline + " / " + contrast + " / " + focusWidth + "px");
                if (family !== "toolbar" && outlines.length > 0)
                    errors.push(family + " " + state + ": unexpected additional focus outline");
                if (family === "select" && getComputedStyle(input).boxShadow !== "none")
                    errors.push(family + " " + state + ": unexpected additional focus shadow");
            }
            samples.push({family,state,value,bg,keyboardVisible,outline,contrast,focusWidth});
        }
        const leftField = document.querySelector("[data-left-field] .clay-field--left");
        const leftColumns = leftField ? getComputedStyle(leftField).gridTemplateColumns.split(" ").filter(Boolean) : [];
        if (leftColumns.length !== 2) errors.push("left field: label and input are not in two columns");
        const alignmentRoot = document.querySelector("[data-alignment-field]");
        const alignmentInputs = alignmentRoot ? [...alignmentRoot.querySelectorAll("input")].map(e => e.getBoundingClientRect().top) : [];
        const alignmentLabels = alignmentRoot ? [...alignmentRoot.querySelectorAll(".clay-field-label")].map(e => e.getBoundingClientRect().top) : [];
        if (alignmentInputs.length !== 2 || alignmentLabels.length !== 2 ||
            Math.abs(alignmentInputs[0] - alignmentInputs[1]) > .1 ||
            Math.abs(alignmentLabels[0] - alignmentLabels[1]) > .1)
            errors.push("alignment: external labels and inputs are not level");
        const validationStyles = [...document.querySelectorAll("[data-validation]")].map(element => {
            const style = getComputedStyle(element);
            return {fontSize:style.fontSize,lineHeight:style.lineHeight,fontWeight:style.fontWeight,color:style.color};
        });
        if (validationStyles.length !== 2 || validationStyles.some(style =>
            style.fontSize !== "13px" || style.lineHeight !== "16.25px" || style.fontWeight !== "400" ||
            style.color !== validationStyles[0].color)) {
            errors.push("validation: typography differs " + JSON.stringify(validationStyles));
        }
        const validationContainer = document.querySelector("[data-validation-container]");
        const containerStyle = validationContainer ? getComputedStyle(validationContainer) : null;
        if (!containerStyle || containerStyle.marginTop !== "0px" || containerStyle.paddingInlineStart !== "0px")
            errors.push("validation: Mud helper container adds a second offset");
        const collection = document.querySelector("[data-collection-probe]");
        const collectionOutline = getComputedStyle(collection).outlineStyle;
        const childBorder = name => getComputedStyle(
            collection.querySelector("[" + name + "] .mud-input-outlined"), "::after").borderTopStyle;
        if (collectionOutline !== "dashed" || childBorder("data-clean-field") === "dashed" ||
            childBorder("data-dirty-field") !== "dashed") {
            errors.push("collection: outline or individual field indicator differs from expected");
        }
        const result = document.createElement("pre");
        result.id = "result";
        result.textContent = JSON.stringify({browser:navigator.userAgent,samples,errors},null,2);
        document.body.replaceChildren(result);
        return result.textContent;
        };
        </script>
        """;
}

public sealed class ChromeFixtureFactAttribute : FactAttribute
{
    public ChromeFixtureFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CLAYZOR_BROWSER")))
            Skip = "Set CLAYZOR_BROWSER to the installed Google Chrome executable.";
    }
}
