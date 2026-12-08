using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed class LocationFactTests
{
    [Theory]
    [InlineData(300, 500, false, true)]
    [InlineData(301, 5, false, false)]
    [InlineData(300, 501, false, false)]
    [InlineData(300, 300, true, true)]
    [InlineData(300, 301, true, false)]
    public void ValidatesTheActualColumnLimits(int name, int notes, bool move, bool accepted) =>
        Assert.Equal(accepted, LocationFactData.Validate(new string('М', name), new string('А', notes), false, move) is null);

    [Theory]
    [InlineData("123456789 ", false)]
    [InlineData("1234567890", true)]
    public void RequiresAnExplanationForBrokenEquipment(string notes, bool accepted) =>
        Assert.Equal(accepted, LocationFactData.Validate("Model", notes, true, false) is null);

    [Fact]
    public void PreservesBrokenWithoutNotesAndComparesTheDayInUtc()
    {
        var checkedAt = new DateTime(2026, 11, 25, 23, 59, 0, DateTimeKind.Utc);
        var row = new LocationFactRow(1, "Model", checkedAt, 42, "Place", true, "");
        Assert.Equal("Сломано, ремонту не подлежит. ", row.DisplayNotes);
        Assert.True(row.CheckedOn(checkedAt));
        Assert.False(row.CheckedOn(checkedAt.AddMinutes(2)));
        Assert.False((row with { CheckedAt = null }).CheckedOn(checkedAt));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(10, false)]
    [InlineData(20, true)]
    public void RequestsAnExplicitMoveOnlyWhenTheBookedPlaceDiffers(int? location, bool different)
    {
        var equipment = new LocationFactEquipment(1, 2, "Owner", "Model", "", location, "Booked", null, DateTime.UnixEpoch);
        Assert.Equal(different, new LocationFactSnapshot(new(10, "Target", false), equipment, null, false, "").DifferentLocation);
    }

    /// <summary>Различает отказ переноса и самостоятельный отказ записи факта.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedConfirmationKeepsTheCorrectPhaseAndDoesNotCommit(bool move)
    {
        Clayzor.Lib.Entities.MedicalTests.DapperColumnMapper.Initialize();
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var bookedFrom = now.AddDays(-1);
        var site = new LocationFactSite(10, "Стол", false);
        var equipment = new LocationFactEquipment(1, 2, "Владелец", "Модель", "", 20, "Старое место", bookedFrom, bookedFrom);
        var snapshot = new LocationFactSnapshot(site, equipment, null, false, "");
        var steps = new Queue<ScriptEntry>();
        void Actor() => steps.Enqueue(Script.Rows(Script.Row(("RoleId", (int)LocationFactData.RequiredRole), ("PersonId", 0))));
        static ScriptEntry TypedRow(Dictionary<string, object?> columns)
        {
            var table = new System.Data.DataTable();
            foreach (var column in columns)
                table.Columns.Add(column.Key, column.Value!.GetType());
            table.Rows.Add(columns.Values.ToArray());
            return new ScriptEntry { ReaderFactory = table.CreateDataReader };
        }
        void ReadSnapshot()
        {
            steps.Enqueue(TypedRow(Script.Row(("Id", site.Id), ("Name", site.Name), ("IsWarehouse", site.IsWarehouse))));
            steps.Enqueue(TypedRow(Script.Row(("EquipmentId", equipment.EquipmentId), ("OwnerId", equipment.OwnerId),
                ("OwnerName", equipment.OwnerName), ("FactName", equipment.FactName), ("InventoryNumber", equipment.InventoryNumber),
                ("BookedLocationId", equipment.BookedLocationId), ("BookedLocationName", equipment.BookedLocationName),
                ("BookedFromUtc", bookedFrom), ("EquipmentChangedAt", bookedFrom))));
            steps.Enqueue(Script.Rows());
            steps.Enqueue(TypedRow(Script.Row(("NowUtc", now), ("CanConfirm", true), ("CanMove", true))));
        }

        Actor();
        ReadSnapshot();
        Actor();
        ReadSnapshot();
        var detail = new InvalidOperationException(move ? "Перенос отклонён." : "Факт отклонён.");
        steps.Enqueue(Script.Error(detail));

        var connection = new ScriptedConnection(steps) { AllowTransactions = true };
        using var db = new Clayzor.Lib.DALC.DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        Task<DateTime> Confirm() => LocationFactData.ConfirmAsync(db, "fixture", 4, snapshot, "", false, move, default);

        if (move)
        {
            var error = await Assert.ThrowsAsync<LocationFactRelocationFailure>(Confirm);
            Assert.Same(detail, error.InnerException);
            Assert.Equal("Не удалось перенести оборудование на новое расположение", error.Message);
        }
        else
        {
            Assert.Same(detail, await Assert.ThrowsAsync<InvalidOperationException>(Confirm));
        }
        Assert.Empty(steps);
        Assert.Equal(0, connection.CommittedTransactions);
    }
}
