using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Resources;
using Clayzor.Lib.Web.DBSelect.Equipment;
using Clayzor.Lib.Web.Controls.Components.Select;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Контракт выбора, упаковки и пересчёта документа без изменения БД.</summary>
public class ResourceDocumentUnitsTests
{
    private static readonly ResourceOption Main = new() { Id = 10, Name = "шт" };
    private static readonly ResourceExtraUnit Pack = new() { Id = 901, UnitId = 20, Name = "ящик",
        Scale = 0, Coefficient = 4, Gross = 2m, Amount = 1, Equivalent = 4 };

    /// <summary>Упаковка хранит код строки, единица — код единицы.</summary>
    [Fact]
    public void ChoicesAndPackages()
    {
        var rows = new[] { Pack, Pack with { Id = 902, UnitId = 30, Scale = null, Gross = null } };
        var set = new ResourceUnitSet(100, Main, 3, rows);
        Assert.Equal([10,20,30], set.Choices().Select(x => x.Id).ToArray());
        Assert.Equal([901,-1], set.Packages(10).Select(x => x.Id).ToArray());
        Assert.Empty(set.Packages(20));
        Assert.Equal(0, set.Precision(10, 5, 0));
        Assert.Equal(0, set.Precision(20, 3));
        Assert.Equal(3, set.Precision(30, 3));
        Assert.Equal(4d, set.ConversionCoefficient(10,20));
        Assert.Equal(3d, set.ConvertQuantity(12,10,20));
        Assert.Equal(12d, set.ConvertQuantity(3,20,10));
        var repeat = new ResourceUnitSet(100,Main,3,[Pack,Pack with { Id=903 }]);
        Assert.Equal([10,20],repeat.Choices().Select(x => x.Id).ToArray());
        Assert.Equal([901,903,-1],repeat.Packages(10).Select(x => x.Id).ToArray());
        Assert.Equal(4d,repeat.ConversionCoefficient(10,20));
    }

    /// <summary>Ошибочные или неоднозначные коэффициенты не заменяются единицей.</summary>
    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(null)]
    [InlineData(3d)]
    public void RejectsConflictingRows(double? coefficient)
    {
        var set = new ResourceUnitSet(100, Main, 3, [Pack, Pack with { Id = 902, Coefficient = coefficient }]);
        Assert.Throws<InvalidOperationException>(() => set.ConvertQuantity(12,10,20));
        Assert.Throws<InvalidOperationException>(() => set.ConvertQuantity(12,10,30));
        Assert.Equal(2, set.Extra.Count);
        if (coefficient is null or <= 0)
            Assert.Throws<InvalidOperationException>(() => new ResourceUnitSet(100, Main, 3,
                [Pack with { Coefficient = coefficient }]).ConversionCoefficient(10,20));
        Assert.Throws<InvalidOperationException>(() => new ResourceUnitSet(100,null,3,[Pack]).ConversionCoefficient(10,20));
    }

    private static Dictionary<string,object?> Row(int id, int unit) => Script.Row(("Id",id),("UnitId",unit),
        ("SymbolRus","шт"),("ExtraId",901),("ExtraUnitId",20),("ExtraRus","ящик"),("Coefficient",4d),("Gross",2m));

    /// <summary>Смена ресурса и сброс не позволяют применить устаревший ответ.</summary>
    [Fact]
    public async Task SelectionFollowsCurrentResource()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var remote = new ScriptedConnection(new([
            new() { Rows = [Row(1,10)], Started=started, Release=release },
            Script.Rows(Row(2,11)), Script.Rows(Row(2,12)), Script.Rows(Row(1,10)), Script.Rows()]), false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var lookup = new ResourceUnitSelectDataSource(db);
        var first = lookup.SetResourceAsync(1);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            var second = lookup.SetResourceAsync(2);
            await lookup.SetResourceAsync(null);
            release.TrySetResult();
            await Task.WhenAll(first,second);
        }
        finally { release.TrySetResult(); }
        Assert.Null(lookup.Units);
        Assert.Empty((await lookup.SearchAsync(new ClaySelectSearchRequest { Limit=8 })).Items);
        await lookup.SetResourceAsync(2);
        Assert.Equal(12, lookup.Units!.Main!.Id);
        Assert.Null(await lookup.GetByIdAsync(10));
        Assert.Null(await lookup.ResolveExternalAsync(1,20));
        await lookup.SetResourceAsync(1);
        Assert.Equal(10,lookup.Units!.Main!.Id);
        Assert.Equal(3d,lookup.Units.ConvertQuantity(12,10,20));
        Assert.Null(await lookup.ResolveExternalAsync(1,20));
        Assert.Null(lookup.Units);
        Assert.Equal(5,remote.CommandLog.Count);
    }
}
