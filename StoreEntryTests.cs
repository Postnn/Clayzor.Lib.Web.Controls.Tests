using Kesco.App.Web.Stores.Services;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки входов Stores и запроса каталога без обращения к рабочим данным.</summary>
public sealed class StoreEntryTests
{
    /// <summary>В старом поиске пустой прямой ключ подавляет подсказку, но не исключения.</summary>
    [Fact]
    public void EmptySearchKey()
    {
        var entry = StoreSearchEntry.Parse(Address("Search=&_Search=hint&StoreType=&_StoreType=4&StoreExcept=&_StoreExcept=41&StoreSrchExceptions=42"));
        Assert.Equal("", entry.Search);
        Assert.Empty(entry.Types);
        Assert.Equal([41, 42], entry.Excluded);
        Assert.Equal("hint", StoreSearchEntry.Parse(Address("_Search=hint")).Search);
    }

    /// <summary>Лимит списка применяется до удаления дублей.</summary>
    [Fact]
    public void RepeatedStoreTypes()
    {
        var types = string.Join(",", Enumerable.Repeat("-1", 500));
        Assert.Equal([-1], StoreSearchEntry.Parse(Address("StoreType=" + types)).Types);
        Assert.Throws<FormatException>(() => StoreSearchEntry.Parse(Address("StoreType=" + types + ",1")));
    }

