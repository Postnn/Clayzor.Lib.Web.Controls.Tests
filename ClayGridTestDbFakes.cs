using System.Collections;
using System.Data;
using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>
/// Fake-инфраструктура БД для bUnit-тестов ClayGrid (CGFR1 §34).
/// Позволяет скриптовать ответы на SQL-запросы без реального SQL Server.
/// Использует internal seam <c>DbManager(string, ISqlErrorHandler?, Func&lt;DbConnection&gt;)</c>.
/// </summary>

/// <summary>
/// DataReader, оборачивающий <see cref="List{Dictionary{string, object?}}"/> для Dapper.
/// </summary>
internal class ScriptedDataReader : DbDataReader
{
    private readonly List<Dictionary<string, object?>> _rows;
    private int _index = -1;

    public ScriptedDataReader(List<Dictionary<string, object?>> rows) => _rows = rows;

    public override int FieldCount => _rows.Count > 0 ? _rows[0].Count : 0;
    public override int RecordsAffected => -1;
    public override bool HasRows => _rows.Count > 0;
    public override bool IsClosed => false;
    public override int Depth => 0;

    public override bool Read() => ++_index < _rows.Count;
    public override bool NextResult() => false;

    public override string GetName(int i) => _rows[0].Keys.ElementAt(i);
    public override int GetOrdinal(string name)
    {
        for (int i = 0; i < _rows[0].Count; i++)
            if (string.Equals(_rows[0].Keys.ElementAt(i), name, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    public override object GetValue(int i) => _rows[_index].Values.ElementAt(i) ?? DBNull.Value;
    public override int GetValues(object[] values)
    {
        var count = Math.Min(values.Length, FieldCount);
        for (int j = 0; j < count; j++) values[j] = GetValue(j) ?? DBNull.Value;
        return count;
    }

    public override bool IsDBNull(int i) => GetValue(i) is DBNull;

    public override Type GetFieldType(int i) => typeof(object);

    // Неиспользуемые Dapper mandatory overrides
    public override bool GetBoolean(int i) => throw new NotSupportedException();
    public override byte GetByte(int i) => throw new NotSupportedException();
    public override long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length) => throw new NotSupportedException();
    public override char GetChar(int i) => throw new NotSupportedException();
    public override long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length) => throw new NotSupportedException();
    public override string GetDataTypeName(int i) => "nvarchar";
    public override DateTime GetDateTime(int i) => throw new NotSupportedException();
    public override decimal GetDecimal(int i) => throw new NotSupportedException();
    public override double GetDouble(int i) => throw new NotSupportedException();
    public override float GetFloat(int i) => throw new NotSupportedException();
    public override Guid GetGuid(int i) => throw new NotSupportedException();
    public override short GetInt16(int i) => throw new NotSupportedException();
    public override int GetInt32(int i) => Convert.ToInt32(GetValue(i));
    public override long GetInt64(int i) => Convert.ToInt64(GetValue(i));
    public override string GetString(int i) => GetValue(i).ToString() ?? "";
    public override object this[int i] => GetValue(i);
    public override object? this[string name] => GetValue(GetOrdinal(name));
    public override IEnumerator GetEnumerator() => throw new NotSupportedException();
}

/// <summary>
/// Одна запись скрипта для <see cref="ScriptedCommand"/>:
/// Rows/Reader (список словарей) для ExecuteDbDataReaderAsync,
/// Scalar (int) для ExecuteScalarAsync,
/// AffectedRows для ExecuteNonQueryAsync.
/// </summary>
internal sealed class ScriptEntry
{
    public List<Dictionary<string, object?>>? Rows { get; init; }
    public Func<DbDataReader>? ReaderFactory { get; init; }
    public int? Scalar { get; init; }
    public int? AffectedRows { get; init; }
    public Action<DbParameterCollection>? SetNonQueryOutputs { get; init; }
    public Action<DbParameterCollection>? SetReaderOutputs { get; init; }
    public Exception? Exception { get; init; }
    public TaskCompletionSource? Started { get; init; }
    public TaskCompletionSource? Release { get; init; }
    public bool IgnoreCancellation { get; init; }
}

/// <summary>
/// DbCommand, возвращающий скриптованные данные. Выполняет один <see cref="ScriptEntry"/>.
/// Entry извлекается из очереди ЛЕНИВО — при первом Execute, а не при CreateDbCommand.
/// Иначе потерянные команды (созданы, но не выполнены) сбивают порядок очереди.
/// </summary>
internal sealed class ScriptedCommand : DbCommand
{
    private readonly ScriptedConnection _owner;
    private readonly FakeParameterCollection _parameters = new();
    private ScriptEntry? _entry;
    public List<string> CommandLog { get; }

    public ScriptedCommand(ScriptedConnection owner, List<string> commandLog)
    {
        _owner = owner;
        CommandLog = commandLog;
    }

    public override string CommandText { get; set; } = "";
    public override int CommandTimeout { get; set; }
    public override CommandType CommandType { get; set; } = CommandType.Text;
    public override UpdateRowSource UpdatedRowSource { get; set; }
    protected override DbConnection? DbConnection { get; set; }
    protected override DbTransaction? DbTransaction { get; set; }
    protected override DbParameterCollection DbParameterCollection => _parameters;
    public override bool DesignTimeVisible { get; set; }

