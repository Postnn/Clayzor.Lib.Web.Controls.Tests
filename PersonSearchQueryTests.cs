using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Services;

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

    /// <summary>Полный внешний маршрут сохраняет все непустые ограничения после сброса.</summary>
    [Fact]
    public void ResetPreservesEveryLockedExternalFilter()
    {
        var request = PersonSearchRequest.Parse(new Uri(
            "http://localhost/Search.aspx?execute=1&PersonType=2&PersonHowSearch=2&PersonArea=188&PersonEmployee=-2" +
            "&PersonThemes=7,9&PersonUsers=4,8&PersonLink=17&PersonLinkType=21&PersonValidAt=2026-01-15&PersonAllBProject=0"));
        var reset = request.Query.ResetEditable();
        Assert.Equal(2, reset.PersonType);
        Assert.Equal(2, reset.HowSearch);
        Assert.Equal(188, reset.Area);
        Assert.Equal(-2, reset.Employee);
        Assert.Equal([7, 9], reset.Themes);
        Assert.Equal([4, 8], reset.ResponsibleEmployees);
        Assert.Equal(17, reset.Link);
        Assert.Equal(21, reset.LinkType);
        Assert.Equal(new DateTime(2026, 1, 15), reset.ValidAt);
        Assert.Equal(0, reset.AllBusinessProject);
        Assert.Null(reset.PersonCheck);
    }

    /// <summary>Пустой список отключён и редактируем, пробел включает пустой набор с блокировкой; дубли ID устраняются.</summary>
    [Fact]
    public void EmptyAndWhitespaceListsHaveDistinctMeaning()
    {
        var empty = PersonSearchRequest.Parse(new Uri("http://localhost/Search?PersonUsers=&PersonThemes="));
        Assert.Null(empty.Query.ResponsibleEmployees);
        Assert.Null(empty.Query.Themes);
        Assert.False(empty.Query.IsLocked("PersonUsers"));
        Assert.False(empty.Query.IsLocked("PersonThemes"));

        var whitespace = PersonSearchRequest.Parse(new Uri("http://localhost/Search?PersonUsers=%20&PersonThemes=7,7,9"));
        Assert.Empty(whitespace.Query.ResponsibleEmployees!);
        Assert.True(whitespace.Query.IsLocked("PersonUsers"));
        Assert.Equal(" ", whitespace.Query.ToParameters().Get<string>("PersonUsers"));
        Assert.Equal("7,9", whitespace.Query.ToParameters().Get<string>("PersonThemes"));
    }

    /// <summary>Стартовое _-значение не блокирует и имеет приоритет над CLID, не включая фильтр само.</summary>
    [Fact]
    public void UnderscoreInitialValuesAreEditableAndOverrideDefaults()
    {
        var request = PersonSearchRequest.Parse(new Uri("http://localhost/Search?_PersonType=2&_PersonUsers=4,8"));
        Assert.Null(request.Query.PersonType);
        Assert.Null(request.Query.ResponsibleEmployees);
        Assert.False(request.Query.IsLocked("PersonType"));
        var withDefaults = request.WithDefaults(new PersonSearchQuery { PersonType = 7, ResponsibleEmployees = [9] });
        Assert.Null(withDefaults.Query.PersonType);
        Assert.Null(withDefaults.Query.ResponsibleEmployees);
        Assert.Equal(2, request.Query.InitialInt("PersonType"));
        Assert.Equal([4, 8], request.Query.InitialIds("PersonUsers"));
    }

    /// <summary>Неверные ticks, флаги, повторы и конфликт дат отклоняются до чтения БД.</summary>
    [Fact]
    public void StrictRequestValidationRejectsInvalidInput()
    {
        foreach (var url in new[]
        {
            "http://localhost/Search?PersonValidAtTicks=9223372036854775807",
            "http://localhost/Search?PersonValidAtTicks=1&PersonValidAt=2026-01-15",
            "http://localhost/Search?PersonHowSearch=1&PersonHowSearch=2",
            "http://localhost/Search?PersonSubThemes=2",
            "http://localhost/Search?PersonSubBProject=2",
            "http://localhost/Search?_PersonType=bad"
        })
            Assert.Throws<FormatException>(() => PersonSearchRequest.Parse(new Uri(url)));
        Assert.Throws<FormatException>(() => PersonSearchRequest.Parse(new Uri("http://localhost/Search"))
            .WithDefaults(new PersonSearchQuery { PersonType = 8 }));
    }

    /// <summary>Отложенные ограничения и параметры SQL не расширяют область из-за усечения.</summary>
    [Theory]
    [InlineData("_PersonType=8")]
    [InlineData("_PersonAllBProject=2")]
    [InlineData("PersonValidAt=1752-12-31")]
    [InlineData("PersonThemes=11111,22222,33333,44444,55555,66666,77777,88888,99999")]
    public void Pe050InvalidParameter(string query) =>
        Assert.Throws<FormatException>(() => PersonSearchRequest.Parse(new Uri("http://localhost/Search?" + query)));

    /// <summary>Текст на границе длины не усечён.</summary>
    [Fact]
    public void Pe050TextBoundary()
    {
        _ = new PersonSearchQuery { Search = new string('Я', 200), ValidAt = new DateTime(1753, 1, 1) }.ToParameters();
        Assert.Throws<FormatException>(() => new PersonSearchQuery { Search = new string('Я', 201) }.ToParameters());
    }

    /// <summary>Оба списка ограничены по фактической строке, включая разделители.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pe050ListBoundary(bool users)
    {
        var ids = Enumerable.Range(11111, 8).Append(99).ToArray();
        PersonSearchQuery Make() => users ? new() { ResponsibleEmployees = ids } : new() { Themes = ids };
        Assert.Equal(50, string.Join(",", ids).Length);
        _ = Make().ToParameters();
        ids[^1] = 999;
        Assert.Throws<FormatException>(() => Make().ToParameters());
    }
}
