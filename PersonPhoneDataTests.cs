using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P35: международные форматы, ведущие нули, лимиты и устаревшие стадии.</summary>
public sealed class PersonPhoneDataTests
{
    /// <summary>Один номер в форматах +, 810 и 00 даёт одинаковые коды и локальный номер с нулями.</summary>
    [Theory]
    [InlineData("+7 (495) 001-23-45")]
    [InlineData("810 7 (495) 001-23-45")]
    [InlineData("007 (495) 001-23-45")]
    public async Task InternationalFormatsPreserveLeadingZeros(string input)
    {
        var connection = new ScriptedConnection(new([Area()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var result = await PersonPhoneData.NormalizeAsync(db, new("", "", input) { Extension = "001" });
        Assert.Equal("7", result.CountryCode);
        Assert.Equal("495", result.CityCode);
        Assert.Equal("0012345", result.Number);
        Assert.Equal("001", result.Extension);
        Assert.Equal("RU", result.Direction);
    }

    /// <summary>Пустой и локальный номер без справочного совпадения не требуют числового преобразования.</summary>
    [Fact]
    public async Task EmptyAndLocalNumbersRemainStrings()
    {
        var connection = new ScriptedConnection(new([Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var empty = await PersonPhoneData.NormalizeAsync(db, new("", "", " — "));
        Assert.Equal("", empty.Number);
        var local = await PersonPhoneData.NormalizeAsync(db, new("", "", "01-23"));
        Assert.Equal("0123", local.Number);
        Assert.Equal("", local.CountryCode);
        Assert.Single(connection.CommandLog);
    }

    /// <summary>PE-023: отдельный город 495 не дублируется в местном номере.</summary>
    [Fact]
    public async Task ExistingCityCodeIsNotDuplicatedInLocalNumber()
    {
        var connection = new ScriptedConnection(new(), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var result = await PersonPhoneData.NormalizeAsync(db, new("", "495", "495001"));
        Assert.Equal("001", result.Number);
        Assert.Equal("495", result.CityCode);
        Assert.Empty(connection.CommandLog);
    }

    /// <summary>Код страны из семи цифр и превышения 6/6/40/10 отклоняются.</summary>
    [Fact]
    public void PhoneLimitsIncludeSevenDigitCountryCode()
    {
        var parts = new PersonPhoneParts("1234567", new string('1', 7), new string('2', 41))
        { Extension = new string('3', 11) };
        var errors = PersonPhoneData.Validate(parts);
        Assert.Equal(4, errors.Count);
        Assert.Contains(errors, error => error.Contains("6"));
        Assert.Contains(errors, error => error.Contains("40"));
        Assert.Contains(errors, error => error.Contains("10"));
    }

    /// <summary>Смена страны отклоняет старый результат; последний добавочный входит в итог, быстрое сохранение ждёт актуальную стадию.</summary>
    [Fact]
    public void NormalizationSessionRejectsStaleAndKeepsLatestExtension()
    {
        var session = new PersonPhoneNormalizationSession();
        var old = session.Begin(new("7", "495", "123"));
        var current = session.Begin(new("1", "212", "001") { Extension = "09", Corporative = "777" });
        Assert.Null(session.Apply(old, new("7", "495", "123")));
        Assert.False(session.CanSave(old.Version));
        var applied = session.Apply(current, new("1", "212", "001") { Extension = "old" });
        Assert.Equal("09", applied!.Extension);
        Assert.Equal("777", applied.Corporative);
        Assert.True(session.CanSave(current.Version));
    }

    private static ScriptEntry Area() => Script.Rows(Script.Row(("Direction", "RU"), ("CountryCode", "7"),
        ("CityCode", "495"), ("CityCodeLength", 3), ("TerritoryName", "Москва")));
}
