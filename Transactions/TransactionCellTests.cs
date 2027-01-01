using System.Reflection;
using Bunit;
using ClosedXML.Excel;
using Clayzor.Lib.Entities.Transactions;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Transactions.Components.Pages;
using Kesco.App.Web.Transactions.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionCellTests
{
    [Fact]
    public void Documents_RenderOwnRoleLinksAndOmitUnavailableText()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_doc_form"] = "https://docs.invalid/card?mode=read" }).Build());
        var row = new TransactionSearchRow
        {
            BasisDocumentId = 101, BasisDocumentText = "Основание 1",
            ProofDocumentId = 102, ProofDocumentText = "Подтверждение 2",
            ContractDocumentId = 103, ContractDocumentText = "Договор 3",
            AnnexDocumentId = 104, AnnexDocumentText = "Приложение 4"
        };
        var page = context.Render<TransactionCell>(parameters => parameters.Add(x => x.Row, row).Add(x => x.ColumnId, 7));

        var links = page.FindAll("a");
        Assert.Equal(4, links.Count);
        Assert.All(links, link => Assert.StartsWith("https://docs.invalid/card?mode=read&id=", link.GetAttribute("href")));
        Assert.Contains(links, x => x.GetAttribute("title") == "Основание: Основание 1");
        Assert.Contains(links, x => x.GetAttribute("title") == "Подтверждение: Подтверждение 2");
        Assert.Contains(links, x => x.GetAttribute("title") == "Договор: Договор 3");
        Assert.Contains(links, x => x.GetAttribute("title") == "Приложение: Приложение 4");

        row.ProofDocumentText = "";
        page.Render(parameters => parameters.Add(x => x.Row, row));

        Assert.Equal(3, page.FindAll("a").Count);
        Assert.DoesNotContain(page.FindAll("a"), x => x.GetAttribute("href")!.Contains("id=102"));
        Assert.EndsWith("Приложение 4", page.Find("span[title]").TextContent.Trim());
    }

    [Fact]
    public void ExcelAmount_IsNumericWithFullPrecisionAndSeparateUnit()
    {
        var reader = new TransactionCellReader();
        var column = new ClayColumnMeta { ColumnId = 6, SqlName = "Amount", DisplayName = "Сумма (RUB)" };
        var rows = new[] { 10.0001m, 0m, 2.5002m }.Select((amount, index) =>
            (IClayGridRow)new DetailRow<TransactionSearchRow>
            {
                Item = new TransactionSearchRow { Id = index + 1, Amount = amount, Unit = "RUB" }
            }).ToArray();

        Assert.True(reader.TryGetCellValue((IDetailRow)rows[0], column, out var value, out var valueType));
        Assert.Equal(10.0001m, Assert.IsType<decimal>(value));
        Assert.Equal(typeof(decimal?), valueType);
        var bytes = ClayGridExcelGenerator.ExportToExcel("Операции", [column], rows, reader);
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var cells = workbook.Worksheet("Данные").Column(1).CellsUsed()
            .Where(x => x.Address.RowNumber > 1 && x.DataType == XLDataType.Number).ToArray();

        Assert.Equal([10.0001, 0, 2.5002], cells.Select(x => x.GetDouble()).ToArray());
        Assert.Equal(12.5003m, cells.Sum(x => (decimal)x.GetDouble()));
        Assert.DoesNotContain("RUB", cells.Select(x => x.GetString()));
    }

    [Fact]
    public void MixedCurrencyExport_AddsUnitColumnAndPrintKeepsUnitPerRow()
    {
        var amount = new ClayColumnMeta { ColumnId = 6, SqlName = "Amount", DisplayName = "Сумма" };
        var rows = new IClayGridRow[]
        {
            new DetailRow<TransactionSearchRow> { Item = new TransactionSearchRow { Amount = 10.0001m, Unit = "RUB" } },
            new DetailRow<TransactionSearchRow> { Item = new TransactionSearchRow { Amount = 0m, Unit = "USD" } }
        };
        var method = typeof(Search).GetMethod("ExportColumns", BindingFlags.Static | BindingFlags.NonPublic)!;
        var columns = (IReadOnlyList<ClayColumnMeta>)method.Invoke(null, [new[] { amount }, rows, false])!;

        var printColumns = (IReadOnlyList<ClayColumnMeta>)method.Invoke(null, [new[] { amount }, rows, true])!;
        Assert.DoesNotContain(printColumns, x => x.ColumnId == 100);
        var unit = Assert.Single(columns, x => x.ColumnId == 100);
        var reader = new TransactionCellReader();
        Assert.True(reader.TryGetCellValue((IDetailRow)rows[0], unit, out var rub, out _));
        Assert.True(reader.TryGetCellValue((IDetailRow)rows[1], unit, out var usd, out _));
        Assert.Equal("RUB", rub);
        Assert.Equal("USD", usd);
        var print = new TransactionCellReader(print: true);
        Assert.True(print.TryGetCellValue((IDetailRow)rows[0], amount, out var printed, out var printedType));
        Assert.Equal(typeof(string), printedType);
        Assert.EndsWith("RUB", Assert.IsType<string>(printed));
    }
}
