using Dapper;
using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Security.Principal;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.Win32.SafeHandles;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>
/// Behavioral tests через CTFR3.3/3.4 connection factory seam.
/// Fake DbConnection/DbCommand контролирует execution без реального SQL Server.
/// Gate-release tests используют ОДИН DbManager instance.
/// </summary>
public class DbManagerSeamTests
{
    private sealed class CountingHandler : ISqlErrorHandler
    {
        public int CallCount { get; private set; }
        public void HandleSqlError(SqlException exception, string connectionString,
            string commandText, IReadOnlyList<(string Name, object? Value)> parameters) => CallCount++;
    }

    private sealed class FakeConnection : DbConnection
    {
        private readonly Queue<FakeCommand> _commands;
        private ConnectionState _state;

        public FakeConnection(Queue<FakeCommand> commands) { _commands = commands; }
        public override string ConnectionString { get; set; } = "";
        public override string Database => "";
        public override string DataSource => "";
        public override string ServerVersion => "1.0";
        public override ConnectionState State => _state;
        public override void Open() => _state = ConnectionState.Open;
        public override Task OpenAsync(CancellationToken ct) { Open(); return Task.CompletedTask; }
        public override void Close() => _state = ConnectionState.Closed;
        protected override DbCommand CreateDbCommand() => _commands.Dequeue();
        protected override DbTransaction BeginDbTransaction(IsolationLevel il) => throw new NotSupportedException();
        public override void ChangeDatabase(string name) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { _state = ConnectionState.Closed; }
    }

    private sealed class FakeCommand : DbCommand
    {
        private readonly int _affectedRows;
        private readonly Exception? _exception;
        public FakeCommand(int affectedRows = 0, Exception? exception = null)
        { _affectedRows = affectedRows; _exception = exception; }

        public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => new FakeParameterCollection();
        public override bool DesignTimeVisible { get; set; }

        public override void Cancel() { }
        public override int ExecuteNonQuery() => _exception is not null ? throw _exception : _affectedRows;
        public override object? ExecuteScalar() => _exception is not null ? throw _exception : _affectedRows;
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter() => new FakeParameter();
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();

        public override async Task<int> ExecuteNonQueryAsync(CancellationToken ct)
        { await Task.Yield(); if (_exception is not null) throw _exception; return _affectedRows; }

