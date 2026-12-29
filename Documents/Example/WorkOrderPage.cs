using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Clayzor.Lib.Web.DBSelect.Documents;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>Единственный вход формы по тестовой регистрации, без работы с физическими колонками.</summary>
public sealed class WorkOrderReader(DocumentRegistry registry,IDocumentActor current,
    IDocumentStore<WorkOrder> documents,RateSource rates)
{
    /// <summary>Последняя открытая модель доступна испытанию, привязана к области DI.</summary>
    internal WorkOrderPage? Current { get; private set; }
    internal Func<CancellationToken,Task>? BeforeOpen;

    /// <summary>Создаёт контекст через общие описание, чтение состояния и сессию.</summary>
    public async Task<WorkOrderPage> OpenAsync(DocumentEntry entry,CancellationToken ct)
    {
        if(BeforeOpen!=null) await BeforeOpen(ct);
        var user=await current.CurrentAsync(ct);
        var source=await documents.ReadAsync(entry.Id,ct);
        var session=new DocumentSession<WorkOrder>(registry.Get<WorkOrder>(WorkOrderDefinition.Code),documents,
            source,entry.Id,user.Id,entry.Print);
        var page=new WorkOrderPage(session,current,documents,rates);
        if (entry.BasisId.HasValue)
        {
            if (entry.BasisField!=WorkOrderDefinition.Basis) throw new DocumentRuleException("Чужое основание.");
            await page.SelectBasisAsync(entry.BasisId.Value,ct);
        }
        else await page.ProjectAsync(ct);
        return Current=page;
    }
}

/// <summary>Специфические вычисления и команды используют одну общую сессию.</summary>
public sealed class WorkOrderPage(DocumentSession<WorkOrder> session,IDocumentActor actor,
    IDocumentStore<WorkOrder> documents,RateSource rates) : DocumentPage<WorkOrder>(session,actor,documents)
{
    /// <summary>Ролевой состав.</summary>
    internal DocumentSection<Assignment> Assignments => Session.Input.Sections.Get<Assignment>(WorkOrderDefinition.Roles);
    /// <summary>Услуги в порядке хранения.</summary>
    internal DocumentSection<ServiceLine> Lines => Session.Input.Sections.Get<ServiceLine>(WorkOrderDefinition.Services);
    /// <summary>Сумма на форме и в проверке перед записью вычисляется одинаково.</summary>
    internal decimal Total => WorkOrderDefinition.Total(Session.Input);
    /// <summary>Эти вычисляемые строки не входят в позиции.</summary>
    internal BasisProjection<RateLine> Projection { get; }=new();

    internal void Update<TRow>(DocumentSection<TRow> values) where TRow:notnull =>
        Session.Change(Session.Input with { Sections=Session.Input.Sections.With(values) });

    internal void SetBody(WorkOrder value) => Session.Change(Session.Input with { Body=value });

    /// <inheritdoc/>
    protected override Task OnInputRestoredAsync(CancellationToken ct) => ProjectAsync(ct);

    internal Task ProjectAsync(CancellationToken ct) => Projection.LoadAsync(
        Session.Input.Links.Items.SingleOrDefault(x=>x.FieldId==WorkOrderDefinition.Basis)?.BasisId,rates.ReadAsync,ct);

    internal Task SelectBasisAsync(int key,CancellationToken ct)
    {
        var links=Session.Input.Links.Set(WorkOrderDefinition.Basis,new BasisChoice(key,900));
        Session.Change(Session.Input with { Links=links });
        return ProjectAsync(ct);
    }
}
