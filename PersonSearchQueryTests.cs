using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет единый контракт sp_Лица_Поиск и строгие даты.</summary>
public class PersonSearchQueryTests
{
    /// <summary>Битовые флаги не суммируются, а AllBProject=0 и пробел сохраняют смысл.</summary>
    [Fact]
    public void MasksAndSpecialValuesKeepLegacyMeaning()
    {
        var query = new PersonSearchQuery
        {
            WhereSearch = 1, PersonType = 1 | 2, PersonCheck = 1 | 1,
            AllBusinessProject = 0, Themes = [], ResponsibleEmployees = [4, 4, 8]
        };
        var parameters = query.ToParameters();
        Assert.Equal(1, parameters.Get<int>("PersonWhereSearch"));
        Assert.Equal(3, parameters.Get<int>("PersonType"));
        Assert.Equal(1, parameters.Get<int>("PersonCheck"));
        Assert.Equal(0, parameters.Get<int>("PersonAllBProject"));
        Assert.Equal(" ", parameters.Get<string>("PersonThemes"));
        Assert.Equal("4,8", parameters.Get<string>("PersonUsers"));
        Assert.Null(parameters.Get<int?>("PersonSelectTop"));
        Assert.Equal(parameters.Get<int?>("PersonAllBProject"), (query with { AllBusinessProject = 1 }).ToParameters().Get<int?>("PersonAllBProject") - 1);
    }

    /// <summary>Одинаковые входы дают одинаковые параметры и при первом, и при повторном поиске.</summary>
    [Fact]
    public void InitialAndRepeatedSearchAreStable()
    {
        var query = new PersonSearchQuery
        {
            Search = "ООО \"Ромашка\" & Ко", WhereSearch = 7, PersonType = 7,
            AllBusinessProject = 1, Themes = [3], ResponsibleEmployees = [], ValidAt = new DateTime(2026, 1, 15)
        };
        var first = query.ToParameters();
        var second = query.ToParameters();
        foreach (var name in first.ParameterNames) Assert.Equal(first.Get<object?>(name), second.Get<object?>(name));
        Assert.Equal("ООО \"Ромашка\" & Ко", second.Get<string>("Search"));
        Assert.Equal(" ", second.Get<string>("PersonUsers"));
        Assert.Equal(new DateTime(2026, 1, 15), second.Get<DateTime>("PersonValidAt"));
    }

    /// <summary>Смена текста и сброс редактируемых полей сохраняют внешние ограничения.</summary>
    [Fact]
    public void TextAndResetPreserveLockedConstraints()
    {
        var query = new PersonSearchQuery
        {
            WhereSearch = 4, WhereSearchLocked = true, BusinessProject = 20,
            AllBusinessProject = 0, ProjectLocked = true, Search = "А", PersonType = 7
        };
        var changed = query.WithSearchText("Кириллица");
        Assert.Equal(4, changed.WhereSearch);
        Assert.Equal(20, changed.BusinessProject);
        var reset = changed.ResetEditable();
        Assert.Equal(4, reset.WhereSearch);
        Assert.Equal(20, reset.BusinessProject);
        Assert.Equal(0, reset.AllBusinessProject);
        Assert.Null(reset.PersonType);
        Assert.Null(reset.Search);
    }

    /// <summary>Все форматы дают одну дату, 29 февраля допускается только в високосном году.</summary>
    [Theory]
    [InlineData("2026-01-15", 2026, 1, 15)]
    [InlineData("20260115", 2026, 1, 15)]
    [InlineData("15.01.2026", 2026, 1, 15)]
    [InlineData("15/01/2026", 2026, 1, 15)]
    [InlineData("29.02.2028", 2028, 2, 29)]
    public void DateFormatsAreStrict(string text, int year, int month, int day) =>
        Assert.Equal(new DateTime(year, month, day), PersonSearchQuery.ParseDate(text));

    /// <summary>Невозможная дата отклоняется, а 1970 и более ранние даты передаются явно как DateTime.</summary>
    [Fact]
    public void InvalidDateRejectedAndEpochIsExplicit()
    {
        Assert.Throws<FormatException>(() => PersonSearchQuery.ParseDate("31.02.2026"));
        Assert.Equal(new DateTime(1970, 1, 1), PersonSearchQuery.ParseDate("01.01.1970"));
        Assert.Equal(new DateTime(1969, 12, 31), PersonSearchQuery.ParseDate("19691231"));
        Assert.Throws<FormatException>(() => new PersonSearchQuery { WhereSearch = 8 }.ToParameters());
        Assert.Throws<FormatException>(() => new PersonSearchQuery { Employee = 0 }.ToParameters());
    }
}
