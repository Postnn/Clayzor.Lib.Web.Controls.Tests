using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Transactions;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionWriteTests
{
    private static readonly DateTime Stamp = new(2028, 3, 1, 10, 20, 30, DateTimeKind.Utc);

    [Fact]
    public void Validation_ReturnsAllErrorsAndAcceptsZeroAnd300Characters()
    {
        var empty = new FinancialTransaction();
        var errors = TransactionWriteCoordinator.Validate(empty);
        Assert.Equal(9, errors.Count);
        Assert.Contains(errors, x => x.Contains("тип") && x.Contains("Выберите"));
        Assert.Contains(errors, x => x.Contains("лицо ДО"));
        Assert.Contains(errors, x => x.Contains("лицо ПОСЛЕ"));
        empty.Description = new string('x', 301);
        Assert.Equal(10, TransactionWriteCoordinator.Validate(empty).Count);
        var valid = Valid();
        valid.TypeId = 0;
        valid.Amount = valid.AmountRub = valid.Quantity = 0;
        valid.Description = new string('x', 300);
        Assert.Empty(TransactionWriteCoordinator.Validate(valid));
    }

    [Fact]
    public async Task MoneyPrecision_FineInputIsRejectedBeforeDml()
    {
        var target = Valid();
        target.Id = 0;
        target.Quantity = 1.23456m;
        var connection = Connection();
        using var db = Manager(connection);
        Assert.Contains(TransactionWriteCoordinator.Validate(target), x => x.Contains("не более 4 знаков"));
        await Assert.ThrowsAsync<FormatException>(() => Save(db, null, target, AllWarnings(target)));
        Assert.Empty(connection.CommandLog);
        target.Quantity = 1.2345m;
        Assert.DoesNotContain(TransactionWriteCoordinator.Validate(target), x => x.Contains("не более 4 знаков"));
    }

    [Theory]
    [InlineData(1, 900, 10, 5)]
    [InlineData(61, 900, 10, 5)]
    [InlineData(62, 900, 10, 5)]
    [InlineData(63, 900, 10, 5)]
    [InlineData(12, 900, 10, 5)]
    public void Normalization_UsesOnlyManualRules(int type, int currency, decimal amount, decimal rub)
    {
        var row = Valid();
        row.TypeId = type;
        row.CurrencyId = currency;
        row.Amount = amount;
        row.AmountRub = rub;
        row.ResourceId = 777;
        row.Quantity = 123.456m;
        TransactionWriteCoordinator.NormalizeForSave(row);
        if (type is 1 or 61 or 62 or 63)
        {
            Assert.Equal(currency, row.ResourceId);
            Assert.Equal(amount, row.Quantity);
        }
        else
        {
            Assert.Equal(777, row.ResourceId);
            Assert.Equal(123.456m, row.Quantity);
        }
        Assert.Equal(rub, row.AmountRub);
        row.CurrencyId = (int)Валюты.Рубль;
        TransactionWriteCoordinator.NormalizeForSave(row);
        Assert.Equal(amount, row.AmountRub);
    }

    [Fact]
    public void Warnings_AreIndependentAndCashTypesSkipOnlyContract()
    {
        var row = Valid();
        row.BasisDocumentId = row.ProofDocumentId = row.ContractDocumentId = null;
        row.StoreBeforeId = row.StoreAfterId = null;
        Assert.Equal(5, TransactionWriteCoordinator.Warnings(row).Count);
        row.TypeId = 61;
        Assert.Equal(4, TransactionWriteCoordinator.Warnings(row).Count);
        Assert.DoesNotContain(TransactionWarningKind.Contract, TransactionWriteCoordinator.Warnings(row));
    }

    [Fact]
    public async Task Create_ReturnsReadRowAndCurrentAuthor()
    {
        var target = Valid();
        target.Id = 0;
        var stored = target.Clone();
        stored.Id = 501;
        stored.ChangedBy = 54;
        stored.ChangedAt = Stamp;
        var connection = Connection(Grant(), Type(), Script.Rows(), Script.Scalar(501), Row(stored), Row(stored));
        using var db = Manager(connection);
        var result = await Save(db, null, target, AllWarnings(target));
        Assert.Equal(TransactionWriteStatus.Saved, result.Status);
        Assert.Equal(501, result.Id);
        Assert.Equal(stored.Description, result.Transaction?.Description);
        Assert.Equal(1, connection.CommittedTransactions);
        var insert = connection.ParameterLog.Single(x => x.ContainsKey("Description") && x.ContainsKey("ChangedBy"));
        Assert.Equal(54, insert["ChangedBy"]);
    }

    [Fact]
    public async Task Create_RejectsExistingIdAndWarningsWithoutDml()
    {
        var target = Valid();
        target.Id = 42;
        var connection = Connection();
        using var db = Manager(connection);
        await Assert.ThrowsAsync<FormatException>(() => Save(db, null, target, []));
        Assert.Empty(connection.CommandLog);
        target.Id = 0;
        target.BasisDocumentId = null;
        var confirmation = await Assert.ThrowsAsync<TransactionConfirmationRequiredException>(() => Save(db, null, target, []));
        Assert.Equal(new[] { TransactionWarningKind.Basis }, confirmation.Warnings);
        Assert.Empty(connection.CommandLog);
    }

    [Fact]
    public async Task Update_ChangesOnlyDescriptionAndReadsSameKey()
    {
        var original = Existing();
        var target = original.Clone();
        target.Description = "Новое назначение";
        var stored = target.Clone();
        stored.ChangedBy = 54;
        stored.ChangedAt = Stamp.AddSeconds(1);
        var connection = Connection(Grant(), Type(), Script.Rows(), Row(original), Script.Scalar(1), Row(stored), Row(stored));
        using var db = Manager(connection);
        var result = await Save(db, original, target, AllWarnings(target));
        Assert.Equal(TransactionWriteStatus.Saved, result.Status);
        Assert.Equal(42, result.Id);
        var update = connection.CommandLog.Single(x => x.Contains("UPDATE dbo.vwТранзакции"));
        Assert.Contains("Примечание=@Description", update);
        Assert.DoesNotContain("Сумма=@Amount,", update);
        Assert.DoesNotContain("КодЛицаДО=@PersonBeforeId", update);
        Assert.Contains("DATEADD(ms,4,Изменено)", update);
    }

    [Theory]
    [InlineData(false, TransactionWriteStatus.Conflict)]
    [InlineData(true, TransactionWriteStatus.NotFound)]
    public async Task Update_DistinguishesConflictAndMissing(bool missing, TransactionWriteStatus expected)
    {
        var original = Existing();
        var current = original.Clone();
        current.Description = "Чужая правка";
        var target = original.Clone();
        target.Description = "Моя правка";
        var connection = Connection(Grant(), Type(), Script.Rows(), missing ? Script.Rows() : Row(current));
        using var db = Manager(connection);
        var result = await Save(db, original, target, AllWarnings(target));
        Assert.Equal(expected, result.Status);
        Assert.Equal(1, connection.RolledBackTransactions);
        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции"));
    }

    [Fact]
    public async Task CommitFailure_PreservesGeneratedIdAndForbidsBlindRetry()
    {
        var target = Valid();
        target.Id = 0;
        var stored = target.Clone();
        stored.Id = 501;
        stored.ChangedBy = 54;
        stored.ChangedAt = Stamp;
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Grant(), Type(), Script.Rows(), Script.Scalar(501), Row(stored)]))
        {
            AllowTransactions = true,
            CommitFailure = new InvalidOperationException("commit unknown")
        };
        using var db = Manager(connection);
        var error = await Assert.ThrowsAsync<TransactionCommitUnknownException>(() => Save(db, null, target, AllWarnings(target)));
        Assert.Equal(501, error.Id);
        Assert.True(error.Creating);
        Assert.Equal(0, connection.CommittedTransactions);
    }

    [Fact]
    public async Task ReadFailureAfterCommit_IsCommittedButNotSavedReadback()
    {
        var target = Valid();
        target.Id = 0;
        var stored = target.Clone();
        stored.Id = 501;
        stored.ChangedBy = 54;
        stored.ChangedAt = Stamp;
        var connection = Connection(Grant(), Type(), Script.Rows(), Script.Scalar(501), Row(stored), Script.Error(new InvalidOperationException("read")));
        using var db = Manager(connection);
        var result = await Save(db, null, target, AllWarnings(target));
        Assert.Equal(TransactionWriteStatus.ReadFailed, result.Status);
        Assert.True(result.Committed);
        Assert.Equal(501, result.Id);
        Assert.Equal(1, connection.CommittedTransactions);
    }

    [Fact]
    public async Task WriterFromAnotherGroup_IsRejectedBeforeDml()
    {
        var target = Valid();
        target.Id = 0;
        var connection = Connection(Grant(), Type(), Script.Rows());
        using var db = Manager(connection);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TransactionWriteCoordinator.SaveCoreAsync(db,
            Actor(Роли.Финансист_платежей), new TransactionAccess { CanBrowse = true, CanCreate = true, WritePayments = true },
            null, target, AllWarnings(target), default));
        Assert.Equal(1, connection.RolledBackTransactions);
        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("INSERT INTO dbo.vwТранзакции"));
    }

    [Fact]
    public async Task Delete_RequiresSameSnapshotAndConfirmsAbsence()
    {
        var original = Existing();
        var connection = Connection(Grant(), Row(original), Script.Scalar(1), Script.Rows());
        using var db = Manager(connection);
        var result = await TransactionWriteCoordinator.DeleteCoreAsync(db, Actor(),
            new TransactionAccess { CanBrowse = true, CanDelete = true, WriteRealization = true }, original, default);
        Assert.Equal(TransactionWriteStatus.Deleted, result.Status);
        Assert.Equal(1, connection.CommittedTransactions);
        Assert.Contains(connection.CommandLog, x => x.Contains("DELETE FROM dbo.vwТранзакции"));
    }

    [Theory]
    [InlineData(999, false)]
    [InlineData(201, true)]
    public async Task SavePublic_RoleScopeIsCheckedOnOriginalAndTarget(int rolePerson, bool changeTarget)
    {
        DapperColumnMapper.Initialize();
        var original = Existing();
        var target = original.Clone();
        target.Description = "scope";
        if (changeTarget)
        {
            target.PersonBeforeId = 999;
            target.PersonAfterId = 998;
        }
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", rolePerson)))
        ]), false));
        var connection = Connection(Grant(), Type());
        using var documents = Manager(connection);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TransactionWriteCoordinator.SaveAsync(
            documents, users, Manager(new ScriptedConnection(new Queue<ScriptEntry>())), "TEST\\user",
            original, target, AllWarnings(target)));

        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции"));
        Assert.Equal(0, connection.CommittedTransactions);
    }

    [Fact]
    public async Task SavePublic_RevokedRoleBeforeDmlIsRejected()
    {
        DapperColumnMapper.Initialize();
        var original = Existing();
        var target = original.Clone();
        target.Description = "scope";
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0))),
            Script.Rows(Script.Row(("КодСотрудника", 54))), Script.Rows()
        ]), false));
        var connection = Connection(Grant(), Type(), Grant(), Type());
        using var documents = Manager(connection);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TransactionWriteCoordinator.SaveAsync(
            documents, users, Manager(new ScriptedConnection(new Queue<ScriptEntry>())), "TEST\\user",
            original, target, AllWarnings(target)));

        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции"));
        Assert.Equal(0, connection.CommittedTransactions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavePublic_DuplicateCompositionRequiresCurrentConsent(bool changed)
    {
        DapperColumnMapper.Initialize();
        var original = Existing();
        var target = original.Clone();
        target.Description = "duplicate";
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0))),
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0)))
        ]), false));
        var existing = changed ? new[] { 77, 88 } : new[] { 77 };
        var connection = Connection(Grant(), Type(), Grant(), Type(), Script.Rows(existing.Select(id => Script.Row(("Value", id))).ToArray()));
        using var documents = Manager(connection);
        string[] consent = changed
            ? [TransactionDuplicateConfirmationRequiredException.CompositionToken(102, [77])]
            : [];

        var error = await Assert.ThrowsAsync<TransactionDuplicateConfirmationRequiredException>(() =>
            TransactionWriteCoordinator.SaveAsync(documents, users,
                Manager(new ScriptedConnection(new Queue<ScriptEntry>())), "TEST\\user", original, target,
                AllWarnings(target), acknowledgedDuplicates: consent));

        Assert.Equal(changed ? [77, 88] : [77], error.Rows[102]);
        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции"));
        Assert.Equal(1, connection.RolledBackTransactions);
        Assert.Equal(0, connection.CommittedTransactions);
    }

    [Fact]
    public async Task SavePublic_DocumentSystemStoreAfterPassesWithoutBypassFlag()
    {
        DapperColumnMapper.Initialize();
        var target = Valid();
        target.Id = 0;
        target.BasisDocumentId = target.ProofDocumentId = target.ContractDocumentId = target.AnnexDocumentId = null;
        target.ProjectBeforeId = target.ProjectAfterId = null;
        target.StoreAfterId = (int)Склады.Потери;
        target.TypeId = (int)ТипыТранзакций.Перемещение;
        target.GroupId = 2;
        var stored = target.Clone();
        stored.Id = 501;
        stored.ChangedBy = 54;
        stored.ChangedAt = Stamp;
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0))),
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0)))
        ]), false));
        using var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Id", 201), ("Name", "ДО"))),
            Script.Rows(Script.Row(("Id", 202), ("Name", "ПОСЛЕ"))),
            Script.Rows(Script.Row(("Id", 301), ("Name", "Склад")))
        ]), false));
        var moveType = Script.Rows(Script.Row(("Id", (int)ТипыТранзакций.Перемещение), ("GroupId", 2)));
        var connection = Connection(Grant(), moveType, Grant(), moveType, Script.Scalar(501), Row(stored), Row(stored));
        using var documents = Manager(connection);

        var result = await TransactionWriteCoordinator.SaveAsync(documents, users, people, "TEST\\user", null,
            target, AllWarnings(target));

        Assert.Equal(TransactionWriteStatus.Saved, result.Status);
        Assert.Equal(1, connection.CommittedTransactions);
        Assert.Single(connection.CommandLog, x => x.Contains("INSERT INTO dbo.vwТранзакции"));
    }

    [Fact]
    public async Task SavePublic_ManualRealizationCannotSelectLossStore()
    {
        DapperColumnMapper.Initialize();
        var target = Valid();
        target.Id = 0;
        target.BasisDocumentId = target.ProofDocumentId = target.ContractDocumentId = target.AnnexDocumentId = null;
        target.ProjectBeforeId = target.ProjectAfterId = null;
        target.StoreAfterId = (int)Склады.Потери;
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0)))
        ]), false));
        using var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Id", 201), ("Name", "ДО"))),
            Script.Rows(Script.Row(("Id", 202), ("Name", "ПОСЛЕ"))),
            Script.Rows(Script.Row(("Id", 301), ("Name", "Склад")))
        ]), false));
        var connection = Connection(Grant(), Type());
        using var documents = Manager(connection);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TransactionWriteCoordinator.SaveAsync(
            documents, users, people, "TEST\\user", null, target, AllWarnings(target)));

        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("INSERT INTO dbo.vwТранзакции"));
        Assert.Equal(0, connection.CommittedTransactions);
    }

    [Fact]
    public async Task UpdateSetPublic_WithoutEditRightRejectsBeforeDml()
    {
        DapperColumnMapper.Initialize();
        var original = Existing();
        var primary = original.Clone();
        primary.Description = "changed";
        var additional = Valid();
        additional.Id = 0;
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0)))
        ]), false));
        var denied = Script.Rows(Script.Row(("CanBrowse", true), ("CanSelect", true),
            ("CanInsert", true), ("CanUpdate", false), ("CanDelete", false)));
        var connection = Connection(denied);
        using var documents = Manager(connection);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TransactionWriteCoordinator.UpdateSetAsync(
            documents, users, Manager(new ScriptedConnection(new Queue<ScriptEntry>())), "TEST\\user",
            original, [primary, additional], 0, AllWarnings(primary)));

        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции") ||
            x.Contains("INSERT INTO dbo.vwТранзакции") || x.Contains("DELETE FROM dbo.vwТранзакции"));
        Assert.Equal(0, connection.CommittedTransactions);
    }

    private static Employee Actor(Роли role = Роли.Финансист_реализации)
    {
        var employee = new Employee { Id = 54 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)role, PersonId = 0 }]);
        return employee;
    }

    private static Task<TransactionWriteResult> Save(DbManager db, FinancialTransaction? original,
        FinancialTransaction target, IReadOnlyCollection<TransactionWarningKind> warnings) =>
        TransactionWriteCoordinator.SaveCoreAsync(db, Actor(),
            new TransactionAccess { CanBrowse = true, CanCreate = true, CanEdit = true, WriteRealization = true }, original, target, warnings, default);

    private static TransactionWarningKind[] AllWarnings(FinancialTransaction target) =>
        TransactionWriteCoordinator.Warnings(target).ToArray();

    private static FinancialTransaction Valid() => new()
    {
        TypeId = 12, GroupId = 2, Date = Stamp.Date, BasisDocumentId = 101, ProofDocumentId = 102,
        ContractDocumentId = 103, AnnexDocumentId = 104, PersonBeforeId = 201, PersonAfterId = 202,
        StoreBeforeId = 301, StoreAfterId = 302, ProjectBeforeId = 401, ProjectAfterId = 402,
        AmountRub = 500, CurrencyId = 900, Amount = 10, ResourceId = 777, Quantity = 2.5m,
        Description = "Тестовая операция", ChangedBy = 7, ChangedAt = Stamp
    };

    private static FinancialTransaction Existing()
    {
        var row = Valid();
        row.Id = 42;
        return row;
    }

    private static ScriptEntry Grant() => Script.Rows(Script.Row(("CanBrowse", true), ("CanSelect", true),
        ("CanInsert", true), ("CanUpdate", true), ("CanDelete", true)));

    private static ScriptEntry Type() => Script.Rows(Script.Row(("Id", 12), ("GroupId", 2)));

    private static ScriptEntry Row(FinancialTransaction x) => Script.Rows(Script.Row(
        ("КодТранзакции", x.Id), ("КодТипаТранзакции", V(x.TypeId)), ("КодГруппыТиповТранзакций", V(x.GroupId)),
        ("Дата", V(x.Date)), ("КодДокументаОснования", V(x.BasisDocumentId)),
        ("КодДокументаПодтверждения", V(x.ProofDocumentId)), ("КодДокументаДоговора", V(x.ContractDocumentId)),
        ("КодДокументаПриложения", V(x.AnnexDocumentId)), ("КодДокументаСФ", V(x.InvoiceDocumentId)),
        ("КодХранителяДо", V(x.KeeperBeforeId)), ("КодХранителяПосле", V(x.KeeperAfterId)),
        ("КодЛицаДО", V(x.PersonBeforeId)),
        ("КодЛицаПОСЛЕ", V(x.PersonAfterId)), ("КодСкладаДО", V(x.StoreBeforeId)),
        ("КодСкладаПОСЛЕ", V(x.StoreAfterId)), ("КодБизнесПроектаДО", V(x.ProjectBeforeId)),
        ("КодБизнесПроектаПОСЛЕ", V(x.ProjectAfterId)), ("СуммаРуб", V(x.AmountRub)),
        ("КодВалюты", V(x.CurrencyId)), ("Сумма", V(x.Amount)), ("КодРесурса", V(x.ResourceId)),
        ("Количество", V(x.Quantity)), ("Примечание", V(x.Description)), ("Изменил", V(x.ChangedBy)),
        ("Изменено", V(x.ChangedAt))));

    private static object V(object? value) => value ?? DBNull.Value;

    private static ScriptedConnection Connection(params ScriptEntry[] entries) =>
        new(new Queue<ScriptEntry>(entries)) { AllowTransactions = true };

    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);
}
