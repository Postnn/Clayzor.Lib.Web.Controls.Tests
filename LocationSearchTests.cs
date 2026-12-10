using Clayzor.Lib.Entities.Locations;
using Kesco.App.Web.Locations.Components.Pages.Locations;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Characterization-проверки маршрута, состояния и пагинации Locations Search.</summary>
public sealed class LocationSearchTests
{
    /// <summary>Пустой маршрут не выбирает узел.</summary>
    [Fact]
    public void Target_Empty_IsValidWithoutSelection()
    {
        Assert.True(LocationSearchRoutes.TryTarget(null, null, null, out var target));
        Assert.Equal(new LocationSearchTarget(null, null), target);
    }

    /// <summary>id имеет приоритет над idloc.</summary>
    [Fact]
    public void Target_IdWinsOverLegacyAlias()
    {
        Assert.True(LocationSearchRoutes.TryTarget("4", "1005", null, out var target));
        Assert.Equal(new LocationSearchTarget(4, null), target);
    }

    /// <summary>idloc остаётся совместимым псевдонимом.</summary>
    [Fact]
    public void Target_LegacyAlias_SelectsLocation()
    {
        Assert.True(LocationSearchRoutes.TryTarget(null, "1005", null, out var target));
        Assert.Equal(new LocationSearchTarget(1005, null), target);
    }

    /// <summary>socket=1 трактует id как код розетки.</summary>
    [Fact]
    public void Target_Socket_RequiresResolution()
    {
        Assert.True(LocationSearchRoutes.TryTarget("9011", null, "1", out var target));
        Assert.Equal(new LocationSearchTarget(null, 9011), target);
        Assert.True(target.ResolveSocket);
    }

    /// <summary>Нулевые, отрицательные и нечисловые коды отклоняются.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1x")]
    [InlineData(" 1")]
    public void Target_Invalid_IsRejected(string id)
    {
        Assert.False(LocationSearchRoutes.TryTarget(id, null, null, out _));
    }

    /// <summary>Состояние дерева сохраняет якорь и выбор.</summary>
    [Fact]
    public void ViewState_RoundTripsAnchorAndSelection()
    {
        var state = new LocationViewState(4, 1005);
        Assert.Equal(state, LocationViewState.Read(state.Serialize()));
    }

    /// <summary>Повреждённое состояние не мешает загрузке.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void ViewState_Invalid_ReturnsNull(string? json)
    {
        Assert.Null(LocationViewState.Read(json));
    }

    /// <summary>Черновик Locations отключён конфигурацией без прикладной альтернативной реализации.</summary>
    [Fact]
    public void LocationsDraft_IsDisabledByWebConfig()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Clayzor.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var config = System.Xml.Linq.XDocument.Load(Path.Combine(root.FullName, "src", "Kesco.App.Web.Locations", "web.config"));
        var setting = config.Root?.Element("appSettings")?.Elements("add")
            .SingleOrDefault(item => (string?)item.Attribute("key") == "ClayDraft:Enabled");
        Assert.NotNull(setting);
        Assert.Equal("false", setting.Attribute("value")?.Value);
    }

    /// <summary>Пагинация использует ROW_NUMBER и параметризованные границы.</summary>
    [Fact]
    public void PageSql_UsesSql2008RowNumber()
    {
        var sql = LocationSearchData.BuildPageSql("SELECT 1 AS Id;", "Id");
        Assert.Contains("ROW_NUMBER() OVER (ORDER BY Id)", sql);
        Assert.Contains("@__start", sql);
        Assert.Contains("@__end", sql);
        Assert.DoesNotContain("OFFSET", sql);
        Assert.DoesNotContain("FETCH", sql);
        Assert.DoesNotContain("Id;)", sql);
    }
}
