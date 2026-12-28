using Clayzor.Lib.Entities.Documents;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Заголовок формы и вкладки по правилам DocPage для самостоятельной страницы.</summary>
public sealed class DocumentTitleTests
{
    /// <summary>Скрытое поле имени не подавляет уже сохранённое название.</summary>
    [Theory]
    [InlineData(true,"","Заявление на отпуск","123","Заявление на отпуск (Новый документ)")]
    [InlineData(true,"Поставка","Заказ","","Поставка (Новый документ)")]
    [InlineData(false,"","Заявление на отпуск","0007","Заявление на отпуск №0007 от 09.02.2027")]
    [InlineData(false,"Поставка","Заказ","А-01","Поставка №А-01 от 09.02.2027 (Заказ)")]
    [InlineData(false,"Поставка","Заказ","  ","Поставка от 09.02.2027 (Заказ)")]
    [InlineData(false,"Заказ","Заказ","","Заказ от 09.02.2027")]
    [InlineData(false,"","","","Документ от 09.02.2027")]
    public void SharedCaption(bool isNew,string name,string title,string number,string expected)
    {
        DocumentTypeInfo type=new(17,title,NumberMode.Manual,0,true,false,false,false,0,null,[]);
        var header=new DocumentHeader(new(2027,2,9),name,number,"",NumberChoice.Text);
        Assert.Equal(expected,header.Caption(type,isNew));
    }

    /// <summary>Резервный перевод и отсутствие некорректной даты.</summary>
    [Fact]
    public void FallbackAndLocalization()
    {
        DocumentTypeInfo type=new(17,"Заказ",NumberMode.Manual,0,true,false,false,false,0,null,[],EnglishTitle:"Order");
        var header=new DocumentHeader(default,"","","",NumberChoice.Without);
        Assert.Equal("Заказ",header.Caption(type,false,new("ru-RU")));
        Assert.Equal("Order",header.Caption(type,false,new("en-US")));
        Assert.Equal("Order",header.Caption(type,false,new("et-EE")));
        Assert.Equal("Order",header.Caption(type with { Title="" },false,new("ru-RU")));
    }
}
