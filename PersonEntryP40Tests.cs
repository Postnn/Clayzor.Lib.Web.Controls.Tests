using System.Security.Claims;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Совместимые входы Persons без запуска приложения или подключения к данным.</summary>
public sealed class PersonEntryP40Tests
{
    /// <summary>Ссылка досье остаётся внутри приложения и ведёт на зарегистрированную форму.</summary>
    [Theory]
    [InlineData("Juridical")]
    [InlineData("Requisites")]
    [InlineData("Contact")]
    [InlineData("Synchronize")]
    public void LocalFormsKeepPathBase(string form)
    {
        var root = new Uri("https://example.test/Persons/");
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        foreach (var suffix in new[] { "", ".aspx", "/Index" })
        {
            var path = "/" + form + suffix;
            config["URI_editor"] = path;
            foreach (var entry in new[] { path, "@editor" })
            {
                var link = PersonDossierLinks.Resolve(entry, "id=7", null, 7, 1, config, root);
                Assert.Equal(root + form + suffix + "?id=7", link.Address);
            }
        }
        config["URI_requisites_form"] = "/Requisites.aspx";
        var special = PersonDossierLinks.Resolve(null, null, 9, 7, 1, config, root);
        Assert.Contains("/Persons/Requisites.aspx?", special.Address);
        Assert.Contains("PersonID=7", special.Address);
        Assert.False(PersonDossierLinks.Resolve("/Test.aspx", null, null, 7, 1, config, root).Available);
    }

    /// <summary>Проверяет таблицу маршрутов и тело ответа version на синтетическом HTTP-контексте.</summary>
    [Fact]
    public async Task PublicRoutesAndVersion()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(App).Assembly.GetName().Name
        });
        builder.Services.AddRazorComponents();
        builder.Services.AddSingleton(new ClayDialogRegistry(TimeProvider.System));
        builder.Services.AddScoped<DbManager>(_ => throw new InvalidOperationException("Чтение БД запрещено"));
        builder.Services.AddKeyedScoped<DbManager>("DS_user", (_, _) => throw new InvalidOperationException("Чтение БД запрещено"));
        await using var app = builder.Build();
        PersonDialogEndpoints.Map(app);
        PersonInfoEndpoints.Map(app);
        app.MapRazorComponents<App>();
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().ToArray();
        var paths = routes.Select(r => r.RoutePattern.RawText).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { "Search", "Dossier", "Employee", "Card", "Natural", "Juridical", "Requisites", "Link", "Contact", "Synchronize" })
            Assert.Contains("/" + name + ".aspx", paths);
        Assert.Contains("/Default.aspx/Start", paths);
        Assert.Contains("/Assets.aspx/Logo", paths);
        var pipeline = new ApplicationBuilder(app.Services);
        pipeline.UseRouting();
        pipeline.UseEndpoints(endpoints =>
        {
            foreach (var source in ((IEndpointRouteBuilder)app).DataSources)
                endpoints.DataSources.Add(source);
        });
        var request = pipeline.Build();
        foreach (var verb in new[] { "GET", "POST" })
        foreach (var path in new[] { "/srv.asmx", "/Test", "/Test.aspx", "/Test/Index", "/Default.aspx/Test", "/Usage",
            "/PersonSelectUsage/Index", "/Scripts/Search", "/Person/CreateNewIndividual", "/Juridical/CreateNewJuridical" })
        {
            var probe = new DefaultHttpContext { RequestServices = app.Services };
            probe.Request.Method = verb;
            probe.Request.Path = path;
            await request(probe);
            Assert.Equal(404, probe.Response.StatusCode);
        }
        var version = Assert.Single(routes, r => r.RoutePattern.RawText == "/DialogResult.ashx");
        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Request.Method = "GET";
        context.Request.QueryString = new QueryString("?version=1");
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "fixture")], "fixture"));
        await version.RequestDelegate!(context);
        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        context.Response.Body.Position = 0;
        var body = await JsonSerializer.DeserializeAsync<Dictionary<string, int>>(context.Response.Body);
        var v = typeof(ClayDialogResult).Assembly.GetName().Version!;
        Assert.Equal(new Dictionary<string, int>
        {
            ["Major"] = v.Major, ["Minor"] = v.Minor, ["Build"] = v.Build, ["Revision"] = v.Revision,
            ["MajorRevision"] = v.MajorRevision, ["MinorRevision"] = v.MinorRevision
        }, body);
    }

    /// <summary>Строка U+001F из legacy с ключом доходит до адресованного получателя только один раз.</summary>
    [Fact]
    public async Task Pe049AddressedLegacy()
    {
        var builder = WebApplication.CreateBuilder();
        var registry = new ClayDialogRegistry(TimeProvider.System);
        builder.Services.AddSingleton(registry);
        await using var app = builder.Build();
        PersonDialogEndpoints.Map(app);
        var route = Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>(), r => r.RoutePattern.RawText == "/DialogResult.ashx");
        var received = new List<PersonChoice>();
        var key = new PersonDialogCoordinator(registry).Select("fixture", "person", choices =>
        {
            received.AddRange(choices);
            return Task.CompletedTask;
        });
        async Task<int> Post(string owner)
        {
            var ctx = new DefaultHttpContext { RequestServices = app.Services };
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, owner)], "fixture"));
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/x-www-form-urlencoded";
            ctx.Request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>(StringComparer.OrdinalIgnoreCase)
            {
                ["escaped"] = "1", ["control"] = "person", ["callbackkey"] = key, ["multiReturn"] = "1",
                ["value"] = "%227%5Cu001f%u0410%20%26%20%2521+%22"
            });
            ctx.Response.Body = new MemoryStream();
            await route.RequestDelegate!(ctx);
            return ctx.Response.StatusCode;
        }
        Assert.NotEqual(200, await Post("other"));
        Assert.Empty(received);
        Assert.Equal(200, await Post("fixture"));
        var result = Assert.Single(received);
        Assert.Equal(7, result.Id);
        Assert.Equal("А & %21+", result.Label);
        Assert.NotEqual(200, await Post("fixture"));
        Assert.Single(received);
    }
}
