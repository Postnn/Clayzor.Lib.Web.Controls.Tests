using Clayzor.Lib.Entities.Locations;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки пользовательских правил записи расположения.</summary>
public sealed class LocationWriteTests
{
    /// <summary>Допустимое название обрезается по краям.</summary>
    [Fact]
    public void Normalize_TrimsValidName()
    {
        Assert.Equal("CLAY_TEST", LocationNameRules.Normalize("  CLAY_TEST  "));
    }

    /// <summary>Пустое название отклоняется.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_Empty_IsRejected(string? name)
    {
        var error = Assert.Throws<LocationRuleException>(() => LocationNameRules.Normalize(name));
        Assert.Equal("Укажите наименование расположения.", error.Message);
    }

    /// <summary>Ограничение legacy составляет ровно 50 символов.</summary>
    [Fact]
    public void Normalize_EnforcesLegacyMaxLength()
    {
        Assert.Equal(50, LocationNameRules.Normalize(new string('x', 50)).Length);
        var error = Assert.Throws<LocationRuleException>(() => LocationNameRules.Normalize(new string('x', 51)));
        Assert.Equal("Наименование расположения не должно превышать 50 символов.", error.Message);
    }
}