    /// <summary>Проверяет параметры итоговой команды при смешанном URL без обращения к рабочей базе.</summary>
    [Fact]
    public async Task MixedSearchCommand()
    {
        var entry = StoreSearchEntry.Parse(Address("Search=&_Search=hint&StoreExcept=41&_StoreSrchExceptions=42&StoreKindType=-2&StoreType=1"));
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("Id", 8), ("Total", 1)))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        await StoreDirectoryRow.ReadAsync(db, new Employee { Id = 4 }, entry.Search, 1, 50,
            entry.Excluded, entry.Kind, entry.Types, default);
        var args = Assert.Single(remote.ParameterLog);
        Assert.Equal(41, args["Excluded1"]);
        Assert.Equal(42, args["Excluded2"]);
        Assert.Equal(-2, args["Kind"]);
        Assert.Equal(false, args["FilterTypes"]);
        Assert.True(args["Pattern"] is null or DBNull);
        Assert.Contains("КодСклада NOT IN", Assert.Single(remote.CommandLog));
    }

    /// <summary>Формат без выбора не включает возврат. Контекст досье не заменяет код склада.</summary>
    [Fact]
    public void DossierReturn()
    {
        var card = StoreCardEntry.Parse(new Uri("http://localhost/Store.aspx?id=101&sectionId=15&CLID=7&RETURN=1&returnFormat=items"));
        Assert.Equal(101, card.Id);
        Assert.Equal(15, card.SectionId);
        Assert.Equal(7, card.ClientId);
        Assert.True(card.ReturnOptions.Selection);
        Assert.True(card.ReturnOptions.Items);
        Assert.False(StoreReturnOptions.Parse(new StoreParameters(Address("returnFormat=items"))).RequiresReceiver);
        var legacy = StoreReturnOptions.Parse(new StoreParameters(Address("return=1")));
        Assert.True(legacy.Selection);
        Assert.False(legacy.Items);
    }

    /// <summary>Параметры MVC не активируют запрос каталога или отправку.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void MvcReceiver(int mode)
    {
        var uri = Address($"mvc={mode}&callbackUrl=%2Ftest%3Fa%3D1%26b%3D2&control=field&multiReturn=1");
        var options = StoreReturnOptions.Parse(new StoreParameters(uri));
        Assert.Equal(mode, options.Mvc);
        Assert.Equal("/test?a=1&b=2", options.CallbackUrl);
        Assert.Equal("field", options.Control);
        Assert.Equal("1", options.MultiReturn);
        Assert.False(options.Selection);
        Assert.Throws<FormatException>(() => StoreSearchEntry.Parse(uri));
    }

    /// <summary>Тип отчёта, контекст и выделение разбираются независимо.</summary>
    [Fact]
    public void OrderSelection()
    {
        var entry = StoreOrderEntry.Parse(new Uri("http://localhost/StoreOrder.aspx?id=10&clid=7&Selected=201%2C101,201"));
        Assert.Equal(10, entry.ReportId);
        Assert.Equal(7, entry.ClientId);
        Assert.Equal([201, 101], entry.Selected);
        Assert.Empty(StoreOrderEntry.Parse(Address("selected=")).Selected);
        var large = string.Join(",", Enumerable.Range(1, 501));
        Assert.Throws<FormatException>(() => StoreOrderEntry.Parse(Address("selected=" + large)));
    }

    /// <summary>Повреждённое выделение нельзя принимать как пустой список складов.</summary>
    [Theory]
    [InlineData("selected=101,abc")]
    [InlineData("selected=101&SELECTED=201")]
    [InlineData("selected=0")]
    public void InvalidOrderSelection(string query) =>
        Assert.Throws<FormatException>(() => StoreOrderEntry.Parse(new Uri("http://localhost/StoreOrder.aspx?id=10&" + query)));

    private static Uri Address(string query) => new("http://localhost:5026/Search.aspx?" + query);

    /// <summary>Переданное значение, настройка, подсказка и значение по умолчанию не смешиваются.</summary>
    [Fact]
    public void ParameterPriority()
    {
        var direct = new StoreParameters(Address("StoreManager=7&_StoreManager=9"));
        Assert.Equal(new StoreValue("7", StoreOrigin.Direct), direct.Resolve("StoreManager","8"));
        var hint = new StoreParameters(Address("_storemanager=9"));
        Assert.Equal(new StoreValue("8", StoreOrigin.Saved), hint.Resolve("StoreManager","8"));
        Assert.Equal(new StoreValue("9", StoreOrigin.Suggested), hint.Resolve("StoreManager"));
        Assert.Null(hint.Read("StoreManager"));
        Assert.Equal("", new StoreParameters(Address("StoreManager=")).Read("StoreManager"));
    }

    /// <summary>Декодирование один раз, исключения двух семейств, посторонние параметры и формат без выбора.</summary>
    [Fact]
    public void SearchScope()
    {
        var entry = StoreSearchEntry.Parse(Address("Search=А%26Б%2B%2520&CLID=7&StoreExcept=41&_StoreSrchExceptions=42,41&x=1&x=2&returnFormat=items"));
        Assert.Equal("А&Б+%20", entry.Search);
        Assert.Equal(7, entry.ClientId);
        Assert.Equal([41,42],entry.Excluded);
    }

    /// <summary>Некорректный адрес не снимает ограничение.</summary>
    [Theory]
    [InlineData("StoreExcept=1,abc")]
    [InlineData("StoreSrchExceptions=1,0")]
    [InlineData("clid=1&CLID=2")]
    [InlineData("clid=-5")]
    [InlineData("return=1&returnFormat=items")]
    [InlineData("return=0&RETURN=1")]
    [InlineData("mvc=1&returnFormat=items")]
    [InlineData("requestId=42")]
    [InlineData("StoreManager=7&StoreSrchExceptions=42")]
    public void BadSearch(string query) =>
        Assert.Throws<FormatException>(() => StoreSearchEntry.Parse(Address(query)));

    /// <summary>Ошибочный ID не открывает создание. Даты проверяются календарно.</summary>
    [Theory]
    [InlineData("id=abc")]
    [InlineData("id=101&sectionId=15&SECTIONID=16")]
    [InlineData("id=101&return=1&returnFormat=invalid")]
    [InlineData("id=")]
    [InlineData("id=-1")]
    [InlineData("id=7&ID=9")]
    [InlineData("StoreValidFrom=20260229")]
    public void BadCard(string query) =>
        Assert.Throws<FormatException>(() => StoreCardEntry.Parse(Address(query)));

    /// <summary>Проверяем входы карточки, планирования и реквизитов независимо.</summary>
    [Fact]
    public void SeparateRoutes()
    {
        var search = StoreSearchEntry.Parse(Address("StoreKindType=-2&StoreType=1"));
        Assert.Equal(-2, search.Kind);
        Assert.Empty(search.Types);
        var card = StoreCardEntry.Parse(Address("StoreKindType=-2&StoreType=1&StoreValidFrom=20240229"));
        Assert.Equal("1", card.StoreType);
        Assert.Null(card.Kind);
        Assert.Equal(new DateOnly(2024,2,29), card.From);
        Assert.Equal(7, StoreOrderEntry.Parse(Address("id=7&personId=9")).ReportId);
        Assert.Equal(9, StorePersonEntry.Parse(Address("id=7&personId=9")).PersonId);
        Assert.Throws<FormatException>(() => StorePersonEntry.Parse(Address("id=7")));
    }

    /// <summary>Строки, границы страницы и список исключений передаются параметрами.</summary>
    [Fact]
    public async Task DirectoryPage()
    {
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("Id",8), ("Name","А"), ("Total",51)))]),false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var row = Assert.Single(await StoreDirectoryRow.ReadAsync(db,new Employee { Id=4 },"А%_[",2,50,[41,42],null,[1,2],default));
        Assert.Equal(8,row.Id);
        Assert.Equal(51,row.Total);
        Assert.DoesNotContain("А%",Assert.Single(remote.CommandLog));
        var args = Assert.Single(remote.ParameterLog);
        Assert.Equal("%А~%~_~[%",args["Pattern"]);
        Assert.Equal(51L,args["Start"]);
        Assert.Equal(100L,args["Finish"]);
    }
}
