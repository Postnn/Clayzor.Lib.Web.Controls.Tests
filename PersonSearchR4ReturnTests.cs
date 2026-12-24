using System.Text.Json;
using Bunit;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using PersonHome = Kesco.App.Web.Persons.Components.Pages.Home;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Изолирует изменение одного параметра адресата при неизменных фильтре и ID.</summary>
public sealed class PersonSearchR4ReturnTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>Старый выбор молчит, а новый использует ровно один изменённый параметр входа.</summary>
    [Theory]
    [InlineData("callbackKey", "mvc")]
    [InlineData("callbackUrl", "legacy")]
    [InlineData("clid", "mvc")]
    [InlineData("control", "mvc")]
    public async Task SingleAddressParameterChangeSuppressesOldAndReturnsNewChoice(string change, string mode)
    {
        var oldAddress = Address(change, mode, false, out _, out _, out _, out _);
        var newAddress = Address(change, mode, true, out var callback, out var control, out var key, out _);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var guard = new ReleaseGuard(release);
        var check = new ScriptEntry { Scalar = 1, Started = started, Release = release, IgnoreCancellation = true };
        await using var ctx = PersonSearchFormTests.RenderPageWithPageSize(oldAddress,
            out var page, out var persons, out _, 30, false, 2,
            PersonSearchR4PageSearch.Page(1, (7, "Строка А")), check,
            PersonSearchR4PageSearch.Page(1, (7, "Строка Б")), new ScriptEntry { Scalar = 1 });
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(true);
        page.WaitForAssertion(() => Assert.Contains("Строка А", page.Markup));
        var button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        Task? oldReturn = null;
        await button.InvokeAsync(() => { oldReturn = button.Instance.OnClick.InvokeAsync(); });
        await started.Task.WaitAsync(Wait);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(() => navigation.NavigateTo(newAddress));
        await page.InvokeAsync(() => page.Instance.SetParametersAsync(ParameterView.Empty));
        release.TrySetResult();
        await oldReturn!.WaitAsync(Wait);
        page.WaitForAssertion(() => Assert.Contains("Строка Б", page.Markup));

        Assert.Empty(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        button = page.FindComponents<ClayButton>().Single(item => item.Instance.Text == "Выбрать");
        Assert.False(button.Instance.Disabled);
        await button.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());
        var call = Assert.Single(ctx.JSInterop.Invocations["clayDialogResult.finish"]);
        Assert.Equal(new Uri(new Uri("http://localhost/"), callback).AbsoluteUri, call.Arguments[0]);
        Assert.Equal(control, call.Arguments[1]);
        Assert.Equal(key, call.Arguments[2]);
        Assert.Equal(false, call.Arguments[3]);
        var json = JsonSerializer.Serialize(call.Arguments[4]);
        if (mode == "mvc")
        {
            using var value = JsonDocument.Parse(json);
            Assert.Equal("7", value.RootElement[0].GetProperty("value").GetString());
            Assert.Equal("Строка Б", value.RootElement[0].GetProperty("label").GetString());
        }
        else Assert.Equal("7\u001fСтрока Б", JsonSerializer.Deserialize<string>(json));
        Assert.Empty(ctx.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
        Assert.All(persons.ParameterLog, parameters => Assert.Equal("А", parameters["Search"]));
    }

    private static string Address(string change, string mode, bool replacement,
        out string callback, out string control, out string key, out int clid)
    {
        callback = change == "callbackUrl" && replacement ? "/Persons/DialogResult.ashx" : "DialogResult.ashx";
        control = mode == "mvc" ? change == "control" ? replacement ? "newControl" : "oldControl" : "sameControl" : "sameControl";
        key = change == "callbackKey" ? replacement ? "newKey" : "oldKey" : "sameKey";
        clid = change == "clid" ? replacement ? 21 : 20 : 20;
        var modeQuery = mode == "mvc" ? $"mvc=1&control={control}&" : "";
        var callbackQuery = mode == "legacy" ? $"{callback}%3Fcontrol%3D{control}" : callback;
        if (mode == "legacy") callback = $"{callback}?control={control}";
        return $"http://localhost/Persons/Search.aspx?return=1&{modeQuery}callbackKey={key}&callbackUrl={callbackQuery}&Search=А&clid={clid}";
    }

    private sealed class ReleaseGuard(TaskCompletionSource release) : IDisposable
    {
        public void Dispose() => release.TrySetResult();
    }
}

internal static class PersonSearchR4PageSearch
{
    internal static ScriptEntry Page(int total, params (int Id, string Name)[] items) => new()
    {
        ReaderFactory = () =>
        {
            var count = new System.Data.DataTable();
            count.Columns.Add("Total", typeof(int));
            count.Rows.Add(total);
            var rows = new System.Data.DataTable();
            rows.Columns.Add("КодЛица", typeof(int));
            rows.Columns.Add("Кличка", typeof(string));
            rows.Columns.Add("ИНН", typeof(string));
            foreach (var item in items) rows.Rows.Add(item.Id, item.Name, null);
            return new System.Data.DataTableReader([count, rows]);
        }
    };
}
