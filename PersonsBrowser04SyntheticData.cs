using System.Data;
using System.Data.Common;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Обезличенные ответы Browser 04 без реальных получателей.</summary>
internal static class Browser04SyntheticData
{
    /// <summary>Возвращает синтетические данные по фактической SQL-команде.</summary>
    public static ScriptEntry Respond(string name, DbCommand command, Browser04FixtureState fixture)
    {
        var sql = command.CommandText;
        if (sql == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
            return Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Синтетический оператор"),
                ("Employee", "Browser04"), ("КодЛицаЗаказчика", 1)));
        if (sql.Contains("FROM fn_ТекущиеРоли()", StringComparison.Ordinal)) return Script.Rows();
        if (sql.Contains("FROM dbo.Сотрудники", StringComparison.Ordinal) && sql.Contains("КодСотрудника IN", StringComparison.Ordinal))
            return Script.Rows(Script.Row(("Id", 4), ("Name", "Синтетический оператор")));
        if (sql == SQLQueries.SELECT_PersonPreferences)
            return fixture.CollapseDossierSections
                ? Script.Rows(Script.Row(("Name", "PersonDSectionsJ"), ("Value", ",")), Script.Row(("Name", "PersonDSectionsN"), ("Value", ",")))
                : Script.Rows(Script.Row(("Name", "PersonPageSize"), ("Value", "30")));
        if (sql == SQLQueries.INSERT_PersonPreference) return Script.NonQuery();
        if (sql.Contains("sp_Лица_Поиск", StringComparison.Ordinal) && sql.Contains("__start", StringComparison.Ordinal))
            return SearchPage(command);
        if (sql.Contains("sp_Лица_Поиск", StringComparison.Ordinal) && sql.Contains("@PersonId", StringComparison.Ordinal))
            return Script.Scalar(1);
        if (sql == SQLQueries.SELECT_PersonAccessSnapshot)
        {
            var personId = Parameter(command, "PersonId", int.MinValue);
            return Script.Rows(Script.Row(("PersonId", personId), ("PersonType", 1),
                ("AccessLevel", 4), ("Verified", true)));
        }
        if (sql == SQLQueries.SELECT_PersonInfo)
        {
            var personId = Parameter(command, "PersonId", int.MinValue);
            return Script.Rows(Script.Row(("Id", personId), ("Name", $"Синтетическое досье {personId}"),
                ("CardType", 1), ("TerritoryId", 188)));
        }
        if (sql == SQLQueries.SELECT_PersonDossierEmployee)
            return Script.Rows(Script.Row(("Id", 4), ("Name", "Синтетический оператор"), ("PersonId", 1)));
        if (sql == SQLQueries.SELECT_PersonInfoEmployee) return Script.Rows();
        if (sql == SQLQueries.SELECT_PersonInfoLogotypeCount) return Script.Scalar(0);
        if (sql.Contains("vwСвязиЛиц", StringComparison.Ordinal)) return Script.Rows();
        if (sql.Contains("FROM dbo.ОргПравФормы", StringComparison.Ordinal))
            return Script.Rows(Script.Row(("Id", 1), ("Name", "ООО"), ("PersonKind", 1)),
                Script.Row(("Id", 2), ("Name", "ИП"), ("PersonKind", 2)));
        if (sql == SQLQueries.SELECT_PersonDossierSections) return Script.Rows(Sections(fixture));
        if (sql == SQLQueries.SP_PersonDossierContext) return DossierRows(command, fixture);
        if (sql == SQLQueries.SP_PersonDossierMenu) return Script.Rows();
        if (sql.Contains("sp_Лица_Контакты", StringComparison.Ordinal)) return Script.Rows();
        if (sql == SQLQueries.SELECT_PersonContactTypes) return ContactTypes(command, fixture);
        if (sql == SQLQueries.SELECT_PersonContact) return Script.Rows(Contact());
        if (sql == SQLQueries.SELECT_PersonContactText)
            return Script.Rows(Script.Row(("Value", Parameter(command, "OtherContact", "contact-54"))));
        if (sql == SQLQueries.SELECT_PersonPhoneArea)
            return Script.Rows(Script.Row(("CountryCode", "7"), ("CityCode", "495"),
                ("CityCodeLength", 3), ("Direction", "Синтетическое направление")));
        if (sql == SQLQueries.SELECT_PersonPhoneCode)
            return Script.Rows(Script.Row(("Value", "7495")));
        if (sql == SQLQueries.INSERT_PersonContact) return Script.Rows(Script.Row(("Value", 13)));
        if (sql == SQLQueries.UPDATE_PersonContact || sql == SQLQueries.DELETE_PersonContact) return Script.NonQuery();
        throw new InvalidOperationException($"Browser04: нераспознанная SQL-команда на {name}: {sql}");
    }

    private static ScriptEntry SearchPage(DbCommand command)
    {
        var start = Parameter(command, "__start", int.MinValue);
        var end = Parameter(command, "__end", int.MinValue);
        var search = Parameter(command, "Search", "");
        var personCheck = command.Parameters.Cast<DbParameter>()
            .FirstOrDefault(item => item.ParameterName == "PersonCheck")?.Value;
        var filteredByCheck = personCheck is not null && personCheck != DBNull.Value && Convert.ToInt32(personCheck) != 3;
        var total = search == "NO_MATCH" ? 0 : filteredByCheck ? 15 : 45;
        var totalTable = new DataTable();
        totalTable.Columns.Add("Total", typeof(int));
        totalTable.Rows.Add(total);
        var rows = new DataTable();
        rows.Columns.Add("КодЛица", typeof(int));
        rows.Columns.Add("Кличка", typeof(string));
        rows.Columns.Add("ИНН", typeof(string));
        for (var id = start; id <= Math.Min(end, total); id++)
            rows.Rows.Add(id, $"Синтетическое лицо {id:000}", id.ToString("D10"));
        return new ScriptEntry { ReaderFactory = () => new DataTableReader([totalTable, rows]) };
    }

    private static Dictionary<string, object?>[] Sections(Browser04FixtureState fixture)
    {
        if (fixture.EmptyDossier) return [];
        Dictionary<string, object?> Definition(int id, string view, string caption, int min) => Script.Row(
            ("Id", id), ("PersonType", 1), ("ViewName", view), ("ListEditCommand", null),
            ("Caption", caption), ("MinLevelChecked", min), ("MinLevelNotChecked", min),
            ("CaptionKey", null), ("Image", null), ("FormUrl", null), ("UrlParameters", null), ("EditForm", null));
        var main = Definition(7, "Props", "SECTION-PRINT · Синтетические сведения", 0);
        if (!fixture.IncludePrintHiddenRows) return [main];
        return [main,
            Definition(8, "UnknownView", "PRINT-UNKNOWN-SECTION", 0),
            Definition(9, "Props", "PRINT-DENIED-SECTION", 5),
            Definition(10, "Stores", "SECTION-LINKS", 0),
            Definition(11, "Links", "SECTION-EMPLOYEE-LINKS", 0)];
    }

    private static ScriptEntry DossierRows(DbCommand command, Browser04FixtureState fixture)
    {
        if (fixture.EmptyDossier) return Script.Rows();
        var personId = Parameter(command, "КодЛица", int.MinValue);
        var count = personId == 2 ? 40 : 3;
        var rows = Enumerable.Range(1, count).Select(index => Script.Row(
            ("Код", index), ("Надпись", $"FIELD-{index:000}"), ("Поле", $"ROW-{index:000}"),
            ("КодВкладки", 7), ("Ссылка", 0), ("ТекстСсылки", null), ("Порядок", index),
            ("Sort", (double)index), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null))).ToList();
        if (!fixture.IncludePrintHiddenRows) return Script.Rows(rows.ToArray());
        rows.Add(Script.Row(("Код", 100), ("Надпись", "Дата@"), ("Поле", "2024-01-01#2050-01-01"),
            ("КодВкладки", 7), ("Ссылка", 0), ("ТекстСсылки", null), ("Порядок", 100),
            ("Sort", 100d), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null)));
        rows.Add(Script.Row(("Код", 103), ("Надпись", "props-visible-field"), ("Поле", "props-visible-value"),
            ("КодВкладки", 7), ("Ссылка", 42), ("ТекстСсылки", "hidden-positive-props"), ("Порядок", 101),
            ("Sort", 101d), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null)));
        rows.Add(Script.Row(("Код", 101), ("Надпись", "Поле"), ("Поле", "row-visible"),
            ("КодВкладки", 10), ("Ссылка", 0), ("ТекстСсылки", "hidden-zero"), ("Порядок", 1),
            ("Sort", 1d), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null)));
        rows.Add(Script.Row(("Код", 102), ("Надпись", "Поле"), ("Поле", "row-positive"),
            ("КодВкладки", 10), ("Ссылка", 42), ("ТекстСсылки", "visible-link"), ("Порядок", 2),
            ("Sort", 2d), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null)));
        rows.Add(Script.Row(("Код", 104), ("Надпись", "hidden-links-caption"), ("Поле", "links-visible-field"),
            ("КодВкладки", 11), ("Ссылка", 43), ("ТекстСсылки", "links-visible-text"), ("Порядок", 1),
            ("Sort", 1d), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null)));
        rows.Add(Script.Row(("Код", 200), ("Надпись", "hidden-caption"), ("Поле", "secret-unknown"),
            ("КодВкладки", 8), ("Ссылка", 0), ("ТекстСсылки", null), ("Порядок", 1),
            ("Sort", 1d), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null)));
        rows.Add(Script.Row(("Код", 300), ("Надпись", "denied-caption"), ("Поле", "secret-denied"),
            ("КодВкладки", 9), ("Ссылка", 0), ("ТекстСсылки", null), ("Порядок", 1),
            ("Sort", 1d), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null)));
        return Script.Rows(rows.ToArray());
    }

    private static ScriptEntry ContactTypes(DbCommand command, Browser04FixtureState fixture)
    {
        if (fixture.EmptyContactTypes) return Script.Rows();
        var filter = Convert.ToString(command.Parameters.Cast<DbParameter>()
            .FirstOrDefault(item => item.ParameterName == "TypeIdsXml")?.Value) ?? "";
        var all = new[]
        {
            Script.Row(("Id", 20), ("Name", "Синтетический телефон"), ("Category", 1)),
            Script.Row(("Id", 54), ("Name", "Синтетический контакт"), ("Category", 1))
        };
        if (filter.Contains('2') && !filter.Contains('4')) return Script.Rows(all[0]);
        if (filter.Contains('4')) return Script.Rows(all[1]);
        return Script.Rows(all);
    }

    private static Dictionary<string, object?> Contact() => Script.Row(
        ("Id", 13), ("PersonId", 42), ("PersonLinkId", null), ("ContactTypeId", 54),
        ("ContactText", "contact-54-original"), ("ContactTextRL", "contact-rl-original"),
        ("CountryId", 72), ("Zip", "190000"), ("Region", "Синтетический регион"),
        ("CityName", "Синтетический город"), ("CityNameRus", "Синтетический город RU"),
        ("Address", "Синтетический адрес 1"), ("CountryPhoneCode", "7"), ("CityPhoneCode", "495"),
        ("PhoneNumber", "0000001"), ("PhoneNumberAdd", "017"), ("PhoneNumberCorporative", "102"),
        ("OtherContact", "contact-54-original"), ("Comment", "Исходный комментарий"),
        ("ChangedBy", 4), ("ChangedAt", new DateTime(2026, 1, 1)), ("OwnerPersonId", 42),
        ("OwnerPersonType", 1), ("AccessLevel", 4), ("SectionGranted", true));

    private static int Parameter(DbCommand command, string name, int fallback)
    {
        if (command.Parameters.Cast<DbParameter>().FirstOrDefault(item => item.ParameterName == name)?.Value is { } value)
            return Convert.ToInt32(value);
        if (fallback == int.MinValue) throw new InvalidOperationException($"Browser04: обязательный параметр {name} отсутствует.");
        return fallback;
    }

    private static string Parameter(DbCommand command, string name, string fallback) =>
        Convert.ToString(command.Parameters.Cast<DbParameter>().FirstOrDefault(item => item.ParameterName == name)?.Value)
            ?? fallback;
}
