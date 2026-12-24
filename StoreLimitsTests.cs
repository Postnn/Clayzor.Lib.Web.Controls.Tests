using Kesco.App.Web.Stores.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Предел всего запроса до удаления повторов.</summary>
public sealed class StoreLimitsTests
{
    /// <summary>Вторая семья не даёт обойти лимит повтором одного кода.</summary>
    [Fact]
    public void CombinedLimit()
    {
        var url = "http://localhost/Search?StoreExcept=" + string.Join(",", Enumerable.Repeat(41, 500));
        Assert.Equal([41], StoreSearchEntry.Parse(new Uri(url)).Excluded);
        Assert.Throws<FormatException>(() => StoreSearchEntry.Parse(new Uri(url + "&StoreSrchExceptions=41")));
    }
}
