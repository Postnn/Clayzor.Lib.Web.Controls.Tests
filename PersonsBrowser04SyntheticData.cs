using System.Data;
using System.Data.Common;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Обезличенные ответы Browser 04 без реальных получателей.</summary>
internal static class Browser04SyntheticData
{
    /// <summary>Имитирует пустую выдачу справочника типов контакта.</summary>
    public static bool EmptyContactTypes { get; set; } = true;

    /// <summary>Возвращает синтетические данные по фактической SQL-команде.</summary>
    public static ScriptEntry Respond(string name, DbCommand command)
    {
        var sql = command.CommandText;
        if (sql == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal)
            return Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Синтетический оператор"),
                ("Employee", "Browser04"), ("КодЛицаЗаказчика", 1)));
        if (sql == SQLQueries.SELECT_PersonPreferences)
            return Script.Rows(Script.Row(("Name", "PersonPageSize"), ("Value", "30")));
        if (sql == SQLQueries.INSERT_PersonPreference) return Script.NonQuery();
        if (sql.Contains("sp_Лица_Поиск", StringComparison.Ordinal) && sql.Contains("__start", StringComparison.Ordinal))
            return SearchPage(command);
        if (sql.Contains("sp_Лица_Поиск", StringComparison.Ordinal) && sql.Contains("@PersonId", StringComparison.Ordinal))
            return Script.Scalar(1);
        if (sql == SQLQueries.SELECT_PersonAccessSnapshot)
        {
            var personId = Parameter(command, "PersonId", 1);
            return Script.Rows(Script.Row(("PersonId", personId), ("PersonType", 1),
                ("AccessLevel", 4), ("Verified", true)));
        }
        if (sql == SQLQueries.SELECT_PersonInfo)
        {
            var personId = Parameter(command, "PersonId", 1);
            return Script.Rows(Script.Row(("Id", personId), ("Name", $"Синтетическое досье {personId}"),
                ("CardType", 1), ("TerritoryId", 188)));
        }
        if (sql == SQLQueries.SELECT_PersonDossierEmployee)
            return Script.Rows(Script.Row(("Id", 4), ("Name", "Синтетический оператор"), ("PersonId", 1)));
        if (sql == SQLQueries.SELECT_PersonInfoEmployee) return Script.Rows();
        if (sql == SQLQueries.SELECT_PersonDossierSections) return Script.Rows(Section());
        if (sql == SQLQueries.SP_PersonDossierContext) return DossierRows(command);
        if (sql == SQLQueries.SP_PersonDossierMenu) return Script.Rows();
        if (sql == SQLQueries.SELECT_PersonContactTypes) return ContactTypes(command);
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
        return Script.Rows();
    }

    private static ScriptEntry SearchPage(DbCommand command)
    {
        var start = Parameter(command, "__start", 1);
        var end = Parameter(command, "__end", 30);
        const int total = 45;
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

    private static Dictionary<string, object?> Section() => Script.Row(
        ("Id", 7), ("PersonType", 1), ("ViewName", "Props"), ("ListEditCommand", null),
        ("Caption", "SECTION-PRINT · Синтетические сведения"), ("MinLevelChecked", 0), ("MinLevelNotChecked", 0),
        ("CaptionKey", null), ("Image", null), ("FormUrl", null), ("UrlParameters", null), ("EditForm", null));

    private static ScriptEntry DossierRows(DbCommand command)
    {
        var personId = Parameter(command, "КодЛица", 1);
        var count = personId == 2 ? 40 : 3;
        var rows = Enumerable.Range(1, count).Select(index => Script.Row(
            ("Код", index), ("Надпись", $"FIELD-{index:000}"), ("Поле", $"ROW-{index:000}"),
            ("КодВкладки", 7), ("Ссылка", 0), ("ТекстСсылки", null), ("Порядок", index),
            ("Sort", (double)index), ("Sprt", 1d), ("Изменил", null), ("КодСотрудникаКтоИзменил", null),
            ("Изменено", null), ("Icon", null))).ToArray();
        return Script.Rows(rows);
    }

    private static ScriptEntry ContactTypes(DbCommand command)
    {
        if (EmptyContactTypes) return Script.Rows();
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

    private static int Parameter(DbCommand command, string name, int fallback) =>
        command.Parameters.Cast<DbParameter>().FirstOrDefault(item => item.ParameterName == name)?.Value is { } value
            ? Convert.ToInt32(value)
            : fallback;

    private static string Parameter(DbCommand command, string name, string fallback) =>
        Convert.ToString(command.Parameters.Cast<DbParameter>().FirstOrDefault(item => item.ParameterName == name)?.Value)
            ?? fallback;
}
