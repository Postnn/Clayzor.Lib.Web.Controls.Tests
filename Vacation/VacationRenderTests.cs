using Bunit;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Docs.Vacation.Components.Pages;
using Kesco.App.Web.Docs.Vacation.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Интеграция веб-страницы, общей панели, состояния подписей, прав и истории переходов.</summary>
public sealed class VacationRenderTests
{
    private static BunitContext Host(VacationFixture fake,string query) => DocumentTestHost.Create("/Holiday.aspx"+query,services=>
    {
        services.AddSingleton<IDocumentActor>(fake);
        services.AddSingleton<IVacationDirectory>(fake);
        services.AddSingleton<IDocumentStore<VacationBody>>(fake.Store);
        services.AddSingleton(fake.Editors);
        services.AddScoped<VacationNavigation>();
    });

    /// <summary>Одна стандартная панель с действиями на существующей форме, удаление включено только явным флагом.</summary>
    [Fact]
    public async Task ToolbarVisibilityAndIdentity()
    {
        var f=new VacationFixture();
        await using var b=Host(f,"?id=31");
        var page=b.Render<Holiday>();
        page.WaitForAssertion(()=>Assert.Equal("Заявление на отпуск №Т-31 от 01.02.2027",page.Find("h1").TextContent.Trim()));
        Assert.Single(page.FindAll(".clay-form-toolbar-bar"));
        Assert.Single(page.FindComponents<ClayDocumentSignatures>());
        Assert.Single(page.FindComponents<ClayDocumentEditorToolbar>());
        Assert.Single(page.FindComponents<ClayGrid<VacationReplacement>>());
        var toolbar=page.FindComponent<ClayDocumentEditorToolbar>();
        Assert.IsAssignableFrom<ClayEditorToolbar>(toolbar.Instance);
        var buttons=page.FindAll(".clay-form-toolbar button");
        Assert.Equal(new[]{"OK","Применить","Обновить","Отмена","Печать","Удалить"},buttons.Select(x=>x.TextContent.Trim()));
        Assert.True(buttons.Last().HasAttribute("disabled"));
        var plain=b.Render<ClayDocumentEditorToolbar>(parameters=>parameters
            .Add(x=>x.View,toolbar.Instance.View)
            .Add(x=>x.OnReload,()=>Task.CompletedTask)
            .Add(x=>x.OnRefreshNotifications,()=>Task.CompletedTask)
            .Add(x=>x.Modified,false));
        Assert.DoesNotContain("Удалить",plain.Markup);
        var nav=b.Services.GetRequiredService<NavigationManager>();
        await page.InvokeAsync(()=>nav.NavigateTo("/Holiday.aspx?id=0"));
        page.WaitForAssertion(()=>Assert.Contains("(Новый документ)",page.Find("h1").TextContent));
        Assert.DoesNotContain("Т-31",page.Markup);
        Assert.DoesNotContain("Удалить",page.Find(".clay-form-toolbar").TextContent);
        Assert.Equal(0,f.Store.CoreWrites);
    }

    /// <summary>Переход с медленной страницы A на B в живой оболочке. Источник намеренно игнорирует отмену.</summary>
    [Fact]
    public async Task LateResponseKeepsOwner()
    {
        var f=new VacationFixture();
        var hold=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Store.BeforeRead=()=>{ entered.TrySetResult();return hold.Task; };
        await using var b=Host(f,"?id=31");
        var page=b.Render<Holiday>();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            f.Store.BeforeRead=null;
            await page.InvokeAsync(()=>b.Services.GetRequiredService<NavigationManager>().NavigateTo("/Holiday.aspx?id=34"));
            page.WaitForAssertion(()=>Assert.Contains("Т-34",page.Find("h1").TextContent));
        }
        finally { hold.TrySetResult(); }
        page.WaitForAssertion(()=>Assert.Equal(2,f.Store.Reads));
        Assert.Contains("Т-34",page.Find("h1").TextContent);
        Assert.DoesNotContain("Т-31",page.Markup);
        Assert.Contains("Исторические значения",page.Markup);
        Assert.Equal(0,f.Store.CoreWrites);
    }

    /// <summary>Неподдерживаемая подстановка произвольного основания останавливается до обращения к данным.</summary>
    [Theory]
    [InlineData("?id=0&Id=1")]
    [InlineData("?docID=17&fieldID=1442")]
    [InlineData("?docID=17&fieldID=1277")]
    [InlineData("?copyDoc=1")]
    public async Task InvalidEntry(string path)
    {
        var f=new VacationFixture();
        await using var b=Host(f,path);
        var page=b.Render<Holiday>();
        page.WaitForAssertion(()=>Assert.NotEmpty(page.FindAll("[role=alert]")));
        Assert.Equal(0,f.Store.Reads);
        Assert.Empty(page.FindAll("input"));
    }

    /// <summary>Повторная регистрация общей рассылки обнаруживается сразу.</summary>
    [Fact]
    public void RegistrationIsUnique()
    {
        var services=new ServiceCollection();
        services.AddDocumentEditors();
        Assert.Throws<InvalidOperationException>(()=>services.AddDocumentEditors());
    }
}
