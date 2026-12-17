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
