using Bunit;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>S08-04. Действующий диалог настроек и серверные ограничения каталога.</summary>
public sealed class StoreSettingsAfterMergeTests
{
    /// <summary>Отмена откатывает видимость, применение скрывает колонку, но не ограничение.</summary>
    [Fact]
    public async Task ColumnVisibility()
    {
        ScriptEntry Rows()=>Script.Rows(Script.Row(("Id",101),("Name","Dock"),("ManagerId",7),("Total",1)));
        await using var view=new StoreStageScreen("StoreManager=7&StoreExcept=91",
            new(new(),false){ Respond=_=>Rows() });
        var dialogs=view.Render<MudDialogProvider>();
        await view.Find();
        var grid=(IClayGrid)view.Page.FindComponent<ClayGrid<object>>().Instance;
        void Verify(bool hidden)
        {
            Assert.Equal(hidden,grid.IsColumnHidden("Manager"));
            Assert.Equal(hidden,view.Page.FindAll("thead [data-col-sql='Manager']").Count==0);
            Assert.Contains("#7",view.Page.Find(".store-description").TextContent);
            Assert.Contains("91",view.Page.Find(".store-limits").TextContent);
            Assert.NotEmpty(view.Page.FindAll("[data-store-id='101']"));
            Assert.Empty(view.Writes);
        }
        async Task Configure(bool visible,bool apply)
        {
            var pending=view.Click(".toolbar-columns-btn");
            dialogs.WaitForElement(".column-settings-chip");
            AngleSharp.Dom.IElement Toggle()=>dialogs.FindAll(".column-settings-chip")
                .Single(x=>x.QuerySelector(".clay-cs-cell--label")!.TextContent.Trim()=="Распорядитель")
                .QuerySelectorAll(".clay-cs-cell")[3].QuerySelector("input[type=checkbox]")!;
            Assert.Equal(visible,Toggle().HasAttribute("checked"));
            await Toggle().ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = !visible });
            var row=dialogs.FindComponent<ClayColumnSettingsDialog>().Instance.Items.Single(x=>x.SqlName=="Manager");
            Assert.Equal(!visible,row.IsVisible);
            await dialogs.FindAll(".clay-column-settings-actions__main button")
                .Single(x=>x.TextContent.Trim()==(apply?"OK":"Отмена")).ClickAsync(new MouseEventArgs());
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Verify(false);
        var reads=view.Persons.CommandLog.Count;
        await Configure(true,false);
        Verify(false);
        Assert.Equal(reads,view.Persons.CommandLog.Count);
        await Configure(true,true);
        Verify(true);
        var afterApply=view.Persons.CommandLog.Count;
        await Configure(false,false);
        Assert.Equal(afterApply,view.Persons.CommandLog.Count);
        Verify(true);
        await view.Find();
        Verify(true);
        foreach(var (sql,p) in view.Persons.CommandLog.Zip(view.Persons.ParameterLog))
        {
            var match=System.Text.RegularExpressions.Regex.Match(sql,@"КодРаспорядителя IN \(?@(\w+)");
            Assert.True(match.Success);
            Assert.Equal(7,p[match.Groups[1].Value]);
            Assert.Equal(91,p["Excluded1"]);
        }
    }

    /// <summary>Отмена удаления дополнительного условия сохраняет текст, фильтр и SQL следующего поиска.</summary>
    [Fact]
    public async Task CompositeCancel()
    {
        await using var view=new StoreStageScreen("StoreExcept=91",new(new(),false)
        {
            Respond=_=>Script.Rows(Script.Row(("Id",101),("Name","Dock"),("Iban","IB"),("Total",1)))
        });
        var dialogs=view.Render<MudDialogProvider>();
        await view.Find();
        Task Open()=>view.Click(".filter-tray-icon");
        async Task Close(Task pending,string command)
        {
            await dialogs.FindAll(".mud-dialog-actions button").Single(x=>x.TextContent.Trim()==command)
                .ClickAsync(new MouseEventArgs());
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        var opening=Open();
        dialogs.WaitForElement(".clay-filter-group--root");
        dialogs.FindAll("button").Single(x=>x.TextContent.Contains("Доп. условие")).Click();
        view.Popovers.WaitForElement(".mud-menu-item");
        await view.Popovers.FindAll(".mud-menu-item").Single(x=>x.TextContent.Contains("С IBAN"))
            .ClickAsync(new MouseEventArgs());
        await Close(opening,"OK");
        var reads=view.Persons.CommandLog.Count;
        var writes=view.Writes.Count;
        for(var pass=0;pass<2;pass++)
        {
            Assert.Contains("С IBAN",view.Page.Find(".filter-chip--composite").TextContent);
            var pending=Open();
            Assert.Contains("С IBAN",dialogs.WaitForElement(".clay-filter-leaf").TextContent);
            await dialogs.Find(".clay-filter-leaf button").ClickAsync(new MouseEventArgs());
            dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll(".clay-filter-leaf")));
            await Close(pending,"Отмена");
            Assert.Equal(reads,view.Persons.CommandLog.Count);
            Assert.Equal(writes,view.Writes.Count);
        }
        await view.Find();
        Assert.True(view.Persons.CommandLog.Count > reads);
        Assert.Contains("Iban IS NOT NULL",view.Persons.CommandLog.Last());
        Assert.Equal(91,view.Persons.ParameterLog.Last()["Excluded1"]);
        Assert.Contains("С IBAN",view.Page.Find(".filter-chip--composite").TextContent);
    }
}
