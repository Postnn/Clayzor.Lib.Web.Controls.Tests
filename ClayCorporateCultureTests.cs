using System.Globalization;
using Clayzor.Lib.Entities.DynamicGrid;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using ClosedXML.Excel;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки общего файла культуры и её применения к выводу грида.</summary>
public sealed class ClayCorporateCultureTests
{
    private static ClayCorporateCulture Load() =>
        ClayCorporateCulture.Load(Path.Combine(AppContext.BaseDirectory, "Clayzor.Culture.config"));

    /// <summary>Корпоративные шаблоны определяют формат чисел, валюты, процентов и дат.</summary>
    [Fact]
    public void SharedConfigDefinesLegacyFormats()
    {
        var config = Load();
        Assert.Equal("-12 345,60", (-12345.6m).ToString("N", config.Culture));
        Assert.Equal("12,50%", 0.125m.ToString("P", config.Culture));
        Assert.Equal("-12,50%", (-0.125m).ToString("P", config.Culture));
        Assert.Equal("12 345,60р.", 12345.6m.ToString("C", config.Culture));
        Assert.Equal("-12 345,60р.", (-12345.6m).ToString("C", config.Culture));
        var date = new DateTime(2026, 12, 7, 9, 5, 6);
        Assert.Equal("07.12.2026", config.FormatDateTime(date, "d"));
        Assert.Equal("07.12.2026 9:05", config.FormatDateTime(date, "f"));
        Assert.Equal("07.12.2026 9:05:06", config.FormatDateTime(date, "F"));
    }

    /// <summary>Экран и печать используют культуру, а Excel сохраняет числовое значение ячейки.</summary>
    [Fact]
    public void GridPrintAndExcelKeepDisplayAndNumericTypes()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = Load().Culture;
        try
        {
            var definition = new ClayColumnDefinition(1, 1, "Sum", "Сумма", null, 1, "C", (int)ClayColumnKind.Number);
            var column = new ClayColumnMeta { ColumnId = 1, SqlName = "Sum", DisplayName = "Сумма" };
            var row = new ClayDynamicRow(new Dictionary<string, object?> { ["Sum"] = 12345.6m });
            var reader = new ClayDynamicCellReader([definition],
                new Dictionary<string, IReadOnlyDictionary<string, string>>(),
                new Dictionary<string, IReadOnlyDictionary<string, (string, string)>>(), TimeSpan.Zero);

            Assert.Equal("12 345,60р.", ClayDynamicCellReader.FormatDisplayValue(12345.6m, definition));
            var html = ClayGridPrintHtmlGenerator.Build("Тест", [column], [row], reader);
            Assert.Contains("12 345,60р.", System.Net.WebUtility.HtmlDecode(html));
            var bytes = ClayGridExcelGenerator.ExportToExcel("Тест", [column], [row], reader);
            using var workbook = new XLWorkbook(new MemoryStream(bytes));
            var numeric = Assert.Single(workbook.Worksheet(1).CellsUsed().Where(cell => cell.DataType == XLDataType.Number));
            Assert.Equal(12345.6, numeric.GetDouble());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
