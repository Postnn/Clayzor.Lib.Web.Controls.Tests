using Bunit;
using Clayzor.Lib.Entities.Transactions;
using Kesco.App.Web.Transactions.Components.Pages;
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
}
