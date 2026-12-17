using Clayzor.Lib.Web.Controls.Services;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Ограничение адресов вызывающих окон расширенного поиска.</summary>
public sealed class ClaySelectReturnOriginsTests
{
    /// <summary>Без флага списки не ограничивают выбор. С флагом действуют оба списка.</summary>
    [Fact]
    public void RestrictionIsOptional()
    {
        var config = new ConfigurationManager
        {
            ["ClaySelect:ReturnOrigins:0"] = "https://common.test",
            ["Themes:ReturnOrigins:0"] = "http://localhost:5024"
        };
        bool Accept(string origin, string app = "Themes") =>
            ClayReturnOrigins.Allows(new Uri("http://localhost:5025/search"), origin, ClayReturnOrigins.For(config, app));

        Assert.True(Accept("https://external.test"));
        foreach (var invalid in new[] { "", "*", "https://a.test/path", "https://u@a.test", "file:///x", "https://a.test?x" })
            Assert.False(Accept(invalid));
        config["ClaySelect:RestrictReturnOrigins"] = "true";
        Assert.True(Accept("http://localhost:5025"));
        Assert.True(Accept("http://localhost:5024"));
        Assert.True(Accept("https://common.test", "Users"));
        Assert.False(Accept("http://localhost:5024", "Users"));
        Assert.False(Accept("https://external.test"));
        config["ClaySelect:RestrictReturnOrigins"] = "false";
        Assert.True(Accept("https://external.test"));
    }
}
