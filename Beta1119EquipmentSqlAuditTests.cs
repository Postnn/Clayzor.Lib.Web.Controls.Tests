using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки SQL-контекста отказов в транзакционных командах дочерних форм оборудования.</summary>
public sealed class Beta1119EquipmentSqlAuditTests
{
    /// <summary>При отказе фактической команды общий сервис получает оригинальный SQL, параметры и стек без commit.</summary>
    [Theory]
    [InlineData("F05", "Компьютеры")]
    [InlineData("F07", "ОборудованиеУчётныеЗаписи")]
    [InlineData("F08", "ОборудованиеПО")]
    [InlineData("F10", "ОборудованиеРасположение")]
    [InlineData("F11", "ОборудованиеСотрудников")]
    [InlineData("F12", "vwSoft")]
    public async Task EnlistedEquipmentWriteFailure_ReportsActualStatement(string position, string sqlObject)
    {
        const string password = "fixture-only-secret";
        var failure = SqlExceptionFactory.Create(50000, position == "F07" ? $"Trigger rejected {password}" : "Trigger rejected");
        var entries = new Queue<ScriptEntry>();
        if (position == "F07") entries.Enqueue(Script.Rows());
        entries.Enqueue(Script.Error(failure));
        using var connection = new ScriptedConnection(entries, emulateEquipmentIdentity: false) { AllowTransactions = true };
        var errors = new ClayErrorService();
        using var db = new DbManager("Server=fixture;Database=Inventory", errors, () => connection);
        var date = new DateTime(2026, 12, 9);
        var thrown = await Assert.ThrowsAsync<SqlException>(() => db.RunDbAsync(async current =>
        {
            await using var tx = await current.BeginTransactionAsync();
            return await WriteAsync(current, tx, position, date, password);
        }));

        Assert.Same(failure, thrown);
        Assert.Empty(entries);
        Assert.Equal(0, connection.CommittedTransactions);
        Assert.Equal(connection.CommandLog[^1], Assert.Single(errors.CommandTexts));
        Assert.Contains(sqlObject, Assert.Single(errors.CommandTexts));
        Assert.Contains(errors.Parameters, parameter => Equals(parameter.Value, 42));
        Assert.Contains("Database=Inventory", errors.ConnectionString);
        Assert.Contains("SqlException", errors.ExceptionDetails);
        Assert.DoesNotContain(password, errors.ErrorMessage);
        Assert.DoesNotContain(password, errors.ExceptionDetails);
        if (position == "F07")
            Assert.Contains(errors.Parameters, parameter => parameter.Name.Contains("Парол") && Equals(parameter.Value, "***"));
    }

    private static Task<int> WriteAsync(DbConnection connection, DbTransaction tx, string position, DateTime date, string password)
        => position switch
        {
            "F05" => new EquipmentComputerSnapshot { EquipmentId = 42, Date = date }
                .SaveEnlistedAsync(connection, tx, default),
            "F07" => new EquipmentAccount { EquipmentId = 42, Login = "fixture-audit", Password = password }
                .WriteEnlistedAsync(connection, tx, EquipmentAccountChange.Insert, default),
            "F08" => new EquipmentSoftwareInstallation { EquipmentId = 42, Installed = "Fixture", Distribution = "Fixture" }
                .SaveEnlistedAsync(connection, tx, default),
            "F10" => new EquipmentLocationPeriod { EquipmentId = 42, LocationId = 1, FromUtc = date }
                .UpdateEnlistedAsync(connection, tx, date, default),
            "F11" => new EquipmentResponsiblePeriod { EquipmentId = 42, EmployeeId = 7, FromUtc = date }
                .IssueEnlistedAsync(connection, tx, date, default),
            "F12" => new EquipmentLicense { EquipmentId = 42, LicenseTypeId = 2 }
                .SaveEnlistedAsync(connection, tx, default),
            _ => throw new ArgumentOutOfRangeException(nameof(position)),
        };
}
