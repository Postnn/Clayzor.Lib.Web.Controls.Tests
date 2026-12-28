using Clayzor.Lib.Entities.Resources;
using Clayzor.Lib.Web.Controls.Components.Tree.State;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Clayzor.Lib.Web.DBSelect.Equipment;
using Kesco.App.Web.Resources.Services;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Область поиска, переходы V3 и различие между совпадением и путём.</summary>
public class ResourceMigrationTests
{
    private static ResourceNode Row(int id, int? parent, int l, int r, int links = 0, bool text = true) =>
        new() { Id = id, Parent = parent, Left = l, Right = r, Name = $"Узел {id}", TotalLinks = links, MatchingLinks = links, TextMatch = text };

    private static ResourceNode[] Tree(int links = 2) =>
    [
        Row(100, null, 1, 10), Row(110, 100, 2, 7), Row(111, 110, 3, 4, 1),
        Row(112, 110, 5, 6, 1), Row(120, 100, 8, 9, links), Row(200, null, 11, 12)
    ];

    [Fact]
    public void ValidMultiple()
    {
        var entry = Entry("return=2&returnFormat=items&requestId=12345678123456781234567812345678&returnOrigin=http://localhost:5020&returnAck=1");
        Assert.Equal(ResourceReturn.Clay, entry.Return);
    }

