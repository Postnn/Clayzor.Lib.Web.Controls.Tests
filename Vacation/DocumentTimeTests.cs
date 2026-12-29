using Bunit;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Kesco.App.Web.Docs.Vacation.Services;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>ЭФ-11. Одно UTC-событие имеет ту же календарную границу в истории и у сообщения.</summary>
public sealed class DocumentTimeTests
{
    /// <summary>Москва и сезонная зона на двух сторонах перехода даты и летнего времени.</summary>
    [Theory]
    [InlineData("Europe/Moscow",1,"02.01.2027 01:30:07")]
    [InlineData("Europe/Tallinn",1,"02.01.2027 00:30:07")]
    [InlineData("Europe/Tallinn",7,"02.07.2027 01:30:07")]
    [InlineData(null,1,"01.01.2027 22:30:07 UTC")]
    [InlineData("Unknown/Zone",1,"01.01.2027 22:30:07 UTC")]
    public async Task StaticTimesAndMessage(string? name,int month,string expected)
    {
        var f=new VacationFixture();
        var utc=new DateTime(2027,month,1,22,30,7,DateTimeKind.Unspecified);
        var sign=new DocumentSignature(new(17,31,null,202,222,utc,SignatureKind.Ordinary),"Подписал","Автор","Сотрудник",true);
        f.Store.Mutate(31,s=>s with { Signs=new(31,1,new Dictionary<short,SignAccess>(),[sign],[sign.Fact],[],false,true) });
        var screen=new VacationScreen(await f.Editors.OpenAsync(31,true,default),f,f.Store);
        var zone=DocumentTime.Resolve(name);
        var url=DocumentEntry.Address(new("http://localhost/Holiday.aspx?Id=1&tz=Etc%2FUTC"),31,true,true,zone);
        var entry=DocumentEntry.Parse(new(url));
        Assert.Equal(expected,DocumentTime.Display(utc,entry.ClientZone));
        await using var b=DocumentRecoveryTests.Host(f);
        var page=b.Render<ClayDocumentPrint>(parameters=>parameters
            .Add(x=>x.View,screen.View).Add(x=>x.ClientZone,entry.ClientZone)
            .Add(x=>x.Messages,[new("Отправитель","Получатель","Текст",DateTime.SpecifyKind(utc,DateTimeKind.Utc))])
            .AddChildContent("01.03.2027"));
        Assert.Equal(new[]{expected,expected},page.FindAll("time").Select(x=>x.TextContent));
        Assert.Empty(page.FindAll("script,button,a,input,select,form,textarea,[onclick]"));
        Assert.Contains("01.03.2027",page.Markup);
        Assert.Equal(0,f.Store.SignWrites);
    }

    /// <summary>Неоднозначный адрес отклоняется. У незнакомой зоны обязательна явная пометка UTC.</summary>
    [Fact]
    public void AmbiguousAndMissingZone()
    {
        Assert.Throws<FormatException>(()=>DocumentEntry.Parse(new("http://localhost/?id=31&prn=yes&tz=UTC&TZ=Europe%2FMoscow")));
        Assert.Null(DocumentEntry.Parse(new("http://localhost/?id=31&tz=Europe%2FMoscow")).ClientZone);
        Assert.Null(DocumentEntry.Parse(new("http://localhost/?id=31&prn=yes&tz=..%2F..%2F")).ClientZone);
        var zone=DocumentTime.Resolve("Europe/Tallinn");
        Assert.Equal("28.03.2027 02:59:59",DocumentTime.Display(new(2027,3,28,0,59,59),zone));
        Assert.Equal("28.03.2027 04:00:00",DocumentTime.Display(new(2027,3,28,1,0,0),zone));
    }
}
