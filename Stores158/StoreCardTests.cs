using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.DALC;
using Kesco.App.Web.Stores.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Вход в карточку, правила и стороны договора.</summary>
public sealed class StoreCardTests
{
    /// <summary>Режим создания и недоступный ключ не взаимозаменяемы.</summary>
    [Fact]
    public async Task Read()
    {
        foreach(var prefix in new[]{"","id=0&"})
        {
            var c=StoreCardInput.Create(new Uri("http://fixture/Store?"+prefix+"_StoreValidFrom=20280229&_Search=ABC&StoreResidence=2&StoreContract=3"));
            Assert.Equal(new DateTime(2028,2,29),c.Start);
            Assert.Equal(c.Start,c.End);
            Assert.Equal("ABC",c.Name);
            Assert.Equal(2,c.Storage);
            Assert.Equal(3,c.Agreement);
        }
        Assert.Throws<FormatException>(()=>StoreCardInput.Create(new Uri("http://fixture/Store?id=42")));
        using var remote=new ScriptedConnection(new([Script.Rows(),Script.Rows(Script.Row(("Id",42),("Department",7),("Branch","West"),
            ("End",new DateTime(2028,2,29)),("Name",StoreRules.UnknownNumber)))]),false);
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>StoreCard.ReadAsync(db,new(){Id=8},42,default));
        var row=await StoreCard.ReadAsync(db,new(){Id=8},42,default);
        Assert.True(row.Unknown);
        Assert.Equal(7,row.Department);
        Assert.Equal("West",row.Branch);
        Assert.Equal(29,row.End!.Value.Day);
    }

    /// <summary>Банковские типы, открытые даты и очистка неприменимых значений.</summary>
    [Fact]
    public void Rules()
    {
        var c=new StoreCard{Type=21,Storage=3,Manager=1,Keeper=2,Resource=4,Name="A"};
        foreach(var type in Enumerable.Range(1,8))
        {
            var b=StoreRules.Transition(c,type,183) with{Keeper=2,Resource=183,Unknown=true};
            Assert.Null(b.Storage);
            var wire=StoreRules.Prepare(b,183);
            Assert.Equal(new string('_',21),wire.Name);
            Assert.Equal(wire.Name,wire.Iban);
            Assert.Equal("A",StoreRules.Prepare(b with{Unknown=false},183).Name);
        }
        var currency=c with{Type=2,Name="",Iban="IB"};
        Assert.Equal("IB",StoreRules.Prepare(currency,4).Iban);
        Assert.Throws<FormatException>(()=>StoreRules.Prepare(currency with{Iban=""},4));
        var cash=StoreRules.Transition(currency,11,4);
        Assert.Null(cash.Iban);
        Assert.Throws<FormatException>(()=>StoreRules.Prepare(c with{Type=22,Storage=null},4));
        var day=new DateTime(2028,2,29);
        Assert.Throws<FormatException>(()=>StoreRules.Prepare(c with{Start=day,End=day.AddDays(-1)},4));
        Assert.Equal(day,StoreRules.Prepare(c with{Start=day,End=day},4).End);
        Assert.Throws<FormatException>(()=>StoreRules.Prepare(c with{Type=9},4));
    }

    /// <summary>Роли не угадываются и не замещают ручной выбор.</summary>
    [Theory,InlineData(11),InlineData(12),InlineData(21)]
    public void Roles(int type)
    {
        var c=new StoreCard{Type=type};
        var pair=new StoreAgreement{First=4,Second=7};
        var filled=c with{Keeper=4,Manager=7};
        Assert.Equal(filled,pair.Fill(c));
        Assert.Equal(filled,pair.Fill(c with{Keeper=4}));
        Assert.Equal(c,(pair with{Other=true}).Fill(c));
        Assert.Equal(c,(pair with{Second=4}).Fill(c));
        Assert.Null(pair.Fill(c with{Keeper=5}).Manager);
        var fallback=new StoreAgreement{Parties=[4,7]};
        Assert.Equal(c,fallback.Fill(c));
        Assert.Equal(filled,fallback.Fill(c with{Manager=7}));
        Assert.False(StoreRules.Contract(c with{Keeper=4,Manager=4}));
    }
}
