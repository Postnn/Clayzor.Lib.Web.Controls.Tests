using Bunit;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Границы восстановления профиля после частичной записи.</summary>
public sealed class StoreRepairProfileTests
{
    /// <summary>Не заменяем повреждённое обязательное ограничение полным поиском.</summary>
    [Theory,InlineData("Manager"),InlineData("Query")]
    public async Task Missing(string flag)
    {
        var profile=new Dictionary<string,string>{{"StoreSrchChecked",flag}};
        await using var v=new StoreStageScreen("clid=11",new(new(),false),profile:profile);
        Assert.Empty(v.Page.FindAll(Store146Screen.Button));
        Assert.Empty(v.Persons.CommandLog);
        Assert.Empty(v.Writes);
        Assert.Single(profile);
    }

    /// <summary>При смене сотрудника перед записью режима новый флаг не становится действующим.</summary>
    [Fact]
    public async Task Changed()
    {
        var profile=new Dictionary<string,string>{{"StoreSrchManager","71"}};
        await using var v=new StoreStageScreen("clid=11",new(new([Script.Rows()]),false),profile:profile);
        await v.Click(".store-expand");
        await v.Click("[data-condition='Manager'] [role=checkbox]");
        v.Actor=87;
        await v.Find();
        Assert.Empty(v.Page.FindAll(Store146Screen.Button));
        Assert.Empty(v.Writes);
        Assert.False(profile.ContainsKey("StoreSrchChecked"));
    }
}
