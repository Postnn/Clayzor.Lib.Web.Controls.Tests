using Clayzor.Lib.Entities.PersonTypes;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Kesco.App.Web.Themes.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки разовой выдачи, адресов возврата и страниц назначений.</summary>
public sealed class ThemeIssueTests
{
    /// <summary>Отсутствующую координату нельзя расширить до всех значений.</summary>
    [Theory]
    [InlineData("?uid=&catid=&thid=", null, null, null)]
    [InlineData("?UID=5&CatID=1&thid=0&other=1", 5, 1, 0)]
    [InlineData("?uid=5&catid=0&thid=12", 5, 0, 12)]
    [InlineData("?uid=5&catid=1", 5, 1, null)]
    public void ParseIssue(string query, int? employee, int? catalog, int? theme) =>
        Assert.Equal(new GrantEntry(employee,catalog,theme), GrantEntry.Parse(new Uri("http://localhost/add.aspx"+query)));

    /// <summary>Повтор и подмена координат не создают допустимую область.</summary>
    [Theory]
    [InlineData("uid=0")]
    [InlineData("uid=1&UID=2")]
    [InlineData("catid=-2")]
    [InlineData("thid=bad")]
    public void Invalid(string query) =>
        Assert.Throws<FormatException>(() => GrantEntry.Parse(new Uri("http://localhost/add.aspx?"+query)));

    /// <summary>Выбор по одному и по нескольким ключам использует явный формат независимо от адреса окна.</summary>
    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    public void ItemFormat(string mode)
    {
        var query = $"?return={mode}&requestId={Guid.NewGuid():N}&returnOrigin=http://localhost:5024";
        foreach (var format in new string?[] { null, "ids", "items" })
        {
            var suffix = query + (format == null ? "" : "&returnformat="+format);
            Assert.Equal(format, SearchEntry.Parse(new Uri("http://localhost/search"+suffix)).ReturnFormat);
            foreach (var path in new[] { "ListCatalogs.aspx", "ListTypes.aspx" })
                Assert.Equal(format, ListEntry.Parse(new Uri("http://localhost/"+path+suffix)).ReturnFormat);
        }
    }

    /// <summary>При равных значениях порядок страниц однозначен, обновление не теряет строк.</summary>
    [Theory]
    [InlineData("EmployeeName")]
    [InlineData("Catalog")]
    [InlineData("Theme")]
    [InlineData("Responsible")]
    [InlineData("Author")]
    [InlineData("Edited")]
    public void Pages(string column)
    {
        var rows = Enumerable.Range(1,47).Select(id => new ThemeAssignment
        {
            Id=id, EmployeeName=$"Сотрудник {id%3}", CatalogId=1, CatalogName=$"Каталог {id%4}",
            ThemeId=1, ThemeName=$"Тема {id%3}", Responsible=id%2==0, Author=$"Автор {id%4}",
            Edited=new DateTime(2026,1,1).AddDays(id%5)
        }).ToArray();
        foreach (var desc in new[] { true, false })
        {
            SortColumn[] order = [new(column,desc)];
            var pages = Enumerable.Range(1,3).Select(page => AssignmentPage.Read(rows,order,page,20).ToArray()).ToArray();
            Assert.Equal(new[] {20,20,7},pages.Select(x => x.Length));
            var all = pages.SelectMany(x => x).Select(x => x.Id).ToArray();
            Assert.Equal(Enumerable.Range(1,47),all.Order());
            Assert.Equal(all,AssignmentPage.Read(rows.Reverse().ToArray(),order,1,47).Select(x => x.Id));
            Assert.Empty(AssignmentPage.Read(rows,order,4,20));
        }
    }
}
