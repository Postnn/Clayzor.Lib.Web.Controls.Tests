using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Проверка настоящего шлюза и отнесения ошибки без изменения объектов или данных.
/// Подключение передаёт вызывающий локальный диагностический процесс, CI его не использует.</summary>
public static class DocumentTransactionProbe
{
    private const string Inside="SELECT @@TRANCOUNT";
    private const string Invalid="SELECT CONVERT(int, @Value)";

    private sealed class Diagnostics : ISqlErrorHandler
    {
        internal int Calls;
        internal bool Correct;
        /// <inheritdoc/>
        public void HandleSqlError(SqlException exception,string connectionString,string commandText,
            IReadOnlyList<(string Name,object? Value)> parameters)
        {
            Calls++;
            Correct=exception.Number==245 && commandText==Invalid;
        }
    }

    /// <summary>Запускает два SELECT в транзакции. После отказа проверяет доступность отдельной операции.</summary>
    public static async Task<string> VerifyAsync(string connection,CancellationToken ct)
    {
        var signals=new Diagnostics();
        using var db=new DbManager(connection,signals);
        var before=0;
        var rejected=false;
        try
        {
            await DocumentDb.TransactionAsync<int>(db,Inside,new {},async (sql,tx)=>
            {
                before=await sql.QuerySingleWithSqlContextAsync<int>(new(Inside,transaction:tx,cancellationToken:ct));
                return await sql.QuerySingleWithSqlContextAsync<int>(new(Invalid,new { Value="invalid" },tx,cancellationToken:ct));
            },ct);
        }
        catch (DocumentWriteException error) when (!error.Uncertain && error.InnerException is SqlException { Number:245 })
        {
            rejected=true;
        }
        if (!rejected || !signals.Correct || signals.Calls!=1 || before!=1)
            throw new InvalidOperationException("Ошибка не сопоставлена с единственной второй командой.");
        var after=(await db.QueryRequiredAsync<int>(Inside,null,ct)).Single();
        if (after!=0 || signals.Calls!=1) throw new InvalidOperationException("Шлюз не освобождён.");
        return "SELECT 1, SQL 245, rollback, SELECT 0, diagnostics 1";
    }
}
