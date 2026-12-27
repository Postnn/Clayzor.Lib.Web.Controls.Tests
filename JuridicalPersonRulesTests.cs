using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P27: страны, вложенный режим, имена и автоматический префикс.</summary>
public sealed class JuridicalPersonRulesTests
{
    /// <summary>РФ сохраняет ОПФ и коды, Казахстан — только полное имя, третья страна очищает их на копии.</summary>
    [Theory]
    [InlineData(188, true, true)]
    [InlineData(185, false, true)]
    [InlineData(840, false, false)]
    public void StandaloneSaveAppliesCountryMatrix(int territory, bool codes, bool fullName)
    {
        var card = Card(territory);
        var save = JuridicalPersonRules.ForSave(card, true);
        Assert.Equal(codes ? 11 : null, save.КодОргПравФормы);
        Assert.Equal(codes ? "12345" : "", save.ОКОНХ);
        Assert.Equal(fullName ? "Полное" : "", save.ПолноеНазвание);
        Assert.Equal("12345", card.ОКОНХ);
        Assert.Equal(11, card.КодОргПравФормы);
        var nested = JuridicalPersonRules.ForSave(card, false);
        Assert.Equal(11, nested.КодОргПравФормы);
        Assert.Equal("Полное", nested.ПолноеНазвание);
    }

    /// <summary>Нужно одно имя RU/Lat; заполнитель, не-ASCII и превышение эффективных лимитов отклонены.</summary>
    [Fact]
    public void ValidationUsesLegacyLimitsAndBothLanguages()
    {
        var card = Card(188);
        card.КраткоеНазваниеРус = "";
        card.КраткоеНазваниеЛат = "";
        Assert.Contains(JuridicalPersonRules.Validate(card, false), error => error.Contains("краткое название"));
        card.КраткоеНазваниеРус = "ООО ...";
        Assert.Contains(JuridicalPersonRules.Validate(card, false), error => error.Contains("..."));
        card.КраткоеНазваниеРус = "ООО Ромашка";
        card.КраткоеНазваниеЛат = "Ромашка";
        Assert.Contains(JuridicalPersonRules.Validate(card, false), error => error.Contains("ASCII"));
        card.КраткоеНазваниеЛат = "Romashka";
        card.КПП = new string('1', 21);
        Assert.Contains(JuridicalPersonRules.Validate(card, false), error => error.Contains("КПП"));
    }

    /// <summary>Один календарный день превращается в сутки; повторное преобразование не меняет редактор.</summary>
    [Fact]
    public void InclusivePeriodBecomesExclusiveOnCopy()
    {
        var card = Card(188);
        card.От = card.До = new DateTime(2026, 4, 3);
        var save = JuridicalPersonRules.ForSave(card, false);
        Assert.Equal(new DateTime(2026, 4, 4), save.До);
        Assert.Equal(new DateTime(2026, 4, 3), card.До);
        Assert.Empty(JuridicalPersonRules.Validate(card, false));
        card.От = new DateTime(2026, 4, 4);
        Assert.NotEmpty(JuridicalPersonRules.Validate(card, false));
    }

    /// <summary>Автоматический префикс меняется только в начале; совпадение внутри ручного текста сохраняется.</summary>
    [Fact]
    public void PrefixChangeDoesNotTouchInnerOrManualText()
    {
        Assert.Equal("АО Ромашка ООО", JuridicalPersonRules.ChangeAutomaticPrefix("ООО Ромашка ООО", "ООО ", "АО "));
        Assert.Equal("ООО Ромашка ООО", JuridicalPersonRules.ChangeAutomaticPrefix("ООО Ромашка ООО", "АО ", "АО "));
        Assert.Equal("Ромашка", JuridicalPersonRules.ChangeAutomaticPrefix("ООО Ромашка", "ООО ", null));
    }

    /// <summary>При редактировании версии нельзя подменить страну, владельца или защищённые поля.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(185)]
    [InlineData(840)]
    public void ExistingVersionProtectsForeignValues(int territory)
    {
        var original = Card(territory);
        original.WhatDo = SaveAction.РедактироватьКарточку;
        original.КодКарточки = 22;
        var draft = JuridicalPersonRules.Clone(original);
        draft.КПП = "";
        Assert.NotEmpty(JuridicalPersonRules.ValidateVersion(draft, original));
        draft.КПП = original.КПП;
        draft.ПолноеНазвание = "Изменено";
        Assert.Equal(territory == 185, JuridicalPersonRules.ValidateVersion(draft, original).Count == 0);
        draft.КодТерритории = 188;
        Assert.NotEmpty(JuridicalPersonRules.ValidateVersion(draft, original));
        draft.КодТерритории = territory;
        draft.КодЛица++;
        Assert.NotEmpty(JuridicalPersonRules.ValidateVersion(draft, original));
    }

    private static JuridicalCardForSave Card(int territory) => new()
    {
        WhatDo = SaveAction.СоздатьКарточку, КодЛица = 7, КодТерритории = territory,
        КодОргПравФормы = 11, КраткоеНазваниеРус = "ООО Ромашка", КраткоеНазваниеЛат = "Romashka",
        ПолноеНазвание = "Полное", ОКОНХ = "12345", ОКВЭД = "62.01", КПП = "770101001"
    };
}
