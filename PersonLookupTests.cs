using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.PersonTypes;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.PersonTypes;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Контракт источников типов лиц и зависимость от каталога.</summary>
public sealed class PersonLookupTests
{
    /// <summary>Равные числа разных справочников не равны как ключи.</summary>
    [Fact]
    public void KeysHaveSeparateDomains()
    {
        object[] keys = [new CatalogKey(7), new ThemeKey(7), new PersonTypeKey(7), new PersonTypeGrantKey(7), new ThemeRecipientKey(7)];
        Assert.Equal(keys.Length, keys.Distinct().Count());
    }

    /// <summary>Код учитывается только для одного короткого числа.</summary>
    [Fact]
    public void ParseTerms()
    {
        Assert.Equal(123, PersonTypeLookup.ShortCode(PersonTypeLookup.Terms("123")));
        Assert.Null(PersonTypeLookup.ShortCode(PersonTypeLookup.Terms("1234567")));
        Assert.Null(PersonTypeLookup.ShortCode(PersonTypeLookup.Terms("123 код")));
        Assert.Equal(["Ёлка на горе", "7", "%", "_", "[x]"], PersonTypeLookup.Terms("\"Ёлка на горе\" №7 % _ [x]"));
        Assert.Throws<FormatException>(() => PersonTypeLookup.Terms(new string('а', 257)));
        Assert.Throws<FormatException>(() => PersonTypeLookup.Terms("!!!"));
    }

    private static ScriptEntry Options(int count) => Script.Rows(Enumerable.Range(1, count)
        .Select(id => Script.Row(("Id", id), ("Name", $"Тема {id}"))).ToArray());

