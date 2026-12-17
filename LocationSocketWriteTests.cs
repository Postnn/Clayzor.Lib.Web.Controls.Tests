using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Locations;
using Kesco.App.Web.Locations.Components.Pages.Locations;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки правил розетки и возврата расположения.</summary>
public sealed class LocationSocketWriteTests
{
    /// <summary>Допустимое имя обрезается по краям.</summary>
    [Fact]
    public void SocketName_TrimsValidName()
    {
        Assert.Equal("CTN_A", LocationSocketRules.NormalizeName("  CTN_A  "));
    }

    /// <summary>Пустое имя и превышение длины БД отклоняются.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345678901")]
    public void SocketName_Invalid_IsRejected(string? name)
    {
        Assert.Throws<LocationRuleException>(() => LocationSocketRules.NormalizeName(name));
    }

    /// <summary>Имя длиной ровно 10 символов допустимо.</summary>
    [Fact]
    public void SocketName_AllowsDatabaseMaximum()
    {
        Assert.Equal(10, LocationSocketRules.NormalizeName("1234567890").Length);
    }

    /// <summary>Snapshot пустого примечания одинаково обрабатывает NULL и пустую строку.</summary>
    [Fact]
    public void UpdateSocket_NullAndEmptyNotesUseSameSnapshotValue()
    {
        Assert.Contains("ISNULL(Примечание,'')=@OriginalNotes", SQLQueries.UPDATE_LocationSocket);
    }

    /// <summary>На руках и на починку запрещены для возврата.</summary>
    [Theory]
    [InlineData((int)Расположения.На_руках)]
    [InlineData((int)Расположения.На_починку)]
    public void ReturnLocation_SpecialLocations_AreRejected(int id)
    {
        Assert.False(LocationSearchRoutes.CanReturnLocation(id, 1, "-1"));
    }

    /// <summary>Список типов рабочих мест применяется точно.</summary>
    [Theory]
    [InlineData(1, "1,2", true)]
    [InlineData(3, "1,2", false)]
    [InlineData(3, "-1", true)]
    [InlineData(3, null, true)]
    public void ReturnLocation_AppliesWorkPlaceCondition(int workPlace, string? condition, bool expected)
    {
        Assert.Equal(expected, LocationSearchRoutes.CanReturnLocation(100, workPlace, condition));
    }

    /// <summary>Callback требует Guid и точный origin.</summary>
    [Fact]
    public void LocalReturn_ValidatesRequestAndOrigin()
    {
        var id = Guid.NewGuid().ToString("N");
        Assert.True(LocationSearchRoutes.IsAllowedReturn(id, "http://localhost:5021", "http://localhost:5021/", new Microsoft.Extensions.Configuration.ConfigurationManager { ["ClaySelect:RestrictReturnOrigins"] = "true" }));
        Assert.False(LocationSearchRoutes.IsAllowedReturn(id, "http://other", "http://localhost:5021/", new Microsoft.Extensions.Configuration.ConfigurationManager { ["ClaySelect:RestrictReturnOrigins"] = "true" }));
        Assert.False(LocationSearchRoutes.IsAllowedReturn("bad", "http://localhost:5021", "http://localhost:5021/", new Microsoft.Extensions.Configuration.ConfigurationManager { ["ClaySelect:RestrictReturnOrigins"] = "true" }));
    }
}
