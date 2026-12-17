using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using MudBlazor.Extensions;
using System.Reflection;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет результат legacy-совместимого окна ресурса перед передачей в ClaySelect.</summary>
public sealed class ModelResourceExternalLookupTests
{
    /// <summary>Проверка ресурса не меняет модель и не принимает отсутствующий или устаревший результат.</summary>
    [Theory]
    [InlineData("current")]
    [InlineData("missing")]
    [InlineData("read-failure")]
    [InlineData("stale")]
    [InlineData("cancel")]
    [InlineData("actor-changed")]
    [InlineData("outside-root")]
    [InlineData("two-roots")]
    [InlineData("outside-both")]
    public async Task LegacyResourceReturn_IsFreshAndVerifiedBeforePublishing(string outcome)
    {
        DapperColumnMapper.Initialize();
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        await using var search = new ClaySelectAdvancedSearchService(context.JSInterop.JSRuntime);
        var entry = outcome switch
        {
            "missing" or "outside-both" => Script.Rows(),
            "two-roots" => Script.Rows(Script.Row(("Id", 42), ("Name", "Выбранный"), ("TextMatch", true))),
            "outside-root" => Script.Rows(
                Script.Row(("Id", 100), ("Left", 1), ("Right", 2), ("TextMatch", true)),
                Script.Row(("Id", 42), ("Left", 3), ("Right", 4), ("TextMatch", true))),
            "read-failure" => Script.Error(SqlExceptionFactory.Create(53, "resource unavailable")),
            _ => Script.Rows(Script.Row(("КодРесурса", 42), ("РесурсРус", "Подтверждённый ресурс"))),
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([entry]));
        using var source = new ResourceSelectDataSource(new DbManager("Server=test", null, () => connection));
        var page = new ModelEquipmentForm { Id = 7 };
        var model = new EquipmentModel { Id = 7, ResourceId = 12 };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type form = typeof(ModelEquipmentForm);
        void Field(string name, object value) => form.GetField(name, flags)!.SetValue(page, value);
        void Property(string name, object value) => form.GetProperty(name, flags)!.SetValue(page, value);
        Field("_model", model);
        Field("_loaded", true);
        Field("_loading", false);
        Field("_canEdit", true);
        Field("_loadedKey", (7, 0));
        Field("CurrentUser", new Employee { Id = 4 });
        var actorConnection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", outcome == "actor-changed" ? 5 : 4), ("Сотрудник", "Оператор")))
        ]), false);
        using var users = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => actorConnection);
        Property("Db", users);
        Property("Authentication", new TestAuthenticationStateProvider());
        Property("ResourceSource", source);
        Property("AdvancedSearchService", search);
        Property("Configuration", new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_resource_search"] = "http://localhost/resource/search" +
                (outcome == "outside-root" ? "?ResourceRoot=100" : outcome is "two-roots" or "outside-both" ? "?ResourceRoot=100,200" : "") }).Build());

        var pending = (Task<ClaySelectExternalResult<ResourceLookup, int?>?>)form.GetMethod("OpenResourceSearchAsync", flags)!
            .Invoke(page, [new ClaySelectAdvancedSearchContext()])!;
        var open = Assert.Single(context.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var requestId = Assert.IsType<string>(open.Arguments[1]);
        if (outcome == "stale") Field("_loadVersion", 1);
        if (outcome == "cancel") await search.CancelAsync(requestId);
        else
        {
            using var result = JsonDocument.Parse("42");
            await search.CompleteAsync(requestId, result.RootElement.Clone());
        }
        var accepted = await pending.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(12, model.ResourceId);
        if (outcome is "current" or "two-roots") Assert.Equal(42, accepted?.Item?.Id);
        else Assert.Null(accepted);
        Assert.Equal(outcome is "stale" or "cancel" ? 0 : 1, connection.CommandLog.Count);
        if (outcome is "two-roots" or "outside-both")
        {
            Assert.Equal(2, connection.ParameterLog.Single()["RootCount"]);
            Assert.Equal(42, connection.ParameterLog.Single()["Choice"]);
        }
        Assert.Equal(outcome is "missing" or "read-failure" or "outside-root" or "outside-both" or "actor-changed", form.GetField("_validationMessage", flags)!.GetValue(page) is string);
    }
    /// <summary>Фактическая форма Inventory открывает расширенный поиск из ClaySelect и применяет только проверенный ответ.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectionFromRenderedModel(bool accepted)
    {
        DapperColumnMapper.Initialize();
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var actor = Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор")));
        var roles = Script.Rows(Script.Row(("RoleId", 43), ("PersonId", 0)));
        var local = new ScriptedConnection(new([Script.Rows(), actor, roles, actor]), false);
        var selected = Script.Rows(Script.Row(("КодРесурса", 42), ("РесурсРус", "Газ + топливо")));
        var remote = new ScriptedConnection(new([Script.Rows(), selected, selected]), false);
        var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => local);
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(db);
        ctx.Services.AddSingleton(new EquipmentTypeSelectDataSource(db));
        ctx.Services.AddSingleton(new MemoryTypeSelectDataSource(db));
        ctx.Services.AddSingleton(new ResourceSelectDataSource(new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote)));
        ctx.Services.AddSingleton(new ClayDraftService(ctx.JSInterop.JSRuntime,
            new Clayzor.Lib.Web.Settings.ClayDraftSettings { Enabled = false }));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var bridge = new ClaySelectAdvancedSearchService(ctx.JSInterop.JSRuntime);
        ctx.Services.AddSingleton(bridge);
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_resource_search"] = "http://localhost:5023/Search.aspx?clid=32" }).Build());
        var page = ctx.Render<ModelEquipmentForm>();
        page.WaitForAssertion(() => Assert.Single(page.FindComponents<ClaySelect<ResourceLookup, int?>>()), TimeSpan.FromSeconds(5));
        var field = page.FindComponent<ClaySelect<ResourceLookup, int?>>();
        await page.InvokeAsync(() => field.Find(".clay-select-button").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        field.WaitForElement(".clay-select-advanced");
        var waiting = page.InvokeAsync(() => field.Find(".clay-select-advanced").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
        try
        {
            page.WaitForAssertion(() => Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
            var open = Assert.Single(ctx.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
            Assert.StartsWith("http://localhost:5023/Search.aspx?clid=32&search=", Assert.IsType<string>(open.Arguments[0]));
            var key = Assert.IsType<string>(open.Arguments[1]);
            if (accepted)
            {
                using var result = JsonDocument.Parse("42");
                await bridge.CompleteAsync(key, result.RootElement.Clone());
                await bridge.CompleteAsync(key, result.RootElement.Clone());
            }
            else await bridge.CancelAsync(key);
            await waiting.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.Equal(accepted ? 42 : (int?)null, field.Instance.Value);
            if (accepted) Assert.Equal("Газ + топливо", field.Find("input").GetAttribute("value"));
        }
        finally { await bridge.DisposeAsync(); }
    }
}
