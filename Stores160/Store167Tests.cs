using Bunit;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Select;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Web;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>ST-025. Владелец получает только подтверждённые стороны и реквизиты.</summary>
public sealed class Store167Tests
{
    /// <summary>Отмена ввода не очищает договор и подразделение, явное удаление очищает.</summary>
    [Theory, InlineData("Хранитель",8), InlineData("Распорядитель",7)]
    public async Task CancelParty(string field,int expected)
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store.aspx?id=42");
        using var remote=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            var response=StoreUiBrowserTests.Reply(cmd);
            if(cmd.CommandText==SQLQueries.StoreCardRead)response.Rows![0]["Agreement"]=61;
            return response;
        }};
        StoreActionTests.Setup(b,nav,remote,remote);
        var page=b.Render<StoreEditor>();
        IRenderedComponent<StoreField> Field(string name)=>page.FindComponents<StoreField>().Single(x=>x.Instance.Label==name);
        int? Code(string name)=>Field(name).Instance.Value;
        bool Enabled()=>!page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Применить").HasAttribute("disabled");
        var input=Field(field).Find("input");
        var original=input.GetAttribute("value");
        Assert.Equal(expected,Code(field));
        Assert.Equal(61,Code("Договор"));
        Assert.Equal(5,Code("Подразделение распорядителя"));
        foreach(var edited in new[]{false,true})
        {
            if(edited)page.Find("#store-name").Input("Правка");
            input=Field(field).Find("input");
            await input.InputAsync(expected==8?"Ве":"Се");
            Assert.Equal(61,Code("Договор"));
            await input.KeyDownAsync(new KeyboardEventArgs{ Key="Escape" });
            await input.KeyDownAsync(new KeyboardEventArgs{ Key="Tab" });
            await input.BlurAsync();
            Assert.Equal(original,Field(field).Find("input").GetAttribute("value"));
            Assert.Equal(expected,Code(field));
            Assert.Equal(61,Code("Договор"));
            Assert.Equal(5,Code("Подразделение распорядителя"));
            Assert.Equal(edited,Enabled());
        }
        var picker=Field(field).FindComponent<ClaySelect<StoreOption,int?>>();
        await picker.InvokeAsync(picker.Instance.ClearAsync);
        Assert.Null(Code(field));
        Assert.Null(Code("Договор"));
        if(expected==7)Assert.Null(Code("Подразделение распорядителя"));
        Assert.Equal("Правка",page.Find("#store-name").GetAttribute("value"));
        Assert.DoesNotContain(SQLQueries.StoreWrite,remote.CommandLog);
    }
}