    public override void Cancel() { }
    public override void Prepare() { }
    protected override DbParameter CreateDbParameter() => new FakeParameter();

    private ScriptEntry GetEntry() => _owner.Respond is { } respond ? respond(this) : _entry ??= _owner.DequeueEntry();

    public override int ExecuteNonQuery()
    {
        using var operation = _owner.TrackOperation?.Invoke();
        var e = GetEntry();
        CommandLog.Add(CommandText);
        _owner.ExecutionLog.Add("ExecuteNonQuery");
        if (e.Exception is not null) throw e.Exception;
        e.SetNonQueryOutputs?.Invoke(DbParameterCollection);
        return e.AffectedRows ?? 1;
    }

    public override object? ExecuteScalar()
    {
        using var operation = _owner.TrackOperation?.Invoke();
        var e = GetEntry();
        CommandLog.Add(CommandText);
        if (e.Exception is not null) throw e.Exception;
        return (object?)e.Scalar;
    }

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        using var operation = _owner.TrackOperation?.Invoke();
        var e = GetEntry();
        CommandLog.Add(CommandText);
        _owner.ParameterLog.Add(DbParameterCollection.Cast<DbParameter>()
            .ToDictionary(parameter => parameter.ParameterName, parameter => parameter.Value));
        if (e.Exception is not null) throw e.Exception;
        e.SetReaderOutputs?.Invoke(DbParameterCollection);
        return e.ReaderFactory?.Invoke() ?? new ScriptedDataReader(e.Rows ?? []);
    }

    public override async Task<int> ExecuteNonQueryAsync(CancellationToken ct)
    {
        using var operation = _owner.TrackOperation?.Invoke();
        var e = GetEntry();
        CommandLog.Add(CommandText);
        _owner.ExecutionLog.Add("ExecuteNonQueryAsync");
        _owner.ParameterLog.Add(DbParameterCollection.Cast<DbParameter>()
            .ToDictionary(parameter => parameter.ParameterName, parameter => parameter.Value));
        _owner.TimeoutLog.Add(CommandTimeout);
        foreach (var parameter in DbParameterCollection.Cast<DbParameter>()
                     .Where(parameter => parameter.Direction == ParameterDirection.ReturnValue && parameter.Value is null or DBNull))
            parameter.Value = 0;
        e.Started?.TrySetResult();
        if (e.Release is not null)
            await (e.IgnoreCancellation ? e.Release.Task : e.Release.Task.WaitAsync(ct));
        if (e.Exception is not null) throw e.Exception;
        e.SetNonQueryOutputs?.Invoke(DbParameterCollection);
        return e.AffectedRows ?? 1;
    }

    public override async Task<object?> ExecuteScalarAsync(CancellationToken ct)
    {
        using var operation = _owner.TrackOperation?.Invoke();
        var e = GetEntry();
        CommandLog.Add(CommandText);
        _owner.ParameterLog.Add(DbParameterCollection.Cast<DbParameter>()
            .ToDictionary(parameter => parameter.ParameterName, parameter => parameter.Value));
        e.Started?.TrySetResult();
        if (e.Release is not null)
            await (e.IgnoreCancellation ? e.Release.Task : e.Release.Task.WaitAsync(ct));
        if (e.Exception is not null) throw e.Exception;
        return e.Scalar;
    }

    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken ct)
    {
        using var operation = _owner.TrackOperation?.Invoke();
        if (_owner.EmulateEquipmentIdentity &&
            CommandText.Contains("SID = SUSER_SID() AND @WindowsPrincipal = SUSER_SNAME()", StringComparison.Ordinal))
            return new ScriptedDataReader([Script.Row(
                ("КодСотрудника", 4), ("Сотрудник", "Тестов Администратор"),
                ("Employee", "Test"), ("КодЛицаЗаказчика", 1))]);
        var e = GetEntry();
        CommandLog.Add(CommandText);
        _owner.ParameterLog.Add(DbParameterCollection.Cast<DbParameter>()
            .ToDictionary(parameter => parameter.ParameterName, parameter => parameter.Value));
        _owner.ParameterSizeLog.Add(DbParameterCollection.Cast<DbParameter>()
            .ToDictionary(parameter => parameter.ParameterName, parameter => parameter.Size));
        e.Started?.TrySetResult();
        if (e.Release is not null)
            await (e.IgnoreCancellation ? e.Release.Task : e.Release.Task.WaitAsync(ct));
        if (e.Exception is not null) throw e.Exception;
        e.SetReaderOutputs?.Invoke(DbParameterCollection);
        var rows = e.Rows ?? (e.Scalar is int scalar ? [Script.Row(("Value", scalar))] : []);
        return e.ReaderFactory?.Invoke() ?? new ScriptedDataReader(rows);
    }
}

/// <summary>
/// DbConnection, создающая <see cref="ScriptedCommand"/> с ленивым извлечением <see cref="ScriptEntry"/>.
/// </summary>
internal sealed class ScriptedConnection : DbConnection
{
    private readonly Queue<ScriptEntry> _entries;

