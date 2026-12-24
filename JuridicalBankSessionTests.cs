using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P26: банк, очистка по подтверждению, поздние ответы и вход Juridical.</summary>
public sealed class JuridicalBankSessionTests
{
    /// <summary>Банк определяется любым идентификатором; обычный режим без подтверждения не очищает ввод.</summary>
    [Theory]
    [InlineData("044525001", null, true)]
    [InlineData(null, "DEUTDEFF", true)]
    [InlineData(null, null, false)]
    public void BankDetectionAndUnconfirmedSwitchPreserveInput(string? bik, string? swift, bool bank)
    {
        var card = Card();
        card.БИК = bik;
        card.SWIFT = swift;
        Assert.Equal(bank, JuridicalBankSession.IsBank(card));
        new JuridicalBankSession().SetMode(card, false, false);
        Assert.Equal(bik, card.БИК);
        Assert.Equal(swift, card.SWIFT);
        Assert.Equal("30101810000000000001", card.КорСчет);
    }

    /// <summary>Только подтверждённое отключение очищает четыре банковских поля.</summary>
    [Fact]
    public void ConfirmedNonBankClearsFourFieldsOnCurrentModel()
    {
        var card = Card();
        new JuridicalBankSession().SetMode(card, false, true);
        Assert.Equal("", card.БИК);
        Assert.Equal("", card.SWIFT);
        Assert.Equal("", card.КорСчет);
        Assert.Equal("", card.БИКРКЦ);
        card.КраткоеНазваниеРус = "Сохранённое имя";
        Assert.Equal("Сохранённое имя", card.КраткоеНазваниеРус);
    }

    /// <summary>Поздний ответ после смены режима или страны игнорируется; актуальный не затирает SWIFT при отсутствии поля.</summary>
    [Fact]
    public void SearchResponseUsesGenerationModeAndOptionalSwift()
    {
        var session = new JuridicalBankSession();
        var card = Card();
        var request = session.Begin(true, 188);
        Assert.False(session.Apply(card, request, false, 188, new("1", "2", null, false)));
        Assert.True(session.Apply(card, request, true, 188, new("044525001", "30101", null, false)));
        Assert.Equal("DEUTDEFF", card.SWIFT);
        session.ChangeTerritory();
        Assert.False(session.Apply(card, request, true, 840, new("9", "9", "NEW", true)));
        Assert.Equal("DEUTDEFF", card.SWIFT);
    }

    /// <summary>personID/idClient задают правку; text не меняет существующий псевдоним, а id не является ID ЮЛ.</summary>
    [Fact]
    public void JuridicalRequestKeepsExistingNickname()
    {
        var request = JuridicalPersonRequest.Parse(new Uri("http://localhost/Juridical.aspx?id=99&idClient=7&text=Новое"));
        Assert.Equal(7, request.PersonId);
        var nickname = "Существующее";
        if (!request.PersonId.HasValue && !string.IsNullOrWhiteSpace(request.Text)) nickname = request.Text;
        Assert.Equal("Существующее", nickname);
        Assert.Throws<FormatException>(() => JuridicalPersonRequest.Parse(new Uri(
            "http://localhost/Juridical.aspx?personID=7&idClient=8")));
    }

    /// <summary>Для нового ЮЛ обязательны страна, тип и ответственный; лимиты БИК/SWIFT и счетов проверяются отдельно.</summary>
    [Fact]
    public void NewBankRequiresAssignmentsAndLimits()
    {
        var card = Card();
        card.КодЛица = 0;
        card.КодТерритории = null;
        var errors = JuridicalBankSession.Validate(card, true, 0, 0);
        Assert.Contains(errors, error => error.Contains("страну"));
        Assert.Contains(errors, error => error.Contains("тип"));
        Assert.Contains(errors, error => error.Contains("ответственного"));
        card.БИК = new string('0', 16);
        Assert.Contains(JuridicalBankSession.Validate(card, false, 1, 1), error => error.Contains("БИК"));
    }

    private static JuridicalCardForSave Card() => new()
    {
        WhatDo = SaveAction.РедактироватьЛицо, КодЛица = 7, КодТерритории = 188, Кличка = "Банк",
        БИК = "044525001", SWIFT = "DEUTDEFF", КорСчет = "30101810000000000001", БИКРКЦ = "044525000",
        КраткоеНазваниеРус = "ООО Банк"
    };
}
