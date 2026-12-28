using Bunit;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Единая среда для проверок редакторов без сети и внешней БД.</summary>
internal static class DocumentTestHost
{
    internal static BunitContext Create(string path,Action<IServiceCollection> register)
    {
        var ctx=new BunitContext();
        ctx.JSInterop.Mode=JSRuntimeMode.Loose;
        var services=ctx.Services;
        services.AddMudServices();
        services.AddMudExtensions();
        services.AddDocumentEditors();
        services.AddSingleton(new ClayAppSettings());
        services.AddScoped(_=>new Clayzor.Lib.DALC.DbManager("Server=fixture",new FakeSqlErrorHandler(),
            ()=>new ScriptedConnection([],false)));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        services.AddSingleton(new ClayDraftSettings { Enabled=false });
        services.AddScoped<ClayDraftService>();
        services.AddScoped<ClayFormWindowService>();
        services.AddScoped<ClaySelectAdvancedSearchService>();
        services.AddScoped<ClayErrorService>();
        register(services);
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        ctx.Render<MudPopoverProvider>();
        ctx.Render<MudSnackbarProvider>();
        return ctx;
    }
}
