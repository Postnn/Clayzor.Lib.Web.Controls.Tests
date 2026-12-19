using System.Xml.Linq;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Services;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет личные настройки, состояние редактора и отключённые черновики.</summary>
public class PersonSettingsTests
{
    private static DbManager Database(params ScriptEntry[] entries) =>
        new("Server=fixture", null, () => new ScriptedConnection(new(entries), false));

    /// <summary>Значение CLID имеет приоритет над общим и не меняет внешнее ограничение.</summary>
    [Fact]
    public void PreferencesUseClidAndOnlyAllowedChanges()
    {
        var original = PersonEditorPreferences.Default;
        var current = original with { PageSize = 50, DateOld = 2, ShowChanged = true };
        var names = current.Changes(original).Select(change => change.Name);
        Assert.Equal(["PersonPageSize", "PersonDateOld", "PersonChange"], names);
        Assert.DoesNotContain("PersonWhereSearch", names);
        var read = PersonPreferenceReader.Read([
            new PersonPreferenceRow { Name = "PersonPageSize", Value = "50" },
            new PersonPreferenceRow { Name = "PersonDateOld", Value = "2" },
            new PersonPreferenceRow { Name = "PersonChange", Value = "1" },
            new PersonPreferenceRow { Name = "PersonDSectionsJ", Value = "7,9" }
        ]);
        Assert.Equal(current with { SectionsJ = "7,9" }, read);
    }

