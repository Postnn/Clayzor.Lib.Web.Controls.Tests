using Clayzor.Lib.Entities.PersonTypes;
using Kesco.App.Web.Themes.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки режимов поиска и границ видимого дерева типов лиц.</summary>
public sealed class PersonThemeTests
{
    private static SearchEntry Open(string query) => SearchEntry.Parse(new Uri("http://localhost:5025/Themes/search.aspx?" + query));

    /// <summary>Ограничение не зависит от регистра. Просмотр, состав и назначения разделены.</summary>
    [Fact]
    public void SearchModes()
    {
        Assert.Equal(7, Open("catID=7").CatalogId);
        Assert.Equal(7, Open("catid=7").CatalogId);
        Assert.Equal(SearchMode.Browse, Open("").Mode);
        Assert.Equal(SearchMode.Catalog, Open("catID=7&editCat=1&return=3").Mode);
        Assert.Equal(SearchMode.Independent, Open("return=3").Mode);
        var rights = Open("themesrchmode=true&uid=31&catid=7");
        Assert.Equal(SearchMode.Assignments, rights.Mode);
        Assert.Equal(31, rights.RecipientId);
        Assert.Equal([2,4], Open("return=2&selectedid=2,4,2").Selected);
    }

    /// <summary>Неоднозначная область не превращается в запрос всех тем.</summary>
    [Theory]
    [InlineData("_catid=7")]
    [InlineData("catid=7,9")]
    [InlineData("catid=7&catID=9")]
    [InlineData("catid=")]
    [InlineData("catid=0")]
    [InlineData("catid=2147483648")]
    [InlineData("editCat=1&return=3")]
    [InlineData("catid=7&editCat=0")]
    [InlineData("catid=7&editCat=1&return=3&uid=8")]
    [InlineData("uid=4&UID=8")]
    [InlineData("return=0")]
    [InlineData("return=5")]
    public void InvalidScope(string query) => Assert.Throws<FormatException>(() => Open(query));

    /// <summary>Повторный запрос корней после поиска не добавляет посторонние темы.</summary>
    [Theory]
    [InlineData("Группа", 1)]
    [InlineData("Несуществующая", 0)]
    public async Task FilteredRoots(string term, int count)
    {
        PersonTheme[] rows = [new(1, "Группа", null, 1, 2, 1), new(2, "Другая", null, 3, 4, 1)];
        var query = "";
        var reads = 0;
        var tree = new PersonThemeTree(rows, () => query, _ => { reads++; return Task.FromResult(rows); });
        Assert.Equal(2, (await tree.LoadLevelAsync(new(null))).Nodes.Count);
        query = term;
        Assert.Equal(count, (await tree.LoadFilteredAsync("", new(), 100)).Nodes.Count);
        Assert.Empty((await tree.LoadLevelAsync(new(null))).Nodes);
        Assert.Equal(1, reads);
        query = "";
        Assert.Equal(2, (await tree.LoadLevelAsync(new(null))).Nodes.Count);
        Assert.Equal(2, reads);
    }

    /// <summary>Унаследованные конфликтующие отметки снимаются по одной, новый выбор нормализует ветку.</summary>
    [Theory]
    [InlineData(SearchMode.Multiple, false)]
    [InlineData(SearchMode.Hosted, false)]
    [InlineData(SearchMode.Independent, true)]
    public void BranchSelection(SearchMode mode, bool independent)
    {
        PersonTheme[] rows = [new(11,"Группа (1)",null,1,6,1), new(12,"Элемент",11,2,3,1),
            new(21,"Вторая",null,7,8,1), new(22,"Только просмотр",null,9,10,0)];
        var marks = new ThemeSelection(mode, [11,12,21]);
        marks.Toggle(rows[0], rows);
        Assert.Equal([12,21], marks.Ids);
        marks.Toggle(rows[0], rows);
        marks.Toggle(rows[3], rows);
        Assert.Equal(independent ? new[] {11,12,21} : [11,21], marks.Ids);
        marks.Toggle(rows[1], rows);
        Assert.Equal(independent ? new[] {11,21} : [12,21], marks.Ids);
    }