    /// <summary>Старый ответ расширенного поиска не меняет новую область.</summary>
    [Fact]
    public async Task SwitchCatalogDuringExternalSearch()
    {
        using var remote = new ScriptedConnection(new([Options(1), Script.Rows(), Options(1)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var source = new PersonTypeSelectDataSource(new(db), PersonLookupKind.Theme);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["URI_theme_search"] = "http://localhost:5025/Search.aspx",
            ["URI_theme_form"] = "http://localhost:5025/theme.aspx"
        }).Build();
        Assert.NotNull(await source.SetCatalogAsync(new(7), 1));
        var deferred = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = source.ChooseAsync(config, 32, "а+&", (url, _) =>
        {
            Assert.Contains("catid=7", url);
            Assert.Contains("search=%D0%B0%2B%26", url);
            return deferred.Task;
        });
        Assert.Null(await source.SetCatalogAsync(new(9), 1));
        deferred.SetResult(1);
        Assert.Null(await old);
        Assert.Equal(2, remote.CommandLog.Count);
        Assert.Equal(7, remote.ParameterLog[0]["Catalog"]);
        Assert.Equal(9, remote.ParameterLog[1]["Catalog"]);
        Assert.Null(await source.SetCatalogAsync(null, null));
        var current = await source.ChooseAsync(config, 32, "", (url, _) =>
        {
            Assert.DoesNotContain("catid", url);
            return Task.FromResult<int?>(1);
        });
        Assert.Equal(1, current?.Id);
        Assert.Null(await source.DetailsAsync(config, 0));
        Assert.Equal(3, remote.CommandLog.Count);
    }

    /// <summary>Один вызов по кнопке. Неподтверждённый текст и потерянный ID не открывают карточку.</summary>
    [Fact]
    public async Task PopupAndDetailsRespectScope()
    {
        await using var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        using var remote = new ScriptedConnection(new([Options(2), Options(1), Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var source = new PersonTypeSelectDataSource(new(db), PersonLookupKind.Theme);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["URI_theme_form"] = "http://localhost:5025/theme.aspx"
        }).Build();
        await source.SetCatalogAsync(new(7), null);
        var field = ctx.Render<ClaySelect<PersonTypeOption, int?>>(b => b.Add(x => x.DataSource, source)
            .Add(x => x.ValueSelector, x => (int?)x.Id).Add(x => x.TextSelector, x => x.Name));
        field.Find("input").Input("Тема");
        await field.Find(".clay-select-button").ClickAsync(new MouseEventArgs());
        Assert.Equal(2, field.FindAll(".clay-select-option").Count);
        Assert.Null(await source.DetailsAsync(config, field.Instance.Value));
        Assert.Single(remote.CommandLog);
        Assert.Equal("http://localhost:5025/theme.aspx?id=1", await source.DetailsAsync(config, 1));
        await source.SetCatalogAsync(new(9), null);
        Assert.Null(await source.DetailsAsync(config, 1));
        Assert.Equal(9, remote.ParameterLog.Last()["Catalog"]);
    }

    /// <summary>Ключ карточки сотрудника — employeeId. Нельзя подтвердить исторического сотрудника для назначения.</summary>
    [Fact]
    public async Task EmployeeDetailsRequireActiveTarget()
    {
        Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();
        static ScriptEntry EmployeeRow(int state) => Script.Rows(Script.Row(("КодСотрудника", 7), ("Сотрудник", "Пример"), ("Состояние", state)));
        using var remote = new ScriptedConnection(new([EmployeeRow(0), EmployeeRow(3), EmployeeRow(3)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var source = new ThemeEmployeeSource(db);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["URI_user_form"] = "http://localhost:5022/employee",
            ["URI_user_search"] = "http://localhost:5022/search"
        }).Build();
        Assert.Equal("http://localhost:5022/employee?employeeId=7", await source.DetailsAsync(config, 7));
        Assert.Null(await source.ChooseAsync(config, 17, "Пример", (url, _) =>
        {
            Assert.Contains("return=1&clid=17", url);
            Assert.Contains("userstate=3", url);
            Assert.DoesNotContain("AccountDisabled",url);
            return Task.FromResult<int?>(7);
        }));
        Assert.NotNull(await new ThemeEmployeeSource(db, true).GetByIdAsync(7));
        Assert.Empty((await source.SearchAsync(new() { SearchText = "один два три четыре" })).Items);
        Assert.Equal(3, remote.CommandLog.Count);
    }

    /// <summary>Users получает только ограничение состояния, а SQL подсказок проверяет и учётную запись.</summary>
    [Fact]
    public async Task EmployeeAccountScope()
    {
        var address = ThemeEmployeeSource.SearchUrl(new Uri("http://localhost:5022/search?userstate=1&search=old&clid=7"), "А+Б");
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(address).Query);
        Assert.Equal("3", Assert.Single(query["userstate"]));
        Assert.Equal("А+Б", Assert.Single(query["search"]));
        Assert.Equal("7", Assert.Single(query["clid"]));
        using var remote = new ScriptedConnection(new([Script.Rows(),Script.Rows()]), false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var source = new ThemeEmployeeSource(db);
        await source.SearchAsync(new() { SearchText = "Белов" });
        Assert.Null(await source.GetByIdAsync(3110));
        Assert.Equal(2,remote.CommandLog.Count);
        Assert.All(remote.CommandLog,sql =>
        {
            Assert.Contains("e.Состояние=0",sql);
            Assert.Contains("e.AccountDisabled=0",sql);
            Assert.Contains("e.AccountExpires>GETUTCDATE()",sql);
            Assert.Contains("DATALENGTH(e.SID)>0",sql);
            Assert.Contains("RTRIM(e.Login)",sql);
        });
    }

    /// <summary>Users подтверждает выбор до проверки возможности выдать право. Подсказки остаются строгими.</summary>
    [Theory]
    [InlineData(0, "учётной записи")]
    [InlineData(1, "Работает")]
    [InlineData(2, "Работает")]
    public async Task ExternalEmployeeRemainsSelected(int status,string reason)
    {
        Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();
        using var remote = new ScriptedConnection(new([Script.Rows(), Script.Rows(Script.Row(
            ("КодСотрудника",7),("Сотрудник","Пример"),("Состояние",status))), Script.Rows()]), false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var source = new ThemeEmployeeSource(db,acceptUsersSelection:true);
        Assert.Empty((await source.SearchAsync(new() { SearchText="Пример" })).Items);
        var selected = await source.GetByIdAsync(7);
        Assert.NotNull(selected);
        Assert.Contains(reason,await Clayzor.Lib.Entities.PersonTypes.ThemeEmployees.AssignmentWarningAsync(db,selected,default));
        Assert.Equal(false,remote.ParameterLog[0]["History"]);
        Assert.Equal(true,remote.ParameterLog[1]["History"]);
    }

    /// <summary>Единственная строка при переполнении не принимается по Enter.</summary>
    [Theory]
    [InlineData(0, 8, null)]
    [InlineData(1, 8, 1)]
    [InlineData(2, 8, null)]
    [InlineData(2, 1, null)]
    public async Task EnterRequiresCompleteResult(int count, int limit, int? expected)
    {
        await using var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        using var remote = new ScriptedConnection(new([Options(count)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var source = new PersonTypeSelectDataSource(new(db), PersonLookupKind.Theme);
        var field = ctx.Render<ClaySelect<PersonTypeOption, int?>>(b => b
            .Add(x => x.Options, new ClaySelectOptions { AutoSelectSingle = true, MaxItems = limit })
            .Add(x => x.DataSource, source).Add(x => x.ValueSelector, x => (int?)x.Id).Add(x => x.TextSelector, x => x.Name));
        field.Find("input").Input("Тем");
        await field.Find("input").KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal(expected, field.Instance.Value);
        Assert.Single(remote.CommandLog);
        Assert.Equal(limit + 1, remote.ParameterLog.Single()["Take"]);
        if (expected.HasValue)
        {
            field.Find("input").Input("Новый");
            Assert.Null(field.Instance.Value);
            field.Find("input").KeyDown(new KeyboardEventArgs { Key = "Escape" });
            Assert.Equal(1, field.Instance.Value);
            Assert.Equal("Тема 1", field.Find("input").GetAttribute("value"));
            field.Find("input").Input("");
            field.Find("input").Blur();
            Assert.Null(field.Instance.Value);
        }
    }
}
