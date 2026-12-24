using Bunit;
using Kesco.App.Web.Stores.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Прямой способ поиска имеет приоритет над подсказкой другой семьи.</summary>
public sealed class Store152MixedModes
{
    /// <summary>Согласованные режимы допустимы, противоречивые отклоняются до SQL.</summary>
    [Theory,InlineData("StoreHowSearch=0&StoreSrchTextMode=17",17),
        InlineData("StoreHowSearch=1&StoreSrchTextMode=15",15),
        InlineData("StoreHowSearch=0&_StoreSrchTextMode=23",17),
        InlineData("_StoreHowSearch=0&StoreSrchTextMode=21",21),
        InlineData("StoreHowSearch=0&StoreSrchTextMode=15",0)]
    public async Task Resolve(string modes,int expected)
    {
        var query="Search=pear&"+modes;
        using var users=new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows()]),false);
        using var db=new ScriptedConnection(new([Script.Rows()]),false);
        await using var view=new Store146Screen(query,users,db);
        StoreSearchEntry Parse()=>StoreSearchEntry.Parse(new Uri("http://localhost/Search?"+query));
        if(expected==0)
        {
            var ex=Assert.Throws<FormatException>(()=>Parse());
            Assert.Contains("StoreHowSearch",ex.Message);
            Assert.Contains("StoreSrchTextMode",ex.Message);
            Assert.DoesNotContain("pear",ex.Message);
            Assert.Empty(users.CommandLog);
            Assert.Empty(db.CommandLog);
            Assert.Empty(view.Page.FindAll(Store146Screen.Button));
            return;
        }
        var filter=Parse().Filter.Text!;
        Assert.Equal(expected,filter.Mode);
        Assert.Equal("pear",filter.Value);
        await view.BeginFind();
        Assert.Contains(db.ParameterLog.Single().Values,x=>x is string s && s.Contains("pear"));
    }

    /// <summary>Подсказка кода не добавляет OR к обязательной проверке пустоты.</summary>
    [Theory, InlineData(23), InlineData(24)]
    public async Task NumericHint(int mode)
    {
        var query=$"_Search=211&StoreSrchTextMode={mode}";
        using var users=new ScriptedConnection(new([Store146Screen.Employee(54),Script.Rows()]),false);
        using var db=new ScriptedConnection(new([Script.Rows()]),false);
        await using var view=new Store146Screen(query,users,db);
        await view.BeginFind();
        Assert.DoesNotContain("@Code",db.CommandLog.Single());
        Assert.Equal("",view.Text);
        Assert.Equal(mode,StoreSearchEntry.Parse(new Uri("http://localhost/Search?"+query)).Filter.Text!.Mode);
    }
}
