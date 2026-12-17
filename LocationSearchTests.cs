using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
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

    /// <summary>Явный корневой id=0 открывает дерево без восстановления прежнего выбора.</summary>
    [Fact]
    public void Target_ZeroId_SelectsEmptyRoot()
    {
        Assert.True(LocationSearchRoutes.TryTarget("0", null, null, out var target));
        Assert.Equal(new LocationSearchTarget(0, null), target);
        Assert.False(target.ResolveSocket);
    }

    /// <summary>Нулевой код розетки не является допустимым идентификатором.</summary>
    [Fact]
    public void Target_ZeroSocketId_IsRejected()
    {
        Assert.False(LocationSearchRoutes.TryTarget("0", null, "1", out _));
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
    [InlineData("-1")]
    [InlineData("1x")]
    [InlineData(" 1")]
    public void Target_Invalid_IsRejected(string id)
    {
        Assert.False(LocationSearchRoutes.TryTarget(id, null, null, out _));
    }

    /// <summary>Возврат допускает только подтверждённый requestId и точный origin приложения.</summary>
    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef", "http://localhost:5021", true)]
    [InlineData("0123456789abcdef0123456789abcdef", "http://localhost:5021/", false)]
    [InlineData("0123456789abcdef0123456789abcdef", "https://example.invalid", false)]
    [InlineData("invalid", "http://localhost:5021", false)]
    [InlineData(null, "http://localhost:5021", false)]
    public void Return_ValidatesRequestAndOrigin(string? requestId, string? origin, bool expected)
    {
        Assert.Equal(expected, LocationSearchRoutes.IsAllowedReturn(requestId, origin, "http://localhost:5021/Locations/", new Microsoft.Extensions.Configuration.ConfigurationManager { ["ClaySelect:RestrictReturnOrigins"] = "true" }));
    }

    /// <summary>Служебные расположения не возвращаются, а -1 снимает ограничение WorkPlace.</summary>
    [Theory]
    [InlineData(55, 1, "-1", false)]
    [InlineData(86, 1, "-1", false)]
    [InlineData(199, 3, "-1", true)]
    [InlineData(199, 3, "0,1,2,3,4,5", true)]
    [InlineData(199, 3, "1,2", false)]
    public void Return_EnforcesLocationRules(int id, int workPlace, string condition, bool expected)
    {
        Assert.Equal(expected, LocationSearchRoutes.CanReturnLocation(id, workPlace, condition));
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

    /// <summary>Подключения сохраняют исходный текст и получают ссылки из пакетного словаря.</summary>
    [Fact]
    public void NetworkConnections_PreserveTextAndResolveEquipment()
    {
        var row = new LocationNetworkRow { Id = 10, Connected = "srv1, srv2;missing" };
        var equipment = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [LocationNetworkConnections.Key(10, "SRV1")] = 101,
            [LocationNetworkConnections.Key(10, "srv2")] = 102,
        };

        var parts = LocationNetworkConnections.Parse(row, equipment);

        Assert.Equal(row.Connected, string.Concat(parts.Select(part => part.Text)));
        Assert.Equal(new int?[] { 101, null, 102, null, null }, parts.Select(part => part.EquipmentId).ToArray());
    }

    /// <summary>Характеристика обновляется в текущем узле без замены экземпляра дерева.</summary>
    [Fact]
    public void TreeNode_RawValueUpdatesInPlace()
    {
        var node = new ClayTreeNode { Id = "199" };
        node.SetRawValue("WorkPlace", 3);
        Assert.Equal(3, node.Raw["WorkPlace"]);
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

    /// <summary>Фильтр по значению применяется внутри серверной страницы.</summary>
    [Fact]
    public void PageSql_AppliesValueFilter()
    {
        var sql = LocationSearchData.BuildPageSql("SELECT 1 AS Id;", "Id", "IsIt IN (@p0)");
        Assert.Contains("FROM (SELECT 1 AS Id) _src", sql);
        Assert.Contains("WHERE IsIt IN (@p0)", sql);
    }

    /// <summary>Distinct для фильтра использует TOP и белый список колонок.</summary>
    [Fact]
    public void DistinctValuesSql_UsesTopAndColumn()
    {
        var sql = SQLQueries.SELECT_LocationDistinctValues("SELECT 1 AS IsIt;", "IsIt", null, 103);
        Assert.Contains("DISTINCT TOP (103) _src.[IsIt]", sql);
        Assert.DoesNotContain("OFFSET", sql);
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
