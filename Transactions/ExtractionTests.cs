using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class ExtractionTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(0, false)]
    public void ReportUrl_PreservesDetailAndBreakByCompany(int detail, bool breakByCompany)
    {
        var now = new DateTime(2028, 2, 29, 12, 0, 0, DateTimeKind.Utc);
        var url = new ExtractionRequest
        {
            TypeReport = 4, Detail = detail, Projects = [10, 10, 11], Companies = [20, 21, 21]
        }.BuildReportUrl("https://reports.invalid/pays?existing=1", now);
        Assert.Contains("TypeReport=4", url);
        Assert.Contains($"Detail={detail}", url);
        Assert.Equal(breakByCompany, url.Contains("BreakByCompany=1"));
        Assert.Contains("Date=29.02.2028", url);
        Assert.Contains("BProjects=10%2C11", url);
        Assert.Contains("Persons=20%2C21", url);
        Assert.Contains($"DT={now.Ticks}", url);
        Assert.DoesNotContain("&&", url);
    }

    [Fact]
    public void ReportUrl_RejectsUnavailableInputAndOrderPreservesQuery()
    {
        Assert.Throws<FormatException>(() => new ExtractionRequest { Detail = 2 }
            .BuildReportUrl("https://reports.invalid/pays", DateTime.Now));
        Assert.Throws<FormatException>(() => new ExtractionRequest { TypeReport = 1, Detail = 2 }
            .BuildReportUrl("", DateTime.Now));
        Assert.Equal("https://reports.invalid/order?existing=1&typeReport=4",
            ExtractionRequest.BuildOrderUrl("https://reports.invalid/order?existing=1", 4));
    }
}