    /// <summary>Служебное исключение не вырезает подстроки и доступных детей.</summary>
    [Fact]
    public void WholeKeys()
    {
        PersonTheme[] rows = [new(179,"Иное",null,1,4,1),new(1179,"А",179,2,3,1),new(1790,"Б",null,5,6,1)];
        Assert.Equal([1179,1790], ThemeSelection.Visible(rows, SearchMode.Single).Select(x=>x.Id).ToArray());
        Assert.Equal(3, ThemeSelection.Visible(rows, SearchMode.Browse).Length);
        var expanded = ThemeSelection.Expanded([new(0,"Каталог",null,0,0,0),new(12,"А",null,1,2,1),
            new(120,"Б",null,3,6,1),new(121,"В",120,4,5,1)], "121,999,broken");
        Assert.True(expanded.SetEquals(["0","120","121"]));
    }

    /// <summary>Фиксированное пустое раскрытие, кодирование заявки и запрет чужого адресата.</summary>
    [Fact]
    public void ReturnContract()
    {
        var entry = Open("ThemeTreeTemplate=&_ThemeTreeTemplate=12&pID=7&pText=A%2BB%26");
        Assert.Equal("",entry.FixedTree);
        Assert.Equal("12",entry.FallbackTree);
        Assert.Null(entry.RequestUrl(null));
        Assert.Contains("p1=A%2BB%26",entry.RequestUrl("https://example.test/request"));
        const string query = "return=2&requestId=12345678123456781234567812345678&returnAck=1&returnOrigin=";
        Assert.NotNull(Open(query+"http://localhost:5024").RequestId);
        Assert.NotNull(Open(query+"http://localhost:5025").RequestId);
        Assert.Throws<FormatException>(()=>Open("return=1&returnAck=1"));
    }

    /// <summary>Адрес выбора из Persons не расширяет доверенные источники и не подменяет фильтры.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("27,45")]
    public void PersonsSelection(string ids)
    {
        const string origin = "http://localhost:5024";
        var address = new Uri($"http://localhost:5025/search?t=1&selectedid={ids}&return=2&requestId=ee34d53d9d1046ca911806d138755db1&returnOrigin=http%3A%2F%2Flocalhost%3A5024&returnAck=1");
        var entry = SearchEntry.Parse(address, [origin]);
        Assert.Equal(SearchMode.Multiple, entry.Mode);
        Assert.Equal(ids, string.Join(",", entry.Selected));
        Assert.Throws<FormatException>(() => SearchEntry.Parse(address, []));
        Assert.Equal("items", SearchEntry.Parse(new Uri(address + "&returnFormat=items")).ReturnFormat);
        Assert.Throws<FormatException>(() => SearchEntry.Parse(new Uri(address + "&returnFormat=bad")));
        var extra = SearchEntry.Parse(new Uri(address + "&T=2&extra=&extra=x"), [origin]);
        Assert.Equal(entry.RequestId, extra.RequestId);
        Assert.Equal(entry.Selected, extra.Selected);
        Assert.Equal(SearchMode.Browse, Open("t=2").Mode);
        Assert.Throws<FormatException>(() => SearchEntry.Parse(new Uri(address + "&REQUESTID=invalid"), [origin]));
        Assert.Throws<FormatException>(() => SearchEntry.Parse(new Uri(address + "&callbackUrl=https://example.com"), [origin]));
    }

    /// <summary>Невидимый родитель не появляется в выдаче. Цикл отклоняется.</summary>
    [Fact]
    public async Task VisibleTree()
    {
        PersonTheme[] rows = [new(2,"Дочерняя",1,2,3,1), new(1,"Группа",88,1,4,0), new(3,"Другая",null,5,6,1)];
        var tree = new PersonThemeTree(rows, () => "доч", _ => Task.FromResult(rows));
        var roots = await tree.LoadLevelAsync(new(null));
        Assert.Equal(["1","3"], roots.Nodes.Select(x => x.Id).ToArray());
        Assert.Null(roots.Nodes[0].ParentId);
        Assert.Equal("2", Assert.Single((await tree.LoadLevelAsync(new(roots.Nodes[0]))).Nodes).Id);
        var filtered = await tree.LoadFilteredAsync("", new(), 1);
        Assert.Equal(["1","2"], filtered.Nodes.Select(x => x.Id).ToArray());
        Assert.False(filtered.Nodes[0].IsMatch);
        Assert.True(filtered.Nodes[1].IsMatch);
        Assert.Throws<FormatException>(() => new PersonThemeTree([rows[0], rows[1] with { Parent=2 }], () => "", _ => Task.FromResult(rows)));
    }
}
