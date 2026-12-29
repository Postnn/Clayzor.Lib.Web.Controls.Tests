using Clayzor.Lib.Entities.Documents;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>Изолированное подключение примера к тестовому хосту. Свой архив на одно соединение с браузером.</summary>
public sealed class WorkOrderWebStand : IDisposable
{
    private readonly WorkOrderTransport _wire=new();
    private TaskCompletionSource? _pending;
    private Func<Task>? _started;

    /// <summary>Останавливает только следующее открытие модели, чтобы в это время можно было ввести значение.</summary>
    public void Pause(Func<Task> started) => _started=started;

    /// <summary>Завершает задержанное чтение.</summary>
    public void Resume() => _pending?.TrySetResult();

    private async Task BeforeOpen(CancellationToken ct)
    {
        if(_started is not {} started) return;
        _started=null;
        _pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        await started();
        await _pending.Task.WaitAsync(TimeSpan.FromSeconds(15),ct);
    }

    /// <summary>Сохранённая заявка для проверки двух секций с одинаковым PK и двух ячеек услуг.</summary>
    public WorkOrderWebStand()
    {
        var archive=_wire.Committed;
        archive.Id=31;
        archive.Generation=1;
        archive.Header=new(new(2027,2,1),"","А-31","Тест секций",NumberChoice.Text);
        archive.Body=_wire.Definition.Map.Resolve(WorkOrderDefinition.Metadata.Fields).Write(
            new("Север",1000m,true),DocumentValues.Empty);
        archive.Rows[("assignments",7)]=new(31,7,10,0,new() { ["RoleId"]=2,["PersonId"]=42 });
        archive.Rows[("services",7)]=Service(7,8,1m,100.05m);
        archive.Rows[("services",8)]=Service(8,9,2m,25m);

        static WorkOrderTransport.Stored Service(int id,int kind,decimal quantity,decimal price) =>
            new(31,id,10,id-7,new() { ["ServiceId"]=kind,["Quantity"]=quantity,["UnitPrice"]=price,["Discount"]=0m });
    }

    /// <summary>Фактические команды транспорта, версии и число подтверждений, без сведений реального архива.</summary>
    public string Report => string.Join(",",_wire.Writes)+"|"+_wire.Commits+"|"+
        string.Join(",",_wire.Committed.Rows.OrderBy(x=>x.Key).Select(x=>$"{x.Key.Item1}/{x.Value.Id}/{x.Value.Version}"));

    /// <summary>Имитация потери ответа после принятой транзакции.</summary>
    public void LoseCommit() => _wire.Fault="commit";

    /// <summary>Отдельные зависимости синтетического типа не меняют зарегистрированные сервисы заявления.</summary>
    public static void Register(IServiceCollection services)
    {
        services.AddScoped<WorkOrderWebStand>();
        services.AddScoped(sp=>
        {
            var stand=sp.GetRequiredService<WorkOrderWebStand>();
            var wire=stand._wire;
            return new WorkOrderReader(new DocumentRegistry().Add(wire.Definition),new WorkOrderDefinition.ExampleEmployee(),
                wire.Store,new RateSource()) { BeforeOpen=stand.BeforeOpen };
        });
    }

    /// <inheritdoc/>
    public void Dispose() => _wire.Dispose();
}
