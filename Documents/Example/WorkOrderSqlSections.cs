using System.Data;
using System.Data.Common;
using Clayzor.Lib.Entities.Documents;
using Dapper;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>Пример адаптера внутри доверенной сборки. Тестовые имена команд существуют только у управляемого транспорта.</summary>
internal abstract class WorkOrderSqlSection<TRow>(string key) : ISqlDocumentSection where TRow:notnull
{
    /// <inheritdoc/>
    public string Key { get; }=key;

    /// <summary>Имена параметров конкретного набора не конструируются из ввода.</summary>
    protected abstract void Bind(DynamicParameters parameters,TRow data);

    /// <summary>Материализация предметных значений из независимого ответа.</summary>
    protected abstract TRow Parse(IReadOnlyDictionary<string,object> row);

    /// <summary>Фабрика самого типа задаёт неизменяемые правила.</summary>
    protected abstract DocumentSection<TRow> Create(int id,IEnumerable<DocumentRow<TRow>> rows);

    /// <inheritdoc/>
    public async Task<IDocumentSection> ReadAsync(DbConnection db,DbTransaction tx,int id,int actor,CancellationToken ct)
    {
        if (tx.Connection!=db) throw new InvalidOperationException("Подключение не принадлежит транзакции.");
        var data=await db.QueryAsync(new CommandDefinition(Key+".Read",new {id,actor},tx,
            commandType:CommandType.StoredProcedure,cancellationToken:ct));
        return Create(id,data.Cast<IDictionary<string,object>>().Select(row=>
            new DocumentRow<TRow>(Guid.NewGuid(),(int)row["Owner"],Key,(int)row["Id"],(long)row["Version"],
                Parse(new Dictionary<string,object>(row)))));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<RowReceipt>> WriteAsync(DbConnection db,DbTransaction tx,int id,int actor,
        IDocumentSection changes,CancellationToken ct)
    {
        if (changes is not DocumentSection<TRow> set || set.Key!=Key || id<=0 || actor<=0 ||
            set.DocumentId!=0 && set.DocumentId!=id || db!=tx.Connection || tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new DocumentConflictException();
        List<RowReceipt> result=[];
        foreach (var change in set.Plan())
        {
            var parameters=new DynamicParameters(new { Owner=id,Actor=actor,Id=change.Before?.Id,
                Version=change.Before?.Version,Position=change.Index });
            var action=change.After==null ? "Delete" : change.Before==null ? "Insert" : "Update";
            if (change.After!=null) Bind(parameters,change.After.Data);
            var receipt=await db.QuerySingleAsync<Reply>(new CommandDefinition(Key+"."+action,parameters,tx,
                commandType:CommandType.StoredProcedure,cancellationToken:ct));
            if (receipt.Owner!=id || receipt.Id<=0 || receipt.Version<=0 ||
                change.Before!=null && receipt.Id!=change.Before.Id || receipt.Deleted!=(change.After==null))
                throw new DocumentConflictException();
            if (change.After!=null)
                result.Add(new(Key,change.After.LocalId,receipt.Id,receipt.Version));
        }
        return result;
    }

    private sealed record Reply(int Owner,int Id,long Version,bool Deleted);
}

/// <summary>Адаптер ролей, в том числе проверка уникальности пары роль — лицо.</summary>
internal sealed class WorkOrderRoleRows() : WorkOrderSqlSection<Assignment>(WorkOrderDefinition.Roles)
{
    /// <inheritdoc/>
    protected override void Bind(DynamicParameters parameters,Assignment data) =>
        parameters.AddDynamicParams(new {data.PersonId,data.RoleId});

    /// <inheritdoc/>
    protected override Assignment Parse(IReadOnlyDictionary<string,object> row) =>
        new((int)row["RoleId"],(int)row["PersonId"]);

    /// <inheritdoc/>
    protected override DocumentSection<Assignment> Create(int id,IEnumerable<DocumentRow<Assignment>> rows) =>
        WorkOrderDefinition.RoleRows(id,rows);
}

/// <summary>Адаптер упорядоченных услуг. Рассчитанная стоимость не передаётся.</summary>
internal sealed class WorkOrderServiceRows() : WorkOrderSqlSection<ServiceLine>(WorkOrderDefinition.Services)
{
    /// <inheritdoc/>
    protected override void Bind(DynamicParameters parameters,ServiceLine data) =>
        parameters.AddDynamicParams(new {data.ServiceId,data.Quantity,data.UnitPrice,data.Discount});

    /// <inheritdoc/>
    protected override ServiceLine Parse(IReadOnlyDictionary<string,object> row) =>
        new((int)row["ServiceId"],(decimal)row["Quantity"],(decimal)row["UnitPrice"],(decimal)row["Discount"]);

    /// <inheritdoc/>
    protected override DocumentSection<ServiceLine> Create(int id,IEnumerable<DocumentRow<ServiceLine>> rows) =>
        WorkOrderDefinition.ServiceRows(id,rows);
}

/// <summary>В рабочем проекте такая фабрика находится в Entities рядом с адаптерами конкретного типа.</summary>
internal static class WorkOrderSqlFactory
{
    internal static IDocumentStore<WorkOrder> Create(DocumentSources sources,DocumentDefinition<WorkOrder> definition) =>
        new SqlDocumentStore<WorkOrder>(sources,definition,[new WorkOrderRoleRows(),new WorkOrderServiceRows()]);
}
