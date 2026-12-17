using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.TerritorialEntity;
using Kesco.App.Web.Inventory.Components.Pages.TerritorialEntity;
using Microsoft.AspNetCore.WebUtilities;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed class TerritorialEntityTests
{
    [Theory]
    [InlineData("1,2.3", 123)]
    [InlineData("1\u00a0234", 1234)]
    [InlineData("", null)]
    public void ClassificationRemovesLegacySeparatorsWithoutParsingADecimal(string text, int? expected)
    {
        Assert.True(TerritorialEntityRules.TryParseCountryClassification(text, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("2147483648")]
    [InlineData(".")]
    public void InvalidClassificationRemainsAnError(string text) =>
        Assert.False(TerritorialEntityRules.TryParseCountryClassification(text, out _));

    [Fact]
    public void RootScopeUsesSuppliedPriorityAndNeverWidensInvalidExplicitInput()
    {
        Assert.True(TerritorialEntityRoutes.TryRoots("10,1,10", "8", "9", out var roots));
        Assert.Equal([1, 10], roots);
        Assert.True(TerritorialEntityRoutes.TryRoots(null, "8", "9", out roots));
        Assert.Equal([8], roots);
        Assert.False(TerritorialEntityRoutes.TryRoots("bad,10", "8", "9", out _));
        Assert.False(TerritorialEntityRoutes.TryRoots("0", null, null, out _));
        Assert.False(TerritorialEntityRoutes.TryRoots(null, "1,2", null, out _));
        Assert.True(TerritorialEntityRoutes.TryRoots(null, null, null, out roots));
        Assert.Null(roots);
    }

    [Fact]
    public void GridLinksUseConfirmedFixedMetadataAndForcedContext()
    {
        static Dictionary<string, Microsoft.Extensions.Primitives.StringValues> Args(string url) =>
            QueryHelpers.ParseQuery(url[url.IndexOf('?')..]);
        var territory = Args(TerritorialEntityRoutes.Grid(Запросы.Территории, 17));
        Assert.Equal("1030", territory["id"].ToString());
        Assert.Equal("eq~17", territory["Parent"].ToString());
        Assert.False(territory.ContainsKey("CLID"));
        var phone = Args(TerritorialEntityRoutes.Grid(Запросы.Телефонные_коды, 17, TerritorialEntityRoutes.PhoneListContext));
        Assert.Equal("9993", phone["id"].ToString());
        Assert.Equal("eq~17", phone["areaid"].ToString());
        Assert.Equal("85", phone["CLID"].ToString());
    }

    [Fact]
    public void PhoneGridUsesParentDynamicContext()
    {
        var form = new TerritorialEntityForm();
        var type = typeof(TerritorialEntityForm);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        type.GetField("_id", flags)!.SetValue(form, 284);

        type.GetMethod("ApplyTypes", flags)!.Invoke(form, [Array.Empty<TerritorialEntityOption>()]);
        var options = (Clayzor.Lib.Web.Controls.Components.Grid.ClayGridOptions)type
            .GetField("_phoneGridOptions", flags)!.GetValue(form)!;

        Assert.True(options.Dynamic);
        Assert.Equal(9993, options.DynamicGridId);
        Assert.Equal("КодТерритории", options.DynamicContext!.Column);
        Assert.Equal(284, options.DynamicContext.Value);
        Assert.Equal("areaid", options.DynamicContext.CreateParameter);
        Assert.False(options.AutoHeight);
        Assert.True(options.FillAvailableHeight);
        Assert.True(options.RegisterChildRefresh);
    }

    [Fact]
    public void PhoneFieldsUseSharedCompactTextControls()
    {
        var form = new PhoneCodeEntityForm();
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        static Clayzor.Lib.Web.Controls.Components.Form.ClayTextOptions Options(object form, string name, System.Reflection.BindingFlags flags) =>
            Assert.IsType<Clayzor.Lib.Web.Controls.Components.Form.ClayTextOptions>(form.GetType().GetField(name, flags)!.GetValue(form));

        Assert.Equal("territorial-field-phone", Options(form, "_codeOptions", flags).Class);
        Assert.Equal("territorial-field-phone", Options(form, "_lengthOptions", flags).Class);
        Assert.Null(Options(form, "_commentOptions", flags).Class);
    }

    [Theory]
    [InlineData("http://localhost:5650", true)]
    [InlineData("*", false)]
    [InlineData("http://localhost:5651", false)]
    [InlineData("http://localhost:5650/other", false)]
    public void SelectionCallbackRequiresExactApplicationOrigin(string origin, bool expected)
    {
        Assert.Equal(expected, TerritorialEntityRoutes.IsAllowedReturn(Guid.NewGuid().ToString("N"), origin, "http://localhost:5650/", new Microsoft.Extensions.Configuration.ConfigurationManager { ["ClaySelect:RestrictReturnOrigins"] = "true" }));
    }

    [Fact]
    public void DraftRootSelectorIsExplicitAndUniquePerCard()
    {
        var territory = new TerritorialEntityForm();
        var phone = new PhoneCodeEntityForm();
        static string Selector(object card) => (string)card.GetType().BaseType!
            .GetProperty("DraftRootSelector", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(card)!;
        static string RootClass(object card) => ((Clayzor.Lib.Web.Controls.Components.Form.ClayEntityFormOptions)card.GetType().BaseType!
            .GetProperty("FormOptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(card)!).Class!;

        var territorySelector = Selector(territory);
        var phoneSelector = Selector(phone);
        Assert.StartsWith(".territory-draft-", territorySelector);
        Assert.StartsWith(".territory-draft-", phoneSelector);
        Assert.NotEqual(territorySelector, phoneSelector);
        Assert.Equal(territorySelector[1..], RootClass(territory));
        Assert.Equal(phoneSelector[1..], RootClass(phone));
    }

    [Fact]
    public async Task RootReadIsParameterizedAndDistinguishesSqlErrorFromAnEmptyLevel()
    {
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(), Script.Error(new InvalidOperationException("read failed"))]));
        using var db = new DbManager("Server=test", null, () => connection);
        Assert.Empty(await TerritorialEntityData.ReadTreeLevelAsync(db, 47, [10, 12]));
        Assert.Contains("r.L<=t.L AND t.R<=r.R", connection.CommandLog[0]);
        Assert.Equal(47, connection.ParameterLog[0]["ParentId"]);
        Assert.True((bool)connection.ParameterLog[0]["Restricted"]!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => TerritorialEntityData.ReadTreeLevelAsync(db, null, null));
    }
}
