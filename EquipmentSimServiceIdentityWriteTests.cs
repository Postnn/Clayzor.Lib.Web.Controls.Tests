using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Kesco.App.Web.Inventory.Services;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки SQL-контракта сервиса записи дополнительных услуг SIM.</summary>
public sealed class EquipmentSimServiceIdentityWriteTests
{
    private static readonly DateTime Day = new(2026, 12, 9);
    private static readonly DateTime Version = new(2026, 11, 18, 8, 0, 0);

    /// <summary>Оба пути читают сохранённые имя и тип под блокировкой до проверки периода и не присваивают их в UPDATE.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EditUsesStoredIdentityBeforeOverlapWithoutUpdatingIt(bool enlisted)
    {
        var proposed = Proposed(17, "Другое", "OTHER");
        using var connection = CreateConnection(enlisted, 0, 17);
        using var db = CreateDb(connection);
        var service = new EquipmentFormService(db, new TestAuthenticationStateProvider());

        await SaveAsync(service, proposed, enlisted);

        var sql = connection.CommandLog[^1];
        using var reader = new StringReader(sql);
        _ = new TSql100Parser(initialQuotedIdentifiers: true).Parse(reader, out var syntaxErrors);
        Assert.Empty(syntaxErrors);
        var read = sql.IndexOf("@EffectiveServiceType = S.КодТипаДопУслугиСотОператора", StringComparison.Ordinal);
        var overlap = sql.IndexOf("ISNULL(КодТипаДопУслугиСотОператора, '') = ISNULL(@EffectiveServiceType, '')", StringComparison.Ordinal);
        var startUpdate = sql.IndexOf("UPDATE vwSIMКартыДопУслугиСотОператора", StringComparison.Ordinal);
        var endUpdate = sql.IndexOf("WHERE КодSIMКартыДопУслугиСотОператора", startUpdate, StringComparison.Ordinal);
        Assert.True(read >= 0 && read < overlap && overlap < startUpdate);
        Assert.Contains("@EffectiveServiceName = S.ДопУслугаСотОператора", sql[read..overlap]);
        Assert.Contains("ДопУслугаСотОператора = @EffectiveServiceName", sql[overlap..startUpdate]);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", sql[read..overlap]);
        Assert.Contains("S.НомерТелефона = @НомерТелефона", sql[read..overlap]);
        Assert.Contains("S.Изменено = @ИсходноеИзменено", sql[read..overlap]);
        var update = sql[startUpdate..endUpdate];
        Assert.DoesNotContain("КодТипаДопУслугиСотОператора =", update);
        Assert.DoesNotContain("ДопУслугаСотОператора =", update);
        Assert.Contains("СтоимостьВключения = @СтоимостьВключения", update);
        Assert.Contains("Изменено = @ИсходноеИзменено", sql[endUpdate..]);
        Assert.Contains("CONVERT(varbinary(max), @EffectiveServiceName)", sql[endUpdate..]);
        Assert.Equal("Другое", connection.ParameterLog[^1]["ДопУслугаСотОператора"]);
        Assert.Equal(20m, connection.ParameterLog[^1]["СтоимостьВключения"]);
        Assert.Equal(Day.AddDays(1), connection.ParameterLog[^1]["До"]);
        Assert.Equal(enlisted ? 1 : 0, connection.CommittedTransactions);
    }

    /// <summary>Неизменяемые поля поступают из БД даже если модель обновления передала пустые значения.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExistingRowDoesNotRequireCallerToSupplyItsIdentity(bool enlisted)
    {
        using var connection = CreateConnection(enlisted, 0, 17);
        using var db = CreateDb(connection);
        var service = new EquipmentFormService(db, new TestAuthenticationStateProvider());

        await SaveAsync(service, Proposed(17, "", ""), enlisted);

        Assert.Contains("UPDATE vwSIMКартыДопУслугиСотОператора", connection.CommandLog[^1]);
    }

    /// <summary>Переезд SIM, пересечение и устаревшая версия не подтверждают транзакцию редактора.</summary>
    [Theory]
    [InlineData(1, "Привязка SIM изменилась")]
    [InlineData(2, "Период пересекается")]
    [InlineData(3, "Дополнительная услуга изменилась")]
    public async Task EnlistedWriteRefusalDoesNotCommit(int status, string message)
    {
        using var connection = CreateConnection(true, status, null);
        using var db = CreateDb(connection);
        var service = new EquipmentFormService(db, new TestAuthenticationStateProvider());

        var failure = await Assert.ThrowsAsync<EquipmentSimWriteRejectedException>(
            () => SaveAsync(service, Proposed(17, "Другое", "OTHER"), true));

        Assert.Contains(message, failure.Message);
        Assert.Equal(0, connection.CommittedTransactions);
    }

    /// <summary>Новая произвольная услуга передаёт введённое название и принимает новый ключ от SQL.</summary>
    [Fact]
    public async Task NewCustomServiceKeepsSubmittedName()
    {
        using var connection = CreateConnection(true, 0, 42);
        using var db = CreateDb(connection);
        var service = new EquipmentFormService(db, new TestAuthenticationStateProvider());

        await SaveAsync(service, Proposed(0, "Новая произвольная", ""), true);

        var sql = connection.CommandLog[^1];
        Assert.Contains("SELECT @НомерТелефона, @КодТипаДопУслугиСотОператора, @ДопУслугаСотОператора", sql);
        Assert.Equal("Новая произвольная", connection.ParameterLog[^1]["ДопУслугаСотОператора"]);
        Assert.Equal(DBNull.Value, connection.ParameterLog[^1]["КодSIMКартыДопУслугиСотОператора"]);
        Assert.Equal(1, connection.CommittedTransactions);
    }

    private static Task SaveAsync(EquipmentFormService service, EquipmentSimService proposed, bool enlisted) =>
        enlisted ? service.SaveSimServiceAsync(proposed, Day, 4, default) : service.SaveSimServiceAsync(proposed, Day);

    private static EquipmentSimService Proposed(int id, string name, string type) => new()
    {
        Id = id, ChangedAt = Version, EquipmentId = 7, PhoneNumber = "79000000001",
        DateFrom = Day, DateTo = Day, ServiceName = name, ServiceTypeId = type, ActivationCost = 20m,
    };

    private static ScriptedConnection CreateConnection(bool enlisted, int status, int? id)
    {
        var type = Script.Rows(Script.Row((nameof(EquipmentType.HasSimCharacteristics), (byte)1)));
        if (!enlisted)
            return new(new Queue<ScriptEntry>([Script.Scalar(1), type, Script.NonQuery()]));

        var identity = Script.Rows(Script.Row(("Id", 4)));
        var role = Script.Rows(Script.Row(("RoleId", (int)Роли.Администратор_тарифов_связи), ("PersonId", 0)));
        var proof = Script.Rows(Script.Row(("Status", status), ("ConfirmedServiceId", id is int value ? (object)value : DBNull.Value)));
        return new(new Queue<ScriptEntry>([identity, role, type, identity, role, type, proof]), emulateEquipmentIdentity: false)
        {
            AllowTransactions = true,
        };
    }

    private static DbManager CreateDb(ScriptedConnection connection) =>
        new("Server=fixture;Database=Inventory", new FakeSqlErrorHandler(), () => connection);
}
