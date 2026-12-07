using Clayzor.Lib.Entities;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки SQL выбора документов из отдельной базы документооборота.</summary>
public sealed class DocumentLookupSqlTests
{
    /// <summary>Связи документов с лицами читаются в текущей базе DS_doc, а не через базу справочников.</summary>
    [Theory]
    [InlineData(SQLQueries.SELECT_ДокументыДляВыбора)]
    [InlineData(SQLQueries.SELECT_ПоставщикиДокумента)]
    [InlineData(SQLQueries.SELECT_ДокументыПоступленияБухУчета)]
    [InlineData(SQLQueries.SELECT_ДокументыСписанияБухУчета)]
    public void DocumentPersons_UseCurrentDocumentsDatabase(string sql)
    {
        Assert.Contains("dbo.vwЛицаДокументов", sql);
        Assert.DoesNotContain("[Справочники].dbo.vwЛицаДокументов", sql);
    }
}
