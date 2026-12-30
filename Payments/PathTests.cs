using Clayzor.Lib.Web.Controls.Components.Documents;
using Kesco.App.Web.Docs.Payments;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests.Payments;

/// <summary>Проверка конвейера без слушателей и подключения к архиву.</summary>
public class PathTests
{
    /// <summary>Приложение получает относительный маршрут, источник и контекст возврата раздельно.</summary>
    [Theory]
    [InlineData("/f2066.aspx")]
    [InlineData("/f2259.aspx")]
    [InlineData("/f2339.aspx")]
    [InlineData("/BC/default.aspx")]
    [InlineData("/BC/Import/uploader.ashx")]
    [InlineData("/BC/Export/Export.ashx")]
    [InlineData("/payment-print.css")]
    [InlineData("/js/payment.js")]
    public async Task Prefix(string path)
    {
        using var services=new ServiceCollection().AddLogging().AddRouting().BuildServiceProvider();
        var app=new ApplicationBuilder(services);
        PaymentPath.Use(app,"/payments");
        var seen=false;
        app.Run(context=>
        {
            seen=true;
            Assert.Equal("/payments",context.Request.PathBase.Value);
            Assert.Equal(path,context.Request.Path.Value);
            Assert.Equal("?docid=8&part=0",context.Request.QueryString.Value);
            return Task.CompletedTask;
        });
        var context=new DefaultHttpContext{RequestServices=services};
        context.Request.Path="/payments"+path;
        context.Request.QueryString=new("?docid=8&part=0");
        await app.Build()(context);
        Assert.True(seen);
        var input=PaymentEntry.Parse(new("http://localhost/payments/f2066.aspx?docid=8&part=0&other=1"));
        Assert.Equal(0,input.Input.Part);
        var next=new Uri(DocumentEntry.Address(new(input.Address),9,true));
        Assert.Equal("/payments/f2066.aspx",next.AbsolutePath);
        Assert.Contains("other=1",next.Query);
        Assert.Contains("Id=9",next.Query);
        Assert.DoesNotContain("part=",next.Query);
    }

    /// <summary>Префикс не допускает переход к другому хосту и двойную сегментацию.</summary>
    [Theory]
    [InlineData("//other")]
    [InlineData("/../file")]
    [InlineData("/x?key=1")]
    [InlineData("x")]
    public void InvalidPrefix(string value)
    {
        using var services=new ServiceCollection().BuildServiceProvider();
        Assert.Throws<InvalidOperationException>(()=>PaymentPath.Use(new ApplicationBuilder(services),value));
    }
}
