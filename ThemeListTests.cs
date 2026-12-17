using Clayzor.Lib.Entities.PersonTypes;
using Kesco.App.Web.Themes.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Границы выбора списка каталогов и разрешённых типов.</summary>
public sealed class ThemeListTests
{
    private static ListEntry Parse(string path) => ListEntry.Parse(new Uri("http://localhost:5025/Themes/" + path));
    private static PersonTypeOption Item(int id) => new() { Id = id, Name = "Каталог" };

    /// <summary>Предвыбор ID доступен только в множественном списке типов.</summary>
    [Fact]
    public void Modes()
    {
        Assert.Equal(SearchMode.Browse, Parse("ListCatalogs").Mode);
        Assert.Equal(SearchMode.Single, Parse("ListCatalogs?t=9&t=8&RETURN=1").Mode);
        Assert.Equal(7, Parse("ListTypes?other=x&OTHER=y&CATID=7").Catalog);
        Assert.Empty(Parse("ListCatalogs.aspx?return=2&ids=801").Preselected);
        Assert.Empty(Parse("ListTypes?return=1&ids=801").Preselected);
        Assert.Equal([801,802], Parse("ListTypes.aspx?return=2&ids=801,802,801").Preselected);
        Assert.Throws<FormatException>(() => Parse("ListTypes?catID=7&catid=9"));
        Assert.Throws<FormatException>(() => Parse("ListTypes?catid=0"));
        Assert.Throws<FormatException>(() => Parse("ListTypes?return=2&ids=1,bad"));
    }

    /// <summary>Единственный доступный каталог имеет приоритет над сохранённым. Явное ограничение обязательно.</summary>
    [Fact]
    public void InitialCatalog()
    {
        var entry = Parse("ListTypes");
        Assert.Null(entry.InitialCatalog([], 7));
        Assert.Equal(9, entry.InitialCatalog([Item(9)], 7));
        Assert.Equal(7, entry.InitialCatalog([Item(7), Item(9)], 7));
        Assert.Null(entry.InitialCatalog([Item(7), Item(9)], 11));
        Assert.Throws<FormatException>(() => Parse("ListTypes?catid=7").InitialCatalog([Item(9)], 9));
    }

    /// <summary>Граница каталога, одинаковые подписи и повторное чтение прав.</summary>
    [Fact]
    public void VerifyPairs()
    {
        AvailablePersonType[] pairs = [new(801,7,12,"А","Тип"), new(802,9,12,"Б","Тип"), new(803,7,13,"А","Тип")];
        var rows = ListEntry.Options([..pairs, pairs[0]], 7);
        Assert.Equal([801,803], rows.Select(x => x.Id).ToArray());
        Assert.Equal(802, Assert.Single(ListEntry.Options(pairs, 9)).Id);
        Assert.True(ListEntry.CanSend(rows, rows, []));
        Assert.False(ListEntry.CanSend(rows, [], []));
        Assert.False(ListEntry.CanSend(rows, rows, [802]));
        Assert.False(ListEntry.CanSend(rows, [rows[1]], [801]));
        Assert.False(ListEntry.CanSend(rows, [rows[0] with { Name="Другое" }], [801]));
        Assert.True(ListEntry.CanSend(rows, rows, [803,801]));
    }
}
