using Bunit;
using MudBlazor.Services;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.Persons;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P33: направления связей, Limit+1, фильтры GetById и владелец контакта.</summary>
public sealed class PersonLookupSelectDataSourceTests
{
    /// <summary>Одна связь из ЮЛ и ФЛ имеет тот же ID, но противоположную видимую сторону и фильтр.</summary>
    [Fact]
    public async Task SameLinkUsesOppositeSidesWithoutChangingId()
    {
        var connection = new ScriptedConnection(new([Link(), Link()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var juridical = new PersonLinkSelectDataSource(db, new() { ParentId = 7, TypeIds = [1] });
        var natural = new PersonLinkSelectDataSource(db, new() { ChildId = 42, TypeIds = [1] });
        var fromJuridical = await juridical.GetByIdAsync(5);
        var fromNatural = await natural.GetByIdAsync(5);
        Assert.Equal(5, fromJuridical!.Id);
        Assert.Equal(fromJuridical.Id, fromNatural!.Id);
        Assert.Equal("Работник", fromJuridical.Name);
        Assert.Equal("Работа", fromNatural.Name);
        Assert.Equal(7, connection.ParameterLog[0]["ParentId"]);
        Assert.Equal(42, connection.ParameterLog[1]["ChildId"]);
        Assert.Contains("id=\"1\"", connection.ParameterLog[0]["TypeIdsXml"]!.ToString());
    }

    /// <summary>Связь другого типа отклонена при GetById, а StartFrom и десятая строка образуют HasMore.</summary>
    [Fact]
    public async Task LinkTypeAndPaginationAreApplied()
    {
        var rows = Enumerable.Range(1, 10).Select(id => Script.Row(("Id", id), ("TypeId", 1),
            ("ParentId", 7), ("ChildId", 42), ("ParentName", "Работа"), ("ChildName", "Работник"))).ToArray();
        var connection = new ScriptedConnection(new([Script.Rows(), Script.Rows(rows)]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var source = new PersonLinkSelectDataSource(db, new() { TypeIds = [2] });
        Assert.Null(await source.GetByIdAsync(5));
        var page = await source.SearchPageAsync(new() { Limit = 9 }, 2);
        Assert.Equal(9, page.Items.Count);
        Assert.True(page.HasMore);
        Assert.Equal(10, connection.ParameterLog[1]["LimitPlusOne"]);
        Assert.Equal(2, connection.ParameterLog[1]["StartFrom"]);
    }

    /// <summary>Пустой ответ и десятый контакт различаются; GetById сохраняет владельца и типы в SQL.</summary>
    [Fact]
    public async Task ContactEmptyLimitAndOwnerValidation()
    {
        var contacts = Enumerable.Range(1, 10).Select(id => Script.Row(("КодКонтакта", id),
            ("КодТипаКонтакта", 20), ("Контакт", "+7 495 000-00-0" + (id % 10)))).ToArray();
        var connection = new ScriptedConnection(new([
            Script.Rows(), Script.Rows(), Script.Rows(contacts), Contact(11), Script.Rows()
        ]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var source = new PersonContactSelectDataSource(db, new(7) { TypeIds = [20, 21] });
        Assert.Empty((await source.SearchAsync(new() { Limit = 9 })).Items);
        Assert.Null(await source.GetByIdAsync(99));
        var page = await source.SearchAsync(new() { Limit = 9 });
        Assert.Equal(9, page.Items.Count);
        Assert.True(page.HasMore);
        Assert.NotNull(await source.GetByIdAsync(11));
        Assert.Null(await source.GetByIdAsync(12));
        Assert.Equal(7, connection.ParameterLog[^2]["PersonId"]);
        Assert.Equal(7, connection.ParameterLog[^1]["PersonId"]);
        Assert.Equal(2, connection.CommandLog.Count(sql => sql == SQLQueries.SP_PersonContactLookup));
    }

    /// <summary>PE-022: связанный контакт ФЛ с NULL PersonID восстанавливается по ChildID и типу 1.</summary>
    [Fact]
    public async Task LinkedNaturalContactRestoresByChildDirection()
    {
        var row = Script.Row(("Id", 11), ("PersonId", null), ("TypeId", 20), ("LinkId", 5), ("Name", "phone"));
        var connection = new ScriptedConnection(new([Script.Rows(row)]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var source = new PersonContactSelectDataSource(db, new(42) { OwnerPersonType = 2, TypeIds = [20] });
        var result = await source.GetByIdAsync(11);
        Assert.NotNull(result);
        Assert.Equal(5, result.LinkId);
        Assert.Equal(42, result.PersonId);
        Assert.Equal(2, connection.ParameterLog[0]["OwnerType"]);
        Assert.Contains("КодЛицаПотомка=@PersonId", connection.CommandLog[0]);
        Assert.Contains("КодТипаСвязиЛиц=1", SQLQueries.INSERT_PersonContact);
    }

    private static ScriptEntry Link() => Script.Rows(Script.Row(("Id", 5), ("TypeId", 1),
        ("ParentId", 7), ("ChildId", 42), ("ParentName", "Работа"), ("ChildName", "Работник")));
    private static ScriptEntry Contact(int id) => Script.Rows(Script.Row(("Id", id), ("PersonId", 7),
        ("TypeId", 20), ("LinkId", 5), ("Name", "contact@example.test")));

    /// <summary>Каждое слово может совпасть на любой стороне до сортировки и границ страницы.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pe029WordsAcrossSides(bool starts)
    {
        using var connection = new ScriptedConnection(new([Link()]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var rows = await PersonLookupSelectionData.SearchLinksAsync(db, "Работа Работник", starts, 7, 42, [1], 3, 10);
        var sql = Assert.Single(connection.CommandLog);
        Assert.Contains("fn_SplitWords", sql);
        Assert.Contains("NOT EXISTS (SELECT 1 FROM @Words", sql);
        Assert.Contains("p.КличкаRL", sql);
        Assert.Contains("c.КличкаRL", sql);
        var args = Assert.Single(connection.ParameterLog);
        Assert.Equal(starts, args["StartsWith"]);
        Assert.Equal("Работа Работник", args["Search"]);
        Assert.Equal(3, args["StartFrom"]);
        Assert.Equal(10, args["LimitPlusOne"]);
        Assert.Equal(5, Assert.Single(rows).Id);
        using var reader = new StringReader(sql);
        _ = new Microsoft.SqlServer.TransactSql.ScriptDom.TSql100Parser(true).Parse(reader, out var errors);
        Assert.Empty(errors);
    }

    /// <summary>Смена владельца при незавершённом GetById не возвращает контакт первого лица.</summary>
    [Fact]
    public async Task Pe009ContactOwnerChanged()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var a = new ScriptedConnection(new([new ScriptEntry
        {
            Rows = Contact(11).Rows, Started = started, Release = release, IgnoreCancellation = true,
            SetReaderOutputs = _ => delivered.SetResult()
        }]), false);
        using var b = new ScriptedConnection(new([Script.Rows(Script.Row(("Id", 11), ("PersonId", 8),
            ("TypeId", 20), ("Name", "Контакт Б")))]), false);
        using var dbA = new DbManager("Server=fixture", null, () => a);
        using var dbB = new DbManager("Server=fixture", null, () => b);
        await using var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var page = ctx.Render<ClaySelect<PersonContactLookup, int?>>(args => args
            .Add(x => x.Options, new ClaySelectOptions())
            .Add(x => x.ValueSelector, x => (int?)x.Id).Add(x => x.TextSelector, x => x.Name)
            .Add(x => x.DataSource, new PersonContactSelectDataSource(dbA, new(7))));
        var first = page.InvokeAsync(() => page.Instance.SetParametersAsync(
            Microsoft.AspNetCore.Components.ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Value"] = (int?)11 })));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            page.Render(args => args.Add(x => x.DataSource, new PersonContactSelectDataSource(dbB, new(8))).Add(x => x.Value, 11));
            page.WaitForAssertion(() => Assert.Equal("Контакт Б", page.Find("input").GetAttribute("value")));
        }
        finally { release.SetResult(); }
        await delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Контакт Б", page.Find("input").GetAttribute("value"));
        Assert.Equal(7, Assert.Single(a.ParameterLog)["PersonId"]);
        Assert.Equal(8, Assert.Single(b.ParameterLog)["PersonId"]);
    }
}