    /// <summary>Сохраняются только изменённые поля и их CLID.</summary>
    [Fact]
    public async Task SaveOnlyChangedValues()
    {
        var connection = new ScriptedConnection(new([Script.NonQuery(), Script.NonQuery()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var original = PersonEditorPreferences.Default;
        var result = await PersonSettingsData.SaveAsync(db, 20, original, original with { PageSize = 60, DateOld = 2 });
        Assert.True(result.Success);
        Assert.Equal(["PersonPageSize", "PersonDateOld"], result.Saved);
        Assert.Equal(2, connection.CommandLog.Count);
        Assert.All(connection.ParameterLog, parameters => Assert.Equal(20, parameters["Clid"]));
        Assert.DoesNotContain(connection.ParameterLog, parameters => parameters.ContainsKey("PersonWhereSearch"));
    }

    /// <summary>Два окна одного CLID сохраняют разные параметры независимо.</summary>
    [Fact]
    public async Task TwoWindowsSaveDifferentPreferences()
    {
        var connection = new ScriptedConnection(new([Script.NonQuery(), Script.NonQuery()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var original = PersonEditorPreferences.Default;
        Assert.True((await PersonSettingsData.SaveAsync(db, 20, original, original with { PageSize = 90 })).Success);
        Assert.True((await PersonSettingsData.SaveAsync(db, 20, original, original with { DateOld = 1 })).Success);
        Assert.Equal("PersonPageSize", connection.ParameterLog[0]["Name"]);
        Assert.Equal("PersonDateOld", connection.ParameterLog[1]["Name"]);
    }

    /// <summary>Ошибка настройки останавливает следующие записи и не откатывает прежнюю бизнес-команду.</summary>
    [Fact]
    public async Task SettingsFailureIsSeparateAndRereadKeepsInput()
    {
        var expected = SqlExceptionFactory.Create(547, "settings rejected");
        var connection = new ScriptedConnection(new([Script.Error(expected)]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var original = PersonEditorPreferences.Default;
        var result = await PersonSettingsData.SaveAsync(db, 20, original, original with { PageSize = 60, DateOld = 2 });
        Assert.False(result.Success);
        Assert.Equal("PersonPageSize", result.FailedName);
        Assert.Same(expected, result.Error);
        Assert.Single(connection.CommandLog);

        var editor = new PersonEditorSession();
        editor.Edit("Локальный ввод", unaccepted: true);
        Assert.False(await editor.RereadAsync(() => throw expected));
        Assert.Equal("Локальный ввод", editor.InputText);
        Assert.True(editor.HasUnacceptedInput);
        Assert.True(editor.RereadFailed);
    }

    /// <summary>Закрыть, перечитать и продолжить различаются; успешное чтение обновляет baseline.</summary>
    [Fact]
    public async Task CancelChoicesAndSuccessfulReread()
    {
        var editor = new PersonEditorSession();
        var clean = editor.CancelChoices();
        Assert.False(clean.Prompt);
        editor.Edit("Черновой ввод");
        var dirty = editor.CancelChoices();
        Assert.True(dirty.Prompt);
        Assert.True(dirty.Close);
        Assert.True(dirty.Reread);
        Assert.True(dirty.Continue);
        Assert.True(await editor.RereadAsync(() => Task.FromResult("Из БД")));
        Assert.Equal("Из БД", editor.OriginalText);
        Assert.Equal("Из БД", editor.InputText);
        Assert.False(editor.CancelChoices().Prompt);
    }

    /// <summary>Сохранённые фильтры читаются со значениями по умолчанию и пробелом списка.</summary>
    [Fact]
    public void SearchPreferencesReadLegacyValues()
    {
        var read = PersonPreferenceReader.Read([
            new PersonPreferenceRow { Name = "PersonType", Value = "2" },
            new PersonPreferenceRow { Name = "PersonCheck", Value = "1" },
            new PersonPreferenceRow { Name = "PersonHowSearch", Value = "2" },
            new PersonPreferenceRow { Name = "PersonBProject", Value = "20" },
            new PersonPreferenceRow { Name = "PersonAllBProject", Value = "0" },
            new PersonPreferenceRow { Name = "PersonArea", Value = "12" },
            new PersonPreferenceRow { Name = "PersonUsers", Value = "4,8" },
            new PersonPreferenceRow { Name = "PersonThemes", Value = " " }
        ]);
        Assert.Equal(2, read.Search.PersonType);
        Assert.Equal(1, read.Search.PersonCheck);
        Assert.Equal(2, read.Search.HowSearch);
        Assert.Equal(20, read.Search.BusinessProject);
        Assert.Equal(0, read.Search.AllBusinessProject);
        Assert.Equal(12, read.Search.Area);
        Assert.Equal([4, 8], read.Search.ResponsibleEmployees);
        Assert.Empty(read.Search.Themes!);
        Assert.Equal(" ", read.Search.ToParameters().Get<string>("PersonThemes"));
        Assert.Equal(7, PersonEditorPreferences.Default.Search.PersonType);
        Assert.Equal(3, PersonEditorPreferences.Default.Search.PersonCheck);
    }

    /// <summary>Пустые маски в БД означают штатные значения по умолчанию.</summary>
    [Fact]
    public void EmptySearchMasksUseDefaults()
    {
        var read = PersonPreferenceReader.Read([
            new PersonPreferenceRow { Name = "PersonWhereSearch", Value = "" },
            new PersonPreferenceRow { Name = "PersonHowSearch", Value = "" },
            new PersonPreferenceRow { Name = "PersonType", Value = "" },
            new PersonPreferenceRow { Name = "PersonCheck", Value = "" }
        ]);
        Assert.Equal(1, read.Search.WhereSearch);
        Assert.Equal(1, read.Search.HowSearch);
        Assert.Equal(7, read.Search.PersonType);
        Assert.Equal(3, read.Search.PersonCheck);
    }

    /// <summary>Ключи секций и меню используют ru, et и нейтральный ресурс; неизвестный ключ сохраняет Caption.</summary>
    [Theory]
    [InlineData("ru", "реквизиты", "контакт")]
    [InlineData("et-EE", "detailid", "kontakt")]
    [InlineData("en", "details", "contact")]
    public void CaptionKeysUseResourcesAndFallback(string language, string section, string menu)
    {
        Assert.Equal(section, PersonDossierCaptions.Get("Persons_Dossier_Section_6", "Резерв", language));
        Assert.Equal(menu, PersonDossierCaptions.Get("Persons_Dossier_Menu_1", "Резерв", language));
        Assert.Equal("Резерв", PersonDossierCaptions.Get("Unknown_Key", "Резерв", language));
        Assert.Equal("Резерв", PersonDossierCaptions.Get(null, "Резерв", language));
    }

    /// <summary>Язык нормализуется, а Persons не запрашивает ключ черновиков.</summary>
    [Fact]
    public void CultureAndDisabledDrafts()
    {
        Assert.Equal(PersonInterfaceLanguage.Russian, PersonInterfaceCulture.Resolve(null));
        Assert.Equal(PersonInterfaceLanguage.Estonian, PersonInterfaceCulture.Resolve("et-EE"));
        Assert.Equal(PersonInterfaceLanguage.Neutral, PersonInterfaceCulture.Resolve("en"));
        var config = XDocument.Load(Path.GetFullPath("../../../../../src/Kesco.App.Web.Persons/web.config", AppContext.BaseDirectory));
        Assert.Equal("false", config.Descendants("add").Single(node => (string?)node.Attribute("key") == "ClayDraft:Enabled").Attribute("value")!.Value);
        Assert.False(new ClayDraftSettings { Enabled = false }.Enabled);
    }
}
