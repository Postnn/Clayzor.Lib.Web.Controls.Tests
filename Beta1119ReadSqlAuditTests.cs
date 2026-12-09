using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.TerritorialEntity;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки SQL-ошибок на реальном пути чтения форм, списков и контекстного меню.</summary>
public sealed class Beta1119ReadSqlAuditTests
{
    /// <summary>При отказе чтения общий сервис получает команду запроса и его параметры, включая сетевой SQL-отказ.</summary>
    [Theory]
    [InlineData("F15", 207)]
    [InlineData("F19", 53)]
    [InlineData("F25", 207)]
    [InlineData("F26", 53)]
    [InlineData("F27", 207)]
    [InlineData("F28", 53)]
    [InlineData("F29", 207)]
    [InlineData("F33", 53)]
    public async Task RequiredReadFailure_KeepsExactSqlAndConnection(string position, int number)
    {
        var error = SqlExceptionFactory.Create(number, "Fixture load rejected");
        var queue = new Queue<ScriptEntry>([Script.Error(error)]);
        var errors = new ClayErrorService();
        using var connection = new ScriptedConnection(queue, emulateEquipmentIdentity: false);
        using var db = new DbManager("Server=fixture;Database=Inventory", errors, () => connection);
        var failure = await Assert.ThrowsAsync<SqlException>(() => ReadAsync(db, position));

        Assert.Same(error, failure);
        Assert.Empty(queue);
        if (position == "F27")
        {
            // Dapper expands IN-list markers on its DbCommand; diagnostics show the
            // original statement and the complete named list as separate parameters.
            Assert.Contains("IN @Roots", Assert.Single(errors.CommandTexts));
            Assert.Contains("@Roots1", Assert.Single(connection.CommandLog));
        }
        else
            Assert.Equal(Assert.Single(connection.CommandLog), Assert.Single(errors.CommandTexts));
        Assert.False(errors.PresentedInline);
        Assert.Contains("Database=Inventory", errors.ConnectionString);
        Assert.Contains("SqlException", errors.ExceptionDetails);
        if (position == "F25")
            Assert.Contains(errors.Parameters, parameter => parameter.Name == "Id" && Equals(parameter.Value, 42));
        if (position == "F26")
            Assert.Contains(errors.Parameters, parameter => parameter.Name == "Code" && Equals(parameter.Value, "42"));
        if (position == "F27")
        {
            Assert.Contains(errors.Parameters, parameter => parameter.Name == "Limit" && Equals(parameter.Value, 42));
            Assert.Contains(errors.Parameters, parameter => parameter.Name == "Roots" && Equals(parameter.Value, "[5, 9]"));
        }
    }

    /// <summary>Необязательный контекстный запрос не мешает загрузить основное меню и не теряет SQL-диагностику.</summary>
    [Fact]
    public async Task InventoryMenuContextFailure_PreservesExistingMenuAndSql()
    {
        var error = SqlExceptionFactory.Create(207, "Fixture menu context rejected");
        var queue = new Queue<ScriptEntry>([Script.Rows(), Script.Error(error)]);
        var errors = new ClayErrorService();
        using var connection = new ScriptedConnection(queue, emulateEquipmentIdentity: false);
        using var db = new DbManager("Server=fixture;Database=Inventory", errors, () => connection);

        var snapshot = await InventoryMenuData.LoadAsync(db, 42);
        Assert.Same(error, snapshot.ContextQueryLoadError);
        Assert.Equal(connection.CommandLog[^1], Assert.Single(errors.CommandTexts));
        Assert.Contains(errors.Parameters, parameter => parameter.Name == "Id" && Equals(parameter.Value, 42));
        Assert.Null(errors.PresentInline(error));
        Assert.False(errors.PresentedInline);
    }

    private static Task ReadAsync(DbManager db, string position) => position switch
    {
        "F15" => PhoneTemplateAttributeType.ReadAsync(db, default),
        "F19" => Employee.GetCurrentAsync(db, @"DOMAIN\fixture", default),
        "F25" => TerritorialEntityData.ReadTerritoryAsync(db, 42),
        "F26" => TerritorialEntityData.ReadPhoneAsync(db, "42"),
        "F27" => TerritorialEntityData.ReadTreeFilterAsync(db, "1=1", new DynamicParameters(), [5, 9], 42),
        "F28" => EquipmentType.ReadMenuAsync(db),
        "F29" => MaintenanceData.ReadAsync(db),
        "F33" => InventoryMenuData.LoadAsync(db, null),
        _ => throw new ArgumentOutOfRangeException(nameof(position)),
    };
}
