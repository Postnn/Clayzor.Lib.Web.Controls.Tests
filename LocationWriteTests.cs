using Clayzor.Lib.Entities;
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

    /// <summary>Reorder не добавляет locking hint, конфликтующий с представлением расположений.</summary>
    [Fact]
    public void ReorderSql_DoesNotConflictWithViewLockHints()
    {
        Assert.DoesNotContain("HOLDLOCK", SQLQueries.UPDATE_LocationOrder, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("@OldL", SQLQueries.UPDATE_LocationOrder);
        Assert.Contains("@NewL", SQLQueries.UPDATE_LocationOrder);
    }

    /// <summary>Рабочее место без розетки не перемещается, остальные случаи допустимы.</summary>
    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(0, 0, true)]
    [InlineData(3, 0, true)]
    public void Move_WorkplaceRequiresSocket(int workPlace, int socketCount, bool allowed)
    {
        var error = Record.Exception(() => LocationMoveRules.RequireWorkplaceSocket(workPlace, socketCount));
        Assert.Equal(allowed, error is null);
        if (!allowed) Assert.Contains("должна быть розетка", error!.Message);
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
