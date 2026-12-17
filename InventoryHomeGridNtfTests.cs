using System.Reflection;
using Bunit;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет контракт сообщений динамического грида Inventory.</summary>
public sealed class InventoryHomeGridNtfTests
{
    /// <summary>Успешная пустая выборка должна иметь текст legacy Inventory.</summary>
    [Fact]
    public async Task DynamicGrid_UsesLegacyEmptyResultText()
    {
        await using var context = new BunitContext();
        var focus = context.JSInterop.SetupModule("./_content/Clayzor/js/clayEditorFocus.js");
        focus.SetupVoid("focusSearchPage", _ => true).SetVoidResult();
        context.Services.AddSingleton(new ClayAppSettings());
        context.ComponentFactories.AddStub<ClayGrid<IClayGridRow>>();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("/?id=1001&hidemenu=1");
        var page = context.Render<Home>();
        Assert.Single(page.FindAll("[aria-label='Рабочая область грида']"));
        var gridOptions = Assert.IsType<ClayGridOptions>(typeof(Home)
            .GetField("_gridOptions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page.Instance));

        Assert.Equal("Ничего не найдено.", gridOptions.EmptyText);
    }
}