    /// <summary>Необязательный ответ по фактической команде. Без него используется прежняя очередь.</summary>
    internal Func<DbCommand, ScriptEntry>? Respond { get; init; }
    internal Func<IDisposable>? TrackOperation { get; init; }

    private ConnectionState _state;
    public List<string> CommandLog { get; } = [];
    public List<Dictionary<string, object?>> ParameterLog { get; } = [];
    public List<Dictionary<string, int>> ParameterSizeLog { get; } = [];
    public List<int> TimeoutLog { get; } = [];
    public List<string> ExecutionLog { get; } = [];

    /// <summary>Эмулирует подтверждённую Windows/SQL-идентичность для старых сценариев EquipmentForm.</summary>
    internal bool EmulateEquipmentIdentity { get; }

    public ScriptedConnection(Queue<ScriptEntry> entries, bool emulateEquipmentIdentity = true)
    {
        _entries = entries;
        EmulateEquipmentIdentity = emulateEquipmentIdentity;
    }

    public override string ConnectionString { get; set; } = "";
    public override string Database => "";
    public override string DataSource => "";
    public override string ServerVersion => "1.0";
    public override ConnectionState State => _state;

    public override void Open() => _state = ConnectionState.Open;
    public override Task OpenAsync(CancellationToken ct) { Open(); return Task.CompletedTask; }
    public override void Close() => _state = ConnectionState.Closed;
    /// <inheritdoc/>
    protected override DbCommand CreateDbCommand() => new ScriptedCommand(this, CommandLog) { Connection=this };

    /// <summary>Необязательная транзакция с изолированной копией данных транспортного теста.</summary>
    internal Func<DbConnection,IsolationLevel,DbTransaction>? TransactionFactory { get; init; }
    internal bool AllowTransactions { get; init; }
    internal ScriptEntry? FallbackEntry { get; set; }
    internal int CommittedTransactions { get; private set; }
    internal int RolledBackTransactions { get; private set; }
    internal Exception? CommitFailure { get; init; }
    internal Exception? RollbackFailure { get; init; }

    protected override DbTransaction BeginDbTransaction(IsolationLevel il) =>
        TransactionFactory?.Invoke(this,il) ??
        (AllowTransactions ? new ScriptedTransaction(this, il) : throw new NotSupportedException());

    private sealed class ScriptedTransaction(ScriptedConnection owner, IsolationLevel isolation) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => isolation;
        protected override DbConnection DbConnection => owner;
        public override void Commit()
        {
            if (owner.CommitFailure is { } failure)
                throw failure;
            owner.CommittedTransactions++;
        }
        public override void Rollback()
        {
            owner.RolledBackTransactions++;
            if (owner.RollbackFailure is { } failure) throw failure;
        }
    }
    public override void ChangeDatabase(string name) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { _state = ConnectionState.Closed; }

    /// <summary>Извлекает следующий entry. Бросает, если очередь пуста — скрипт неполон.</summary>
    internal ScriptEntry DequeueEntry()
        => _entries.Count > 0
            ? _entries.Dequeue()
            : FallbackEntry ?? throw new InvalidOperationException(
                "ScriptedConnection: очередь скриптов пуста — DB-вызовов больше, чем script entries.");
}

/// <summary>
/// Реюз существующих <c>FakeParameterCollection</c> и <c>FakeParameter</c> из <c>DbManagerSeamTests</c>.
/// </summary>
internal sealed class FakeParameterCollection : DbParameterCollection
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

internal sealed class FakeParameter : DbParameter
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

/// <summary>Windows principal, используемый в тестах серверной авторизации EquipmentForm.</summary>
internal sealed class TestAuthenticationStateProvider : AuthenticationStateProvider
{
    /// <inheritdoc />
    public override Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "DOMAIN\\devadmin")], "Negotiate");
        return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(identity)));
    }
}

/// <summary>
/// Fake <see cref="ISqlErrorHandler"/> для тестов — подавляет ошибки.
/// </summary>
internal sealed class FakeSqlErrorHandler : Clayzor.Lib.DALC.ISqlErrorHandler
{
    public void HandleSqlError(Microsoft.Data.SqlClient.SqlException exception, string connectionString,
        string commandText, IReadOnlyList<(string Name, object? Value)> parameters) { }
}

/// <summary>
/// Helper для создания script entry с reader-данными.
/// </summary>
internal static class Script
{
    public static ScriptEntry Rows(params Dictionary<string, object?>[] rows) => new() { Rows = rows.ToList() };
    public static ScriptEntry Scalar(int value) => new() { Scalar = value };
    public static ScriptEntry NonQuery(int affected = 1) => new() { AffectedRows = affected };
    public static ScriptEntry Error(Exception ex) => new() { Exception = ex };

    /// <summary>Строит строку-словарь для удобства.</summary>
    public static Dictionary<string, object?> Row(params (string Key, object? Value)[] pairs)
    {
        var d = new Dictionary<string, object?>();
        foreach (var (k, v) in pairs) d[k] = v;
        return d;
    }
}