    private static ResourceEntry Entry(string raw) =>
        ResourceEntry.Parse(new Uri("http://localhost:5023/Search.aspx?" + raw),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["ClaySelect:RestrictReturnOrigins"] = "true", ["Resources:ReturnOrigins:0"] = "http://localhost:5020" }).Build());

    private static ResourceQuery Query(ResourceScope scope) =>
        new(scope, new(false, false, []), "", false);

    /// <summary>A05. Разделяет параметры адреса, настройки и транспорт.</summary>
    [Fact]
    public void QueryPriority()
    {
        var entry = Entry("resourceRoot=2,3&&Parent=1&parentID=8&CLID=7&orgList=17&_orgList=%2221,22%22&search=%D0%81%2B%22");
        Assert.Equal([2, 3], entry.Scope.Roots.Select(x => x.Id).ToArray());
        var prefs = new Dictionary<string, string> { ["ResourceHowSearch"] = "1", ["ResourceOrgCriteria"] = "true", ["ResourceOrgList"] = "90" };
        var first = entry.Initial(prefs);
        Assert.Equal(7, entry.Clid);
        Assert.Equal("Ё+\"", first.Text);
        Assert.True(first.Contains);
        Assert.True(first.Persons.All);
        Assert.Equal([21, 22], first.Persons.Ids.ToArray());
        Assert.Equal([90], Entry("clid=8").Initial(prefs).Persons.Ids.ToArray());
        Assert.Equal([21, 22], first.Persons.Ids.ToArray());
        Assert.Equal(ResourceReturn.Accounting, Entry("return=3&buh1s=7").Return);
        Assert.Equal(ResourceReturn.Clay, Entry("return=1&requestId=12345678123456781234567812345678&returnOrigin=http://localhost:5020").Return);
    }

    /// <summary>Отключение сохранённого списка одного клиента не меняет обязательные условия другого.</summary>
    [Fact]
    public void IndependentWindowFilters()
    {
        var saved = new Dictionary<string, string> { ["ResourceOrgList"] = "90", ["ResourceOrgCriteria"] = "true" };
        var first = Entry("clid=32&ResourceRoot=100,200&orgList=17").Initial(saved);
        var second = Entry("clid=44&ResourceRoot=100,200&_orgList=21").Initial(saved);
        Assert.Equal([17], first.Persons.Ids.ToArray());
        Assert.Equal([21], second.Persons.Ids.ToArray());
        Assert.Equal([90], Entry("clid=44").Initial(saved).Persons.Ids.ToArray());
        var disabled = second with { Persons = second.Persons with { Enabled = false } };
        Assert.Equal([100, 200], disabled.Scope.Roots.Select(x => x.Id).ToArray());
        Assert.False(disabled.Persons.Enabled);
        Assert.True(first.Persons.Enabled);
        Assert.True(second.Persons.Enabled);
        Assert.Equal([100, 200], first.Scope.Roots.Select(x => x.Id).ToArray());
        foreach (var prefix in new[] { "_resourceRoot", "ResourceRoot" })
        {
            var scope = Entry(prefix + "=100").Scope;
            Assert.Equal(5, ResourceResult.Build(Tree(), Query(scope)).Count);
            Assert.Throws<FormatException>(() => ResourceResult.Build(Tree(), Query(scope) with { Restore = 200 }));
        }
    }

    /// <summary>Неверная область отвергается до поиска и восстановления узла.</summary>
    [Theory]
    [InlineData("_resourceRoot=100,110")]
    [InlineData("ResourceRoot=100&_resourceRoot=110")]
    [InlineData("ResourceRoot=100&ResourceRoot=110")]
    [InlineData("ResourceRoot=2147483648")]
    [InlineData("ResourceRoot=100,bad")]
    [InlineData("ResourceRoot=")]
    public void RejectWindowBeforeRestore(string bad)
    {
        Assert.Throws<FormatException>(() => Entry(bad));
        Assert.Throws<FormatException>(() => Entry(bad + "&resID=110"));
    }

    /// <summary>F01. Ошибка параметра не приводит к открытию всего дерева.</summary>
    [Theory]
    [InlineData("ResourceRoot=")]
    [InlineData("ResourceRoot=1,&Parent=100")]
    [InlineData("ResourceRoot=1&resourceroot=2")]
    [InlineData("ResourceRoot=1,x")]
    [InlineData("ResourceRoot=2147483648")]
    [InlineData("_resourceRoot=100,110")]
    [InlineData("_resourceRoot=100&Parent=110")]
    [InlineData("root=100:2;3")]
    [InlineData("return=3")]
    [InlineData("return=3&buh1s=7&callbackUrl=x")]
    [InlineData("return=2")]
    [InlineData("return=1&callbackUrl=&control=a")]
    [InlineData("return=1&returnOrigin=http://other&requestId=12345678123456781234567812345678")]
    [InlineData("adminable=1")]
    public void BadAddress(string raw) => Assert.Throws<FormatException>(() => Entry(raw));

    /// <summary>A08. Equals, DirectChildOf и ChildOf дают разные множества.</summary>
    [Theory]
    [InlineData(2, "100")]
    [InlineData(32, "110,120")]
    [InlineData(34, "100,110,120")]
    [InlineData(16, "100,110,111,112,120")]
    [InlineData(18, "100,110,111,112,120")]
    public void RootMasks(int mask, string expected)
    {
        var result = ResourceResult.Build(Tree(), Query(ResourceScope.Dso($"root=100:{mask};3")));
        Assert.Equal(expected, string.Join(",", result.Matches.Order()));
    }

    /// <summary>Пересечение и объединение областей не создаёт дубли, пропавший корень блокирует результат.</summary>
    [Fact]
    public void Overlap()
    {
        var scope = ResourceScope.Dso("root=100:16,110:16;3");
        Assert.Equal(5, ResourceResult.Build(Tree(), Query(scope)).Count);
        var narrowed = ResourceScope.Dso("root=100:16;3&ids=110:2,200:2;3");
        Assert.Equal(110, Assert.Single(ResourceResult.Build(Tree(), Query(narrowed)).Matches));
        var window = ResourceWindowScope.Parse(new Uri("http://localhost/Search.aspx?ResourceRoot=110,200"));
        Assert.Equal([110, 111, 112, 200], ResourceResult.Build(Tree(), Query(window.Scope)).Matches.Order().ToArray());
        Assert.Throws<FormatException>(() => ResourceResult.Build(Tree()[..5], Query(window.Scope)));
        Assert.Throws<FormatException>(() => ResourceResult.Build(Tree(), Query(window.Scope) with { Restore = 120 }));
        Assert.Equal(100, Assert.Single(ResourceScope.Dso("resource=100:2;11", true).Ids!));
        Assert.Equal(100, Assert.Single(ResourceScope.Dso("resource=100", true).Ids!));
        Assert.Throws<FormatException>(() => ResourceScope.Dso("resource=100:2,200:2;11", true));
        foreach (var raw in new[] { "root=100:16;0", "root=100:128;3", "root=100:16;3&root=200:16;3", "root=100:16;3&bad=1", "ids=1:2;4" })
            Assert.Throws<FormatException>(() => ResourceScope.Dso(raw));
    }

    /// <summary>Только одиночное число длиной до шести цифр даёт альтернативу по ID.</summary>
    [Fact]
    public void Tokens()
    {
        var q = Query(new());
        Assert.Equal(["раз", "два", "три", "четыре", "пять", "шесть", "сырой газ"],
            (q with { Text = "раз два три четыре пять шесть \"сырой газ\"" }).Words());
        Assert.Equal(123456, ResourceQuery.Number(["123456"]));
        Assert.Null(ResourceQuery.Number(["1234567"]));
        Assert.Null(ResourceQuery.Number(["42", "газ"]));
        Assert.Throws<FormatException>(() => (q with { Text = "!!!" }).Words());
    }

    /// <summary>F02. Лица проверяются по одной строке, исчезновение связи не разрешает предка.</summary>
    [Fact]
    public async Task PersonsAndAncestors()
    {
        var q = Query(ResourceScope.Search("100", null)) with { Persons = ResourcePersons.Parse("17,21-0-1") };
        var result = ResourceResult.Build(Tree(), q);
        Assert.Equal(120, Assert.Single(result.Matches));
        Assert.Equal([100, 120], result.Nodes.Select(x => x.Id).ToArray());
        var source = new ResourceTree(result, q, new ClayTreeMemoryStateStore());
        var root = Assert.Single((await source.LoadLevelAsync(new(null))).Nodes);
        Assert.Equal("100", root.Id);
        Assert.Equal("120", Assert.Single((await source.LoadLevelAsync(new(root))).Nodes).Id);
        Assert.Empty(ResourceResult.Build(Tree(1), q).Nodes);
        Assert.Throws<FormatException>(() => ResourceResult.Build(Tree(), q with { Restore = 100 }));
        Assert.Equal(3, ResourceResult.Build(Tree(), q with { Persons = q.Persons with { All = false } }).Count);
        Assert.Equal(5, ResourceResult.Build(Tree(), q with { Persons = q.Persons with { Enabled = false } }).Count);
        Assert.Equal(2, ResourceResult.Build(Tree(), q with { Persons = new(true, false, []) }).Count);
        Assert.Equal([100, 110, 111, 112], ResourceResult.Build(Tree(), Query(new()) with { Restore = 110 }).Nodes.Select(x => x.Id).ToArray());
    }

    /// <summary>Лимит расходуется на совпадения. При нуле нет старого дерева.</summary>
    [Fact]
    public void LimitBeforePaths()
    {
        var rows = Enumerable.Range(1, 101).Select(i => Row(i, 999, i*2, i*2+1)).Prepend(Row(999, null, 1, 204, text: false)).ToArray();
        var q = Query(new()) with { Text = "газ" };
        var result = ResourceResult.Build(rows, q);
        Assert.Equal(101, result.Count);
        Assert.Equal(100, result.Matches.Count);
        Assert.Equal(101, result.Nodes.Count);
        Assert.DoesNotContain(999, result.Matches);
        Assert.DoesNotContain(101, result.Matches);
        Assert.Empty(ResourceResult.Build([rows[0]], q).Nodes);
    }
}
