using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.PersonTypes;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Единая операция для обоих направлений изменения состава каталога.</summary>
public sealed class ThemeMembershipTests
{
    private static readonly Employee Actor = new() { Id = 42 };
    private static readonly ThemeMembership Pair = new(7, "Каталог", 11, "Тема", 51, true);
    private static ScriptEntry Snapshot(int id, bool allowed) => Script.Rows(Script.Row(
        ("CatalogId", 7), ("Catalog", "Каталог"), ("ThemeId", 11), ("Theme", "Тема"),
        ("TypeId", id), ("Administered", allowed)));

    /// <summary>Изменения ключа либо полномочий до показа подтверждения останавливают операцию.</summary>
    [Theory]
    [InlineData(52, true)]
    [InlineData(51, false)]
    public async Task RevalidatePair(int id, bool allowed)
    {
        using var remote = new ScriptedConnection(new([Snapshot(id, allowed)]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        await Assert.ThrowsAsync<FormatException>(() => Pair.ValidateAsync(db, Actor, default));
        Assert.Single(remote.CommandLog);
    }

    /// <summary>Обе формы передают исходный ключ, точную пару, исполнителя и требуемое состояние.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothDirections(bool byTheme)
    {
        using var remote = new ScriptedConnection(new([Snapshot(51,true), Snapshot(51,true), Script.Rows(Script.Row(("Result",1)))]),false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var pair = Assert.Single(await ThemeMembership.ReadAsync(db, Actor, byTheme ? null : 7, byTheme ? 11 : null, default));
        Assert.Equal(Pair, pair);
        await pair.ValidateAsync(db, Actor, default);
        await pair.SaveAsync(db, Actor, false, default);
        var args = remote.ParameterLog.Last();
        Assert.Equal(42, args["Actor"]);
        Assert.Equal(7, args["Catalog"]);
        Assert.Equal(11, args["Theme"]);
        Assert.Equal(51, args["Expected"]);
        Assert.Equal(false, args["Include"]);
    }

    /// <summary>При конфликте или отказе базы не посылаем повторную команду и различаем причины.</summary>
    [Theory]
    [InlineData(-1,"права")]
    [InlineData(-2,"карточках лиц")]
    [InlineData(0,"уже изменился")]
    public async Task Rejection(int result, string text)
    {
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("Result",result)))]),false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var ex = await Assert.ThrowsAsync<FormatException>(() => Pair.SaveAsync(db, Actor, false, default));
        Assert.Contains(text, ex.Message);
        Assert.Single(remote.CommandLog);
    }

    /// <summary>При добавлении передаём пустой исходный ключ и явное включение.</summary>
    [Fact]
    public async Task IncludeMissingPair()
    {
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("Result",1)))]),false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        await (Pair with { TypeId=null }).SaveAsync(db, Actor, true, default);
        var args = Assert.Single(remote.ParameterLog);
        Assert.True(args["Expected"] is null or DBNull);
        Assert.Equal(true, args["Include"]);
    }

    /// <summary>Не выполняем повторную установку, запись без полномочия или загрузку без оси.</summary>
    [Fact]
    public async Task RejectBeforeSql()
    {
        using var remote = new ScriptedConnection(new(), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        await Assert.ThrowsAsync<FormatException>(() => Pair.SaveAsync(db, Actor, true, default));
        await Assert.ThrowsAsync<FormatException>(() => (Pair with {Administered=false}).SaveAsync(db, Actor, false, default));
        await Assert.ThrowsAsync<FormatException>(() => ThemeMembership.ReadAsync(db, Actor, null, null, default));
        Assert.Empty(remote.CommandLog);
    }
}
