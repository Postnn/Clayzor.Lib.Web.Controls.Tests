using System.Text.Json;
using Clayzor.Lib.Entities.PersonTypes;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Сравнение отбора с контрольными данными второго аудита Themes.</summary>
public sealed class ThemeAssignmentTests
{
    /// <summary>Все строки модели и 12 уточнений D07 учитываются до пагинации.</summary>
    [Fact]
    public void CompareLegacyAndD07()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Clayzor.sln"))) root = root.Parent;
        var path = Path.Combine(root!.FullName, "promts", "Themes", "evidence");
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(path,"filter_cases.json")));
        var data = doc.RootElement;
        var pairs = data.GetProperty("pairs").Deserialize<int[][]>()!;
        var rows = data.GetProperty("rows_EmployeeCatalogTheme").Deserialize<Dictionary<int,int?[]>>()!;
        var parents = data.GetProperty("parents").Deserialize<Dictionary<int,int?>>()!;
        var expected = File.ReadAllLines(Path.Combine(path,"filter_compare.csv")).Skip(1).ToArray();
        int i=0, changed=0;
        foreach (var item in data.GetProperty("cases").EnumerateArray())
        {
            int? Field(string key) => item.GetProperty(key).Deserialize<int?>();
            var filter = new AssignmentFilter(Field("employee"),Field("catalog"),Field("theme"));
            var ancestors = new HashSet<int>();
            for (var n=filter.Theme; n>0; n=parents[n.Value]) ancestors.Add(n.Value);
            var actual = rows.Where(pair =>
            {
                var r = pair.Value;
                return filter.Matches(new ThemeAssignment
                {
                    EmployeeId=r[0]!.Value, CatalogId=r[1], ThemeId=r[2],
                    Ancestor=ancestors.Contains(r[2] ?? -1),
                    HasSelectedTheme=pairs.Any(x=>x[0]==r[1] && x[1]==filter.Theme),
                    InSelectedCatalog=pairs.Any(x=>x[0]==filter.Catalog && x[1]==r[2])
                });
            }).Select(x=>x.Key).Order().ToArray();
            if (!actual.SequenceEqual(item.GetProperty("matchingRowIds").Deserialize<int[]>()!)) changed++;
            Assert.Equal(expected[i++].Split(';')[4], actual.Length==0 ? "–" : string.Join(",",actual));
        }
        Assert.Equal(72,i);
        Assert.Equal(12,changed);
    }

    /// <summary>Подпись не кешируется между вызовами, исключение не превращается в пустое значение.</summary>
    [Fact]
    public async Task CaptionIsCheckedEveryTime()
    {
        const string name = "Тема & <пример> «тест»";
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("Id",27),("Name",name))),
            Script.Rows(),Script.Error(SqlExceptionFactory.Create(53,"offline"))]),false);
        using var db = new Clayzor.Lib.DALC.DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var lookup = new PersonTypeLookup(db);
        Assert.Empty(await lookup.CaptionAsync(new(0)));
        Assert.Empty(remote.CommandLog);
        Assert.Equal(name,await lookup.CaptionAsync(new(27)));
        Assert.Empty(await lookup.CaptionAsync(new(27)));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>lookup.CaptionAsync(new(27)));
        Assert.Equal(3,remote.CommandLog.Count);
    }

    /// <summary>Адресат добавления проверяется независимо от фильтра видимых строк.</summary>
    [Fact]
    public void AddRouting()
    {
        var file = new DirectoryInfo(AppContext.BaseDirectory);
        while (file != null && !File.Exists(Path.Combine(file.FullName,"Clayzor.sln"))) file = file.Parent;
        var rows = File.ReadAllLines(Path.Combine(file!.FullName,"promts","Themes","evidence","routing.csv")).Skip(1).ToArray();
        Assert.Equal(18,rows.Length);
        foreach (var line in rows)
        {
            var values = line.Split(';');
            int? Key(int index) => values[index] switch { "–"=>null,"0"=>0,"ID"=>7,_=>throw new FormatException() };
            var expected = values[3] switch
            {
                "Скрыто"=>AssignmentAction.None, "F08"=>AssignmentAction.CatalogsByTheme,
                "F09"=>AssignmentAction.ThemesByCatalog, "T07 одна строка"=>AssignmentAction.Direct,
                _=>throw new FormatException()
            };
            Assert.Equal(expected,new AssignmentFilter(Key(0),Key(1),Key(2)).Action);
        }
    }

    /// <summary>Скрытые подписи не превращаются в широкую область.</summary>
    [Fact]
    public void HiddenIsNotAll()
    {
        var row = new ThemeAssignment { ThemeId=11,CatalogId=9 };
        Assert.Equal("Тема недоступна",row.Theme);
        Assert.Equal("Каталог недоступен",row.Catalog);
        Assert.False(new AssignmentFilter(5,9,11).Matches(new ThemeAssignment { EmployeeId=5,CatalogId=9 }));
    }
}
