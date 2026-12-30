using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Clayzor.Lib.Web.Controls.Services;
using Microsoft.AspNetCore.WebUtilities;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Получатель выбора и проверка адресата на странице.</summary>
public sealed class StoreSelectionTests
{
    /// <summary>Однократная отправка с числовым кодом.</summary>
    [Theory,InlineData("А","IB","А/IB"),InlineData(null,"IB","IB"),InlineData("А",null,"А")]
    public async Task Item(string? name,string? iban,string expected)
    {
        await using var v=new StoreStageScreen("return=1&returnFormat=items&requestId="+Guid.NewGuid().ToString("N")+
            "&returnOrigin=http://localhost",new(new([Script.Rows(Script.Row(("Id",71),("Total",1),("Name",name!),("Iban",iban!)))]),false));
        const string send="claySelectAdvancedSearch.returnValue";
        v.JSInterop.Setup<bool>(send,_=>true).SetResult(true);
        await v.Find();
        await v.Click(".store-pick");
        await v.Click(".store-pick");
        var item=JsonSerializer.SerializeToElement(v.JSInterop.VerifyInvoke(send).Arguments[1])[0];
        Assert.Equal(71,item.GetProperty("value").GetInt32());
        Assert.Equal(expected,item.GetProperty("label").GetString());
        Assert.Empty(v.Writes);
    }

    /// <summary>Два диалога, редактируемые подсказки и одно обновление владельца.</summary>
    [Fact]
    public async Task Nested()
    {
        await using var v=new StoreStageScreen("clid=75&StoreSrchKeeper=7&StoreSrchManager=5,6&StoreSrchManagerMode=2&StoreSrchName=Dock%26A&StoreSrchText=other",
            new(new([Script.Rows()]),false));
        var service=v.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        const string open="claySelectAdvancedSearch.open";
        var first=v.Click(".clay-grid-service-add");
        var request=v.JSInterop.VerifyInvoke(open);
        var query=QueryHelpers.ParseQuery(new Uri((string)request.Arguments[0]!).Query);
        Assert.Equal("75",query["clid"]);
        Assert.Equal("7",query["_StoreKeeper"]);
        Assert.Equal("Dock&A",query["_StoreName"]);
        Assert.False(query.ContainsKey("_StoreManager") || query.ContainsKey("_Search"));
        var old=(string)request.Arguments[1]!;
        await service.CancelAsync(old);
        await first.WaitAsync(TimeSpan.FromSeconds(4));
        var second=v.Click(".clay-grid-service-add");
        var current=(string)v.JSInterop.Invocations.Last(x=>x.Identifier==open).Arguments[1]!;
        var data=JsonSerializer.SerializeToElement(new[]{new{value=42,label="Dock"}});
        Assert.Equal("Stale",await service.ApplyAsync(old,1,data));
        Assert.Empty(v.Persons.CommandLog);
        Assert.Equal("Accepted",await v.Page.InvokeAsync(()=>service.ApplyAsync(current,1,data)));
        await second.WaitAsync(TimeSpan.FromSeconds(4));
        await service.ApplyAsync(current,1,data);
        Assert.Single(v.Persons.CommandLog);
    }

    /// <summary>Профиль разработки Stores принимает точный адрес СЗ и сохраняет ограничение остальных источников.</summary>
    [Fact]
    public void MemoOrigin()
    {
        var directory=new DirectoryInfo(AppContext.BaseDirectory);
        while(directory!=null && !File.Exists(Path.Combine(directory.FullName,"Clayzor.sln")))directory=directory.Parent;
        Assert.NotNull(directory);
        var path=Path.Combine(directory.FullName,"src","Kesco.App.Web.Stores","Properties","launchSettings.json");
        using var settings=JsonDocument.Parse(File.ReadAllText(path));
        var profile=settings.RootElement.GetProperty("profiles").GetProperty("Development");
        var input=profile.GetProperty("environmentVariables").EnumerateObject()
            .ToDictionary(item=>item.Name.Replace("__",":"),item=>item.Value.GetString());
        var config=new ConfigurationBuilder().AddInMemoryCollection(input).Build();
        var allowed=ClayReturnOrigins.For(config,"Stores")??[];
        var address=new Uri(profile.GetProperty("applicationUrl").GetString()!);
        Assert.True(ClayReturnOrigins.Allows(address,"http://localhost:5030",allowed));
        Assert.True(ClayReturnOrigins.Allows(address,address.GetLeftPart(UriPartial.Authority),allowed));
        foreach(var other in new[]{"http://localhost:5031","http://localhost:5030/path","https://wrong.invalid"})
            Assert.False(ClayReturnOrigins.Allows(address,other,allowed));
    }

    /// <summary>Нет запросов с недоверенным origin.</summary>
    [Fact]
    public async Task Origin()
    {
        await using var v=new StoreStageScreen("return=1&returnFormat=items&requestId="+Guid.NewGuid().ToString("N")+
            "&returnOrigin=https://wrong.invalid",new(new(),false));
        Assert.Empty(v.Page.FindAll(Store146Screen.Form));
        Assert.Empty(v.Users.CommandLog);
    }
}
