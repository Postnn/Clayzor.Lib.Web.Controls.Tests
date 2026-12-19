using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет production clayFormHelp.js в реальном Chrome.</summary>
public sealed class ClayFormHelpBrowserTests
{
    /// <summary>F1 выбирает активный модальный диалог и выполняет не более одного действия.</summary>
    [ChromeFixtureFact]
    public async Task F1UsesActiveModalAndIgnoresDuplicateEvents()
    {
        var browser = Environment.GetEnvironmentVariable("CLAYZOR_BROWSER")!;
        var source = await File.ReadAllTextAsync(FindScript());
        var work = Path.Combine(AppContext.BaseDirectory, "clay-help-browser", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var page = Path.Combine(work, "fixture.html");
        var html = $$"""
            <!doctype html><html><head><meta charset="utf-8"></head><body>
            <div id="modal" class="mud-dialog-container"><button id="modalHelp" class="clay-form-help">Модальная</button></div>
            <main class="clay-entity-form"><input id="mainInput"><button id="mainHelp" class="clay-form-help">Основная</button></main>
            <pre id="results"></pre>
            <script>{{source}}</script>
            <script>{{source}}</script>
            <script>
            (()=>{
              const result={passed:false,error:null};
              try {
                window.mainClicks=0; window.modalClicks=0;
                document.getElementById('mainHelp').addEventListener('click',()=>window.mainClicks++);
                document.getElementById('modalHelp').addEventListener('click',()=>window.modalClicks++);
                ClayFormHelp.register(); ClayFormHelp.register();
                const press=(options={})=>{
                  const event=new KeyboardEvent('keydown',{key:'F1',bubbles:true,cancelable:true,...options});
                  if(options.prevented) event.preventDefault();
                  document.dispatchEvent(event);
                };
                press();
                const modalSelected=window.modalClicks===1&&window.mainClicks===0;
                press({repeat:true}); press({prevented:true}); press({altKey:true});
                const duplicatesIgnored=window.modalClicks===1&&window.mainClicks===0;
                document.getElementById('modal').remove();
                document.getElementById('mainInput').focus(); press();
                const mainSelected=window.mainClicks===1&&window.modalClicks===1;
                const empty=document.createElement('div'); empty.className='mud-dialog-container'; empty.id='emptyModal';
                document.body.appendChild(empty); press();
                const noForeignFallback=window.mainClicks===1&&window.modalClicks===1;
                result.passed=modalSelected&&duplicatesIgnored&&mainSelected&&noForeignFallback;
                result.details={modalSelected,duplicatesIgnored,mainSelected,noForeignFallback};
              } catch(error) { result.error=String(error?.stack||error); }
              document.getElementById('results').textContent=JSON.stringify(result);
            })();
            </script></body></html>
            """;
        await File.WriteAllTextAsync(page, html);
        var profile = Path.Combine(work, "profile");
        var start = new ProcessStartInfo(browser) { UseShellExecute = false };
        foreach (var argument in new[] { "--headless=new", "--disable-gpu", "--disable-background-networking",
                     "--no-first-run", "--remote-debugging-port=0", "--remote-allow-origins=*" })
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add($"--user-data-dir={profile}");
        start.ArgumentList.Add(new Uri(page).AbsoluteUri);
        var port = 0;
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Chrome не запущен.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            port = await WaitForPortAsync(profile, timeout.Token);
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            using var pages = JsonDocument.Parse(await http.GetStringAsync("/json/list", timeout.Token));
            var socket = pages.RootElement.EnumerateArray().First(item => item.GetProperty("type").GetString() == "page" &&
                item.GetProperty("url").GetString()?.Contains("fixture.html", StringComparison.Ordinal) == true)
                .GetProperty("webSocketDebuggerUrl").GetString()!;
            using var client = new ClientWebSocket();
            await client.ConnectAsync(new Uri(socket), timeout.Token);
            for (var attempt = 0; attempt < 100; attempt++)
            {
                using var response = await InvokeAsync(client, attempt + 1, "Runtime.evaluate",
                    new { expression = "document.getElementById('results')?.textContent || ''", returnByValue = true }, timeout.Token);
                var value = response.RootElement.GetProperty("result").GetProperty("result").GetProperty("value").GetString();
                if (!string.IsNullOrEmpty(value))
                {
                    using var result = JsonDocument.Parse(value);
                    Assert.True(result.RootElement.GetProperty("passed").GetBoolean(), value);
                    return;
                }
                await Task.Delay(50, timeout.Token);
            }
            throw new TimeoutException("Браузерный сценарий F1 не завершился.");
        }
        finally
        {
            if (port > 0) await CloseBrowserAsync(port);
            try { Directory.Delete(work, recursive: true); } catch (IOException) { }
        }
    }

    private static string FindScript()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "js", "clayFormHelp.js");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("clayFormHelp.js");
    }

    private static async Task<int> WaitForPortAsync(string profile, CancellationToken token)
    {
        var path = Path.Combine(profile, "DevToolsActivePort");
        for (var attempt = 0; attempt < 300; attempt++)
        {
            try
            {
                if (File.Exists(path) && int.TryParse((await File.ReadAllLinesAsync(path, token)).FirstOrDefault(), out var port))
                    return port;
            }
            catch (IOException) { }
            await Task.Delay(50, token);
        }
        throw new TimeoutException("Chrome не открыл DevTools.");
    }

    private static async Task<JsonDocument> InvokeAsync(ClientWebSocket client, int id, string method, object parameters,
        CancellationToken token)
    {
        var request = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters });
        await client.SendAsync(new ArraySegment<byte>(request), WebSocketMessageType.Text, true, token);
        var buffer = new byte[65536];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult part;
            do
            {
                part = await client.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                if (part.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("Chrome закрыл соединение.");
                message.Write(buffer, 0, part.Count);
            } while (!part.EndOfMessage);
            var document = JsonDocument.Parse(message.ToArray());
            if (document.RootElement.TryGetProperty("id", out var responseId) && responseId.GetInt32() == id) return document;
            document.Dispose();
        }
    }

    private static async Task CloseBrowserAsync(int port)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            using var version = JsonDocument.Parse(await http.GetStringAsync("/json/version", timeout.Token));
            using var client = new ClientWebSocket();
            await client.ConnectAsync(new Uri(version.RootElement.GetProperty("webSocketDebuggerUrl").GetString()!), timeout.Token);
            using var response = await InvokeAsync(client, 1, "Browser.close", new { }, timeout.Token);
        }
        catch (Exception error) when (error is HttpRequestException or WebSocketException or OperationCanceledException
            or InvalidOperationException or JsonException or IOException) { }
    }
}