        public override async Task<object?> ExecuteScalarAsync(CancellationToken ct)
        { await Task.Yield(); if (_exception is not null) throw _exception; return _affectedRows; }

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken ct)
            => throw new NotSupportedException();
    }

    private sealed class FakeParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> _list = [];
        public override int Count => _list.Count;
        public override object SyncRoot => this;
        public override int Add(object value) { _list.Add((DbParameter)value); return _list.Count - 1; }
        public override void AddRange(Array values) { foreach (var v in values) Add(v); }
        public override void Clear() => _list.Clear();
        public override bool Contains(object value) => _list.Contains((DbParameter)value);
        public override bool Contains(string value) => _list.Any(p => p.ParameterName == value);
        public override void CopyTo(Array array, int index) => _list.CopyTo((DbParameter[])array, index);
        public override IEnumerator<DbParameter> GetEnumerator() => _list.GetEnumerator();
        public override int IndexOf(object value) => _list.IndexOf((DbParameter)value);
        public override int IndexOf(string n) => _list.FindIndex(p => p.ParameterName == n);
        public override void Insert(int index, object value) => _list.Insert(index, (DbParameter)value);
        public override void Remove(object value) => _list.Remove((DbParameter)value);
        public override void RemoveAt(int index) => _list.RemoveAt(index);
        public override void RemoveAt(string n) => _list.RemoveAll(p => p.ParameterName == n);
        protected override DbParameter GetParameter(int index) => _list[index];
        protected override DbParameter GetParameter(string n) => _list.First(p => p.ParameterName == n);
        protected override void SetParameter(int index, DbParameter value) => _list[index] = value;
        protected override void SetParameter(string n, DbParameter value)
        { var idx = IndexOf(n); if (idx >= 0) _list[idx] = value; else Add(value); }
    }

    private sealed class FakeParameter : DbParameter
    {
        public override string ParameterName { get; set; } = "";
        public override object? Value { get; set; }
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; }
        public override bool IsNullable { get; set; }
        public override int Size { get; set; }
        public override string SourceColumn { get; set; } = "";
        public override bool SourceColumnNullMapping { get; set; }
        public override DataRowVersion SourceVersion { get; set; }
        public override void ResetDbType() { }
    }

    private static DbManager CreateDb(
        CountingHandler handler, Func<DbConnection> factory)
        => new("Server=test", handler, factory);

    [Fact]
    public void DistributedQueries_UseConfiguredServersAndEscapeNames()
    {
        using var db = new DbManager("Server=localhost", resourceDataSource: "[OTR-AGENT]", documentDataSource: "DOC]01");

        var contract = db.FormatDistributedQuery(SQLQueries.SELECT_ДоговорМобильнойСвязиПоИдентификатору);
        var accounting = db.FormatDistributedQuery(SQLQueries.UPDATE_ID_ОборудованиеБухУчета);

        Assert.Contains("[OTR-AGENT].[Справочники].dbo.vwЛица", contract);
        Assert.DoesNotContain("{0}", contract);
        Assert.Contains("[DOC]]01].[Документы].dbo.vwДокументы", accounting);
        Assert.DoesNotContain("{1}", accounting);
        using var independent = db.CreateIndependent();
        Assert.Equal(contract, independent.FormatDistributedQuery(SQLQueries.SELECT_ДоговорМобильнойСвязиПоИдентификатору));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void DistributedQueries_WithoutRemoteServersKeepLocalNames(string? dataSource)
    {
        using var db = new DbManager("Server=localhost", resourceDataSource: dataSource, documentDataSource: dataSource);

        var sql = db.FormatDistributedQuery("SELECT * FROM {0}.[Справочники].dbo.vwЛица; SELECT * FROM {1}.[Документы].dbo.vwДокументы;");

        Assert.Equal("SELECT * FROM [Справочники].dbo.vwЛица; SELECT * FROM [Документы].dbo.vwДокументы;", sql);
    }

    // ═══ Zero affected rows ═══

    [Fact]
    public async Task ExecuteAsync_ZeroAffectedRows_ReturnsZeroWithoutError()
    {
        var handler = new CountingHandler();
        var db = CreateDb(handler,
            () => new FakeConnection(new Queue<FakeCommand>([new(affectedRows: 0)])));

        var result = await db.ExecuteAsync("DELETE FROM t", new { id = 1 }, CommandType.Text);

        Assert.Equal(0, result);
        Assert.Equal(0, handler.CallCount);
    }

    // ═══ Ordinary non-connectivity SqlException + gate release (SAME instance) ═══

    [Fact]
    public async Task ExecuteAsync_NonConnectivitySqlException_ThrowsAndReleasesGate()
    {
        var handler = new CountingHandler();
        var ex = SqlExceptionFactory.Create(number: 547, message: "CHECK constraint violation");
        Assert.False(DbManager.IsConnectivityError(ex));

        // Queue: 1-й вызов → throw, 2-й → успех
        var queue = new Queue<FakeCommand>([
            new(exception: ex),
            new(affectedRows: 5)
        ]);
        var db = CreateDb(handler, () => new FakeConnection(queue));

        // 1-я операция — бросает
        var thrown = await Assert.ThrowsAsync<SqlException>(() =>
            db.ExecuteAsync("DELETE FROM t", new { id = 1 }, CommandType.Text));
        Assert.Equal(547, thrown.Number);
        Assert.Equal(1, handler.CallCount);

        // 2-я операция — тот же db, gate освобождён
        var result = await db.ExecuteAsync("DELETE FROM t");
        Assert.Equal(5, result);
        Assert.Equal(1, handler.CallCount); // handler не вызван повторно
    }

    // ═══ Cancellation + gate release (SAME instance) ═══

    [Fact]
    public async Task RunAsync_Cancellation_PropagatesAndReleasesGate()
    {
        var handler = new CountingHandler();
        // Queue: после cancellation ExecuteAsync должен выполниться
        var queue = new Queue<FakeCommand>([new(affectedRows: 42)]);
        var db = CreateDb(handler, () => new FakeConnection(queue));

        // Cancellation через RunDbAsync (internal seam на том же gate)
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            db.RunDbAsync<int>(_ => throw new OperationCanceledException()));

        Assert.Equal(0, handler.CallCount);

        // Тот же db — gate освобождён, операция успешна
        var result = await db.ExecuteAsync("DELETE FROM t");
        Assert.Equal(42, result);
        Assert.Equal(0, handler.CallCount);
    }

    // ═══ Reentrant handler — доказывает handler outside gate (CTFR3.5) ═══

    private sealed class ReentrantHandler : ISqlErrorHandler
    {
        public DbManager Db { get; set; } = null!;
        public bool ReentrantSucceeded { get; private set; }
        public string? CommandText { get; private set; }
        public int Calls { get; private set; }

        public void HandleSqlError(SqlException exception, string connectionString,
            string commandText, IReadOnlyList<(string Name, object? Value)> parameters)
        {
            Calls++;
            CommandText = commandText;
            // Handler должен мочь войти в тот же _gate → доказывает release до handler
            var task = Db.RunDbAsync<int>(_ => Task.FromResult(123));
            ReentrantSucceeded = task.Wait(TimeSpan.FromSeconds(2)) && task.Result == 123;
        }
    }

    [Fact]
    public async Task ConnectivityHandler_ExecutesOutsideGate_ReentrantSucceeds()
    {
        var ex = SqlExceptionFactory.Create(number: 53, message: "connection error");
        Assert.True(DbManager.IsConnectivityError(ex));

        // Queue: 1 → connectivity throw, 2 → success (для reentrant probe)
        var queue = new Queue<FakeCommand>([
            new(exception: ex),
            new(affectedRows: 123)
        ]);

        var handler = new ReentrantHandler();
        var db = new DbManager("Server=test", handler,
            () => new FakeConnection(queue));
        handler.Db = db;

        await Assert.ThrowsAsync<SqlException>(() =>
            db.ExecuteAsync("DELETE FROM t", new { id = 1 }, CommandType.Text));

        Assert.True(handler.ReentrantSucceeded,
            "Handler must be able to enter the same gate — proves handler executes AFTER gate release");
    }

    /// <summary>Отказ вложенной команды передаётся один раз после выхода из шлюза и сохраняет обёртку домена.</summary>
    [Fact]
    public async Task EnlistedFailureUnderDomainWrapperReportsExactCommandOutsideGate()
    {
        const string sql = "UPDATE Fixture SET Value=@id";
        var failure = SqlExceptionFactory.Create(207, "fixture declined");
        var wrapped = new InvalidOperationException("Rollback completed.", failure);
        var handler = new ReentrantHandler();
        using var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Error(failure)])) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", handler, () => connection);
        handler.Db = db;

        Assert.Same(wrapped, await Assert.ThrowsAsync<InvalidOperationException>(() => db.RunDbAsync<int>(async current =>
        {
            await using var tx = await current.BeginTransactionAsync();
            try
            {
                return await current.ExecuteWithSqlContextAsync(new CommandDefinition(sql, new { id = 42 }, tx));
            }
            catch (SqlException)
            {
                throw wrapped;
            }
        })));

        Assert.Equal(0, connection.CommittedTransactions);
        Assert.True(handler.ReentrantSucceeded);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(sql, handler.CommandText);
    }

    // ═══ API compatibility (CTFR3.4) ═══

    [Fact]
    public void Connection_PublicContract_IsSqlConnection()
    {
        var prop = typeof(DbManager).GetProperty(nameof(DbManager.Connection))!;
        Assert.Equal(typeof(SqlConnection), prop.PropertyType);
    }

    [Fact]
    public void RunAsync_PublicContract_AcceptsSqlConnectionLambda()
    {
        // Proof: компиляция этого метода подтверждает сигнатуру
        static Task<int> UseLegacyApi(DbManager db)
            => db.RunAsync<int>((SqlConnection c) => Task.FromResult(1));
    }

    private sealed class RecordingImpersonationExecutor : DbManager.IImpersonationExecutor
    {
        internal int Calls { get; private set; }

        public Task<T> RunAsync<T>(SafeAccessTokenHandle token, Func<Task<T>> action)
        {
            Calls++;
            return action();
        }
    }

    /// <summary>Общий resolver включает impersonation для обычного конструктора без дополнительных параметров.</summary>
    [Fact]
    public async Task RunAsync_WithConfiguredIdentityResolver_UsesImpersonation()
    {
        var identity = WindowsIdentity.GetCurrent();
        var executor = new RecordingImpersonationExecutor();
        DbManager.ConfigureWindowsImpersonation(() => identity);
        try
        {
            using var db = new DbManager("Server=test", null,
                () => new FakeConnection(new Queue<FakeCommand>([new(affectedRows: 7)])), impersonationExecutor: executor);

            var result = await db.ExecuteAsync("DELETE FROM t", commandType: CommandType.Text);

            Assert.Equal(7, result);
            Assert.Equal(1, executor.Calls);
            Assert.Same(identity, db.ImpersonationIdentity);
        }
        finally
        {
            DbManager.ConfigureWindowsImpersonation(null);
        }
    }

    /// <summary>Асинхронный resolver получает identity перед операцией, а не фиксирует отсутствие HttpContext при создании DbManager.</summary>
    [Fact]
    public async Task RunAsync_WithAsyncIdentityResolver_ResolvesIdentityAtExecutionTime()
    {
        WindowsIdentity? identity = null;
        var executor = new RecordingImpersonationExecutor();
        using var db = new DbManager("Server=test", null,
            () => new FakeConnection(new Queue<FakeCommand>([new(affectedRows: 9)])),
            impersonationIdentityResolver: () => Task.FromResult(identity), impersonationExecutor: executor);
        identity = WindowsIdentity.GetCurrent();

        var result = await db.ExecuteAsync("DELETE FROM t", commandType: CommandType.Text);

        Assert.Equal(9, result);
        Assert.Equal(1, executor.Calls);
    }

    /// <summary>Без identity сохраняется обычное выполнение от идентичности процесса.</summary>
    [Fact]
    public async Task RunAsync_WithoutIdentity_DoesNotUseImpersonation()
    {
        var executor = new RecordingImpersonationExecutor();
        using var db = new DbManager("Server=test", null,
            () => new FakeConnection(new Queue<FakeCommand>([new(affectedRows: 3)])), impersonationExecutor: executor);

        var result = await db.ExecuteAsync("DELETE FROM t", commandType: CommandType.Text);

        Assert.Equal(3, result);
        Assert.Equal(0, executor.Calls);
    }
}
