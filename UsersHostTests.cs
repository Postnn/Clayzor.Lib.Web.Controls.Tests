using Bunit;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки адресов действующего Users при размещении в корне и виртуальном каталоге.</summary>
public sealed class UsersHostTests
{
    /// <summary>Перенаправление главной страницы остаётся внутри текущего приложения.</summary>
    [Theory]
    [InlineData("/")]
    [InlineData("/Users/")]
    public async Task RootRedirectPreservesApplicationBasePath(string basePath)
    {
        await using var context = new BunitContext();
        var navigation = new TestNavigation("http://localhost" + basePath);
        context.Services.AddSingleton<NavigationManager>(navigation);

        context.Render<Home>();

        Assert.Equal($"http://localhost{basePath}search", navigation.Target);
    }

    /// <summary>Без доверенной Windows-идентичности нельзя выполнить SQL от имени оператора.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImpersonationRejectsClaimsWithoutWindowsTokenWhenEnabled(bool enabled)
    {
        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "fixture"))
            }
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Sql:UseWindowsImpersonation"] = enabled.ToString() }).Build();
        using var services = new ServiceCollection()
            .AddSingleton<IHttpContextAccessor>(http)
            .AddSingleton<IConfiguration>(configuration)
            .BuildServiceProvider();

        if (enabled)
            await Assert.ThrowsAsync<InvalidOperationException>(() => ClaySqlWindowsIdentity.ResolveAsync(services));
        else
            Assert.Null(await ClaySqlWindowsIdentity.ResolveAsync(services));
    }

    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation(string baseUri) => Initialize(baseUri, baseUri);
        public string? Target { get; private set; }

        protected override void NavigateToCore(string uri, NavigationOptions options) =>
            Target = ToAbsoluteUri(uri).AbsoluteUri;
    }
}
