using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P24: ФИО, ИП, перевод, вход и восстановление Natural.</summary>
public sealed class NaturalPersonRulesTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public NaturalPersonRulesTests() => DapperColumnMapper.Initialize();

    /// <summary>Одно отчество не проходит, латинской фамилии достаточно; при работодателе нужен перевод, ручной принимается.</summary>
    [Fact]
    public void GroupValidationMatchesLegacy()
    {
        var card = Card();
        card.ОтчествоРус = "Иванович";
        Assert.Contains(NaturalPersonRules.Validate(card, true, null, 1, 1), error => error.Contains("имя или фамилию"));
        card = Card();
        card.ФамилияЛат = "Ivanova";
        Assert.Empty(NaturalPersonRules.Validate(card, true, null, 1, 1));
        card = Card();
        card.ФамилияРус = "Иванова";
        Assert.Contains(NaturalPersonRules.Validate(card, true, 7, 1, 1), error => error.Contains("латинские"));
        card.ФамилияЛат = "Manual";
        Assert.Empty(NaturalPersonRules.Validate(card, true, 7, 1, 1));
        card.ИмяЛат = "Анна";
        Assert.NotEmpty(NaturalPersonRules.Validate(card, true, 7, 1, 1));
    }

    /// <summary>ИП не удваивается и удаляется при возврате ОПФ; варианты включают обратный порядок и Anna I.</summary>
    [Fact]
    public void IpPrefixAndNicknameVariantsAreStable()
    {
        Assert.Equal("ИП Иванова", NaturalPersonRules.ChangeIncorporationForm("Иванова", null, 91));
        Assert.Equal("ИП Иванова", NaturalPersonRules.ChangeIncorporationForm("ИП Иванова", null, 91));
        Assert.Equal("Иванова", NaturalPersonRules.ChangeIncorporationForm("ИП Иванова", 91, null));
        var card = Card();
        card.КодОргПравФормы = 91;
        card.ФамилияЛат = "Ivanova";
        card.ИмяЛат = "Anna";
        card.ОтчествоЛат = "Ivanovna";
        var variants = NaturalPersonRules.NicknameVariants(card);
        Assert.Contains("ИП Anna I. Ivanova", variants);
        Assert.Contains("ИП Ivanova Anna I.", variants);
        Assert.Equal(variants.Count, variants.Distinct().Count());
        Assert.Empty(NaturalPersonRules.Validate(card, true, null, 1, 1));
        Assert.NotEmpty(NaturalPersonRules.Validate(card, true, null, 0, 1));
    }

    /// <summary>Text распределяет первые три части и оставляет остальные видимыми в отчестве.</summary>
    [Fact]
    public void TextAndRequestPreserveVisibleNames()
    {
        var request = NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?employerId=0&text=Иванова%20Анна%20Петровна%20Лишняя&t=1"));
        Assert.Null(request.EmployerId);
        var card = Card();
        request.ApplyText(card);
        Assert.Equal("Иванова", card.ФамилияРус);
        Assert.Equal("Анна", card.ИмяРус);
        Assert.Equal("Петровна Лишняя", card.ОтчествоРус);
        Assert.Throws<FormatException>(() => NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?personID=1&idClient=2")));
        Assert.Throws<FormatException>(() => NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?act=2")));
    }

    /// <summary>Поздний ответ и ручная латиница не затирают текущее значение; актуальный ответ применяется.</summary>
    [Fact]
    public void TranslitRejectsLateAndManualOverwrite()
    {
        var session = new NaturalTranslitSession();
        var request = session.Begin(NaturalNameField.LastName, "Иванова");
        session.MarkManual(NaturalNameField.LastName);
        Assert.Null(session.Apply(request, "Иванова", "Ivanova"));
        request = session.Begin(NaturalNameField.FirstName, "Анна");
        Assert.Null(session.Apply(request, "Петрова", "Anna"));
        Assert.Equal("Anna", session.Apply(request, "Анна", "Anna"));
    }

    /// <summary>Выбранная карточка восстанавливает ФИО, пол, адрес и открытые границы без сдвига дат.</summary>
    [Fact]
    public async Task ExistingCardRestoresFieldsAndOpenPeriod()
    {
        var card = Script.Row(("CardId", 11), ("PersonId", 7),
            ("StorageFrom", new DateTime(1980, 1, 1)), ("StorageTo", new DateTime(2050, 1, 1)),
            ("IncorporationFormId", 91), ("LastNameRus", "Иванова"), ("FirstNameRus", "Анна"),
            ("MiddleNameRus", "Петровна"), ("LastNameLat", "Ivanova"), ("FirstNameLat", "Anna"),
            ("MiddleNameLat", "Petrovna"), ("Sex", "Ж"), ("Okonh", "1"), ("Okved", "2"),
            ("Kpp", "3"), ("RwId", "4"), ("AddressLegal", "Адрес"), ("AddressLegalLat", "Address"));
        var person = Script.Row(("PersonId", 7), ("Nickname", "Иванова"), ("BusinessProjectId", 3),
            ("TerritoryId", 188), ("Inn", "001"), ("Ogrn", "002"), ("Okpo", "003"),
            ("Birthday", new DateTime(2000, 1, 2)), ("Comment", "Примечание"), ("Verified", true),
            ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1)));
        var connection = new ScriptedConnection(new([Script.Rows(card), Script.Rows(person),
            Script.Rows(Script.Row(("Value", 91))), Script.Rows(Script.Row(("Id", 4))),
            Script.Rows(Script.Row(("Id", 5)))]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var result = await NaturalPersonData.ReadAsync(db, 11, 7, true);
        Assert.NotNull(result);
        Assert.True(result.EditCard);
        Assert.Equal(SaveAction.РедактироватьКарточку, result.Card.WhatDo);
        Assert.Null(result.Card.От);
        Assert.Null(result.Card.До);
        Assert.Equal("Анна", result.Card.ИмяРус);
        Assert.Equal("Anna", result.Card.ИмяЛат);
        Assert.Equal('Ж', result.Card.Пол);
        Assert.Equal("001", result.Card.ИНН);
        Assert.Equal([4], result.ResponsibleIds);
        Assert.Equal([5], result.TypeIds);
        Assert.True(result.Card.Проверено);
    }

    /// <summary>K10: текущая ОПФ не подменяет выбранную/будущую версию, отсутствие ОПФ и точное До сохраняются.</summary>
    [Fact]
    public async Task K10SelectedVersionKeepsOwnFormAndExactEnd()
    {
        var person = Script.Row(("PersonId", 7), ("Nickname", "Иванова"), ("Verified", false), ("AccessLevel", 2));
        var selected = Script.Row(("CardId", 11), ("PersonId", 7),
            ("StorageFrom", new DateTime(2024, 4, 3)), ("StorageTo", new DateTime(2024, 4, 5)),
            ("IncorporationFormId", 93), ("LastNameRus", "Выбранная"));
        var absent = Script.Row(("CardId", 12), ("PersonId", 7),
            ("StorageFrom", new DateTime(2026, 1, 1)), ("StorageTo", new DateTime(2050, 1, 1)),
            ("IncorporationFormId", null), ("LastNameRus", "Будущая"));
        var connection = new ScriptedConnection(new([
            Script.Rows(selected), Script.Rows(person), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows(),
            Script.Rows(absent), Script.Rows(person), Script.Rows(Script.Row(("Value", 91))), Script.Rows(), Script.Rows()
        ]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var current = await NaturalPersonData.ReadAsync(db, 11, 7, true);
        Assert.Equal(93, current!.Card.КодОргПравФормы);
        Assert.Equal(new DateTime(2024, 4, 3), current.Card.От);
        Assert.Equal(new DateTime(2024, 4, 4), current.Card.До);
        Assert.Equal("Выбранная", current.Card.ФамилияРус);
        var future = await NaturalPersonData.ReadAsync(db, 12, 7, true);
        Assert.Null(future!.Card.КодОргПравФормы);
        Assert.Null(future.Card.До);
        Assert.Equal("Будущая", future.Card.ФамилияРус);
    }

    /// <summary>Card передаёт типизированный период только новой версии; неверные даты отклонены.</summary>
    [Fact]
    public void CardPeriodUsesStrictDatesAndOnlyNewVersion()
    {
        var request = NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?personID=7&act=1&from=2024-04-03&to=2024-04-04&unknown=ignored"));
        var card = Card();
        card.КодЛица = 7;
        request.ApplyPeriod(card);
        Assert.Equal(new DateTime(2024, 4, 3), card.От);
        Assert.Equal(new DateTime(2024, 4, 4), card.До);
        Assert.Throws<FormatException>(() => NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?from=31.02.2024")));
        Assert.Throws<FormatException>(() => NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?from=2024-04-05&to=2024-04-04")));
        var existing = Card();
        existing.КодКарточки = 11;
        existing.До = new DateTime(2049, 12, 31);
        var existingRequest = NaturalPersonRequest.Parse(new Uri(
            "http://localhost/Natural.aspx?id=11&from=2024-04-03&to=2024-04-04"));
        existingRequest.ApplyPeriod(existing);
        Assert.Equal(new DateTime(2049, 12, 31), existing.До);
    }

    /// <summary>P28 получает исключительную До на копии; один день и открытые границы сохранены.</summary>
    [Fact]
    public void SaveCommandConvertsInclusivePeriodWithoutMutatingEditor()
    {
        var card = Card();
        card.От = new DateTime(2024, 4, 3);
        card.До = new DateTime(2024, 4, 4);
        var save = NaturalPersonRules.ForSave(card);
        Assert.NotSame(card, save);
        Assert.Equal(new DateTime(2024, 4, 5), save.До);
        Assert.Equal(new DateTime(2024, 4, 4), card.До);
        card.От = null;
        card.До = null;
        save = NaturalPersonRules.ForSave(card);
        Assert.Equal(new DateTime(1980, 1, 1), save.От);
        Assert.Equal(new DateTime(2050, 1, 1), save.До);
        card.От = new DateTime(2049, 12, 31);
        card.До = card.От;
        Assert.Equal(new DateTime(2050, 1, 1), NaturalPersonRules.ForSave(card).До);
    }

    private static IndividualCardForSave Card() => new()
    {
        WhatDo = SaveAction.СоздатьЛицо, Кличка = "Новое", Пол = 'М'
    };
}
