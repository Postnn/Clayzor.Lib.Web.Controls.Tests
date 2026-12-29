using Bunit;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using static Clayzor.Lib.Web.Controls.Tests.Documents.Example.WorkOrderContractTests;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>Верификация схемы, неизменности ключей и правил для пар сотрудников.</summary>
public sealed class WorkOrderPolicyTests
{
    /// <summary>Несовпадение схемы и неподходящий тип строк прекращают чтение до показа.</summary>
    [Fact]
    public async Task RejectIncompleteContractAndStaleMetadata()
    {
        await using var b=Host(out var store);
        var source=await store.ReadAsync(31,default);
        var good=WorkOrderDefinition.Create();
        var wrong=new DocumentDefinition<WorkOrder>(good.Map) { Sections=good.Sections };
        Assert.Throws<DocumentRuleException>(()=>wrong.Bind(source));
        var duplicate=new DocumentDefinition<WorkOrder>(good.Map){Sections=good.Sections,Bases=[..good.Bases,..good.Bases]};
        Assert.Throws<DocumentRuleException>(()=>duplicate.Bind(source));
        var foreign=new DocumentDefinition<WorkOrder>(good.Map){Sections=good.Sections,Bases=[new(7,[900],false)]};
        Assert.Throws<DocumentRuleException>(()=>foreign.Bind(source));
        var mismatch=new DocumentDefinition<WorkOrder>(good.Map){Sections=good.Sections,Bases=[new(6,[900],true)]};
        Assert.Throws<DocumentRuleException>(()=>mismatch.Bind(source));
        var wrongRows=new DocumentSections(new DocumentSection<ServiceLine>("assignments",31,SectionState.Complete,[]),
            source.Content.Sections.Get<ServiceLine>("services"));
        Assert.Throws<DocumentRuleException>(()=>good.Bind(source with {Content=source.Content with {Sections=wrongRows}}));
        var page=await b.Services.GetRequiredService<WorkOrderReader>().OpenAsync(new(31,false),default);
        page.SetBody(page.Session.Input.Body with { Project="После смены" });
        store.Mutate(31,x=>x with {Type=x.Type with {Fields=[..x.Type.Fields.Select(f=>f.Id==4?f with { Required=true }:f)]}});
        var result=await page.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.Equal(DocumentOutcome.Conflict,result.Outcome);
        Assert.Equal((0,0),(store.CoreWrites,store.SectionWrites));
    }

    /// <summary>Не принимаем ячейку другой версии, измерения или секции при совпадении числового ключа.</summary>
    [Fact]
    public async Task StaleCellAndLocalReceipt()
    {
        await using var b=Host(out var store);
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        var page=await reader.OpenAsync(new(31,false),default);
        var current=page.Lines.Rows.Single();
        var key=page.Lines.CellKey(current.LocalId,nameof(ServiceLine.Quantity));
        Assert.Throws<DocumentRuleException>(()=>page.Lines.CellKey(current.LocalId,nameof(ServiceLine.UnitPrice)));
        foreach(var wrong in new[]{key.Replace("/31/","/92/"),key.Replace("/services/","/assignments/"),key.Replace("/10/","/11/")})
            Assert.Throws<DocumentConflictException>(()=>page.Session.SetRaw(wrong,"abc"));
        page.Session.SetRaw(key,"abc");
        var draft=page.Draft;
        store.Mutate(31,s=>s with {Content=s.Content with {Sections=new DocumentSections(page.Assignments,
            new DocumentSection<ServiceLine>("services",31,SectionState.Complete,[current with { Version=11 }],
                inputColumns:[nameof(ServiceLine.Quantity)]))}});
        var fresh=await reader.OpenAsync(new(31,false),default);
        await Assert.ThrowsAsync<DocumentConflictException>(()=>fresh.RestoreAsync(draft,default));
        Assert.Empty(fresh.Session.Raw);
        store.Seed(31,new WorkOrder("Север",1000m));
        page=await reader.OpenAsync(new(31,false),default);
        page.Update(page.Lines.Add(new(11,2,100m,0)));
        var local=page.Lines.Rows.Last();
        var pending=page.Lines.CellKey(local.LocalId,nameof(ServiceLine.Quantity));
        page.Session.SetRaw(pending,"abc");
        var copied=await reader.OpenAsync(new(31,false),default);
        await copied.RestoreAsync(page.Draft,default);
        copied.Update(copied.Lines.MoveAfter(local.LocalId,Guid.Empty));
        Assert.Equal("abc",copied.Session.Raw[pending]);
        copied.Update(copied.Lines.Remove(local.LocalId));
        Assert.Empty(copied.Session.Raw);
        Assert.Empty(copied.Lines.Changes);
        page.Session.SetRaw(pending,null);
        store.BeforeWrite=()=>{page.Session.SetRaw(pending,"поздний ввод");return Task.CompletedTask;};
        var result=await page.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.True(result.CoreSaved);
        var saved=page.Lines.Rows.Single(x=>x.Data.ServiceId==11);
        Assert.True(saved.Id>0);
        Assert.DoesNotContain(pending,page.Session.Raw.Keys);
        Assert.Equal("поздний ввод",page.Session.Raw[page.Lines.CellKey(saved.LocalId,nameof(ServiceLine.Quantity))]);
        Assert.Equal(1,store.SectionWrites);
    }

    /// <summary>Удаление или исправление одной неверной позиции не скрывает ошибку в другой ячейке.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheCorrectedCellLosesItsError(bool remove)
    {
        await using var b=Host(out var store);
        var app=b.Render<WorkOrderForm>();
        var first=await app.WaitForElementAsync("[data-document-ready=yes] [data-service='8'] input",TimeSpan.FromSeconds(5));
        await app.Find("#example-services .clay-grid-service-add").ClickAsync(new MouseEventArgs());
        await first.InputAsync("abc");
        await app.Find("[data-service='9'] input").InputAsync("xyz");
        Task Apply()=>app.FindAll("button").Single(x=>x.TextContent.Trim()=="Применить").ClickAsync(new MouseEventArgs());
        await Apply();
        Assert.Equal(2,app.FindAll("[data-service] [role=alert]").Count);
        if(remove) await app.FindAll("button").Single(x=>x.GetAttribute("aria-label")=="Убрать услугу 9").ClickAsync(new MouseEventArgs());
        else await app.Find("[data-service='9'] input").InputAsync("2");
        Assert.Single(app.FindAll("[data-service='8'] [role=alert]"));
        Assert.Empty(app.FindAll("[data-service='9'] [role=alert]"));
        Assert.Equal(0,store.SectionWrites);
        await first.InputAsync("2");
        await Apply();
        Assert.Equal(remove?1:2,store.SectionWrites);
    }

    /// <summary>Политика пары сужает выдачу, переоценивается после выбора и при снятии на границе записи.</summary>
    [Fact]
    public async Task SignaturePolicyIsRecheckedForBothOperations()
    {
        bool maySign=true,mayRevoke=false;
        var definition=WorkOrderDefinition.Create(ctx=>
        {
            if(ctx.Actor!=101 || ctx.DocumentId!=31 || ctx.Content.Body.Project!="Север") return "Нет доступа";
            if(ctx.Operation==DocumentIntent.Revoke)
                return mayRevoke && ctx.Removal?.Fact.Actor==101 && ctx.EmployeeFor==202 &&
                    ctx.History.Signed ? null : "Нельзя снять чужую подпись";
            return ctx.EmployeeFor==202 && maySign ? null : "Сотрудник недоступен";
        });
        var store=new MemoryDocuments<WorkOrder>(definition,WorkOrderDefinition.Metadata,()=>new(2027,2,1),WorkOrderDefinition.Initial);
        store.Seed(31,new WorkOrder("Север",1000m));
        var s=new DocumentSession<WorkOrder>(definition,store,await store.ReadAsync(31,default),31,101);
        var decision=s.Signature(SignatureKind.Ordinary);
        Assert.True(decision.Allowed && decision.Choose);
        Assert.Equal(202,Assert.Single(decision.Candidates).Id);
        Assert.False(s.Signature(SignatureKind.Ordinary,101).Allowed);
        await Assert.ThrowsAsync<DocumentRuleException>(()=>store.ChangeSignatureAsync(
            new(s.Source,SignatureKind.Ordinary,101,null,FinancialEffect.None),default));
        var denied=await s.ExecuteAsync(DocumentIntent.Sign,new Answers {Representative=202,BeforeAnswer=()=>maySign=false});
        Assert.Equal(DocumentOutcome.Refused,denied.Outcome);
        Assert.Equal(0,store.SignWrites);
        maySign=true;
        Assert.True((await s.ExecuteAsync(DocumentIntent.Sign,new Answers {Representative=202})).Succeeded);
        var row=s.Source.Signs.History.Single().Fact;
        Assert.Equal((101,202),(row.Actor,row.EmployeeFor));
        Assert.False(s.Signature(row.Kind,row.EmployeeFor,row.Id).Allowed);
        Assert.False((await s.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:row.Id)).Succeeded);
        mayRevoke=true;
        var removal=new SignatureWrite<WorkOrder>(s.Source,row.Kind,row.EmployeeFor,row.Id,FinancialEffect.None);
        Assert.True(s.Signature(row.Kind,row.EmployeeFor,row.Id).Allowed);
        mayRevoke=false;
        await Assert.ThrowsAsync<DocumentRuleException>(()=>store.ChangeSignatureAsync(removal,default));
        Assert.Equal(1,store.SignWrites);
        mayRevoke=true;
        Assert.True((await s.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:row.Id)).Succeeded);
        Assert.Equal(2,store.SignWrites);
        store.Grant=-1;
        s=new(definition,store,await store.ReadAsync(31,default),31,101);
        Assert.False(s.Signature(SignatureKind.Ordinary).Allowed);
        Assert.False(s.Signature(SignatureKind.Final).Allowed);
    }

    /// <summary>Проверяется предлагаемый перенос заголовка и даты для поддерживающего их документа.</summary>
    [Fact]
    public async Task SimilarWithNameAndChangedSections()
    {
        await using var b=Host(out var store);
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        store.Seed(32,description:"Архив");
        store.DuplicateTarget=32;
        var page=await reader.OpenAsync(new(0,false),default);
        page.SetBody(new("Пример",1000m));
        var s=page.Session;
        s.Change(s.Input with {Header=s.Input.Header with {Name="Новое название",Date=new(2027,2,5)}});
        page.Update(page.Assignments.Add(new(2,42)));
        var q=new Compare();
        Assert.False((await s.ExecuteAsync(DocumentIntent.Apply,q)).Succeeded);
        Assert.False(q.Offered);
        Assert.Equal(0,store.CoreWrites);
        page.Update(page.Assignments.Remove(page.Assignments.Rows.Single().LocalId));
        await page.SelectBasisAsync(17,default);
        Assert.False((await s.ExecuteAsync(DocumentIntent.Apply,q)).Succeeded);
        Assert.False(q.Offered);
        s.Change(s.Input with {Links=s.Input.Links.Set(6)});
        var result=await s.ExecuteAsync(DocumentIntent.Apply,q);
        Assert.True(q.Offered);
        Assert.True(result.Succeeded,result.Message);
        Assert.Equal(32,s.Source.Id);
        Assert.Equal(new[]{"Описание документа в архиве","Название документа","Дата документа"},q.Fields);
        Assert.Equal("Новое название",s.Source.Content.Header.Name);
        Assert.Equal(new DateOnly(2027,2,5),s.Source.Content.Header.Date);
        Assert.Equal("Архив",s.Source.Content.Header.Description);
    }

    private sealed class Compare : IDocumentQuestions
    {
        internal readonly List<string> Fields=[];
        internal bool Offered;
        /// <inheritdoc/>
        public Task<bool> ConfirmAsync(string title,string text,CancellationToken ct)=>Task.FromResult(true);
        /// <inheritdoc/>
        public Task<int?> ChooseRepresentativeAsync(System.Collections.Immutable.ImmutableArray<SigningPerson> values,CancellationToken ct)=>
            Task.FromResult<int?>(101);
        /// <inheritdoc/>
        public Task<int?> ChooseSimilarAsync(System.Collections.Immutable.ImmutableArray<SimilarCard> candidates,CancellationToken ct)
        {
            Offered=candidates.Single().CanAttach;
            return Task.FromResult<int?>(Offered?32:null);
        }

        /// <inheritdoc/>
        public Task<bool?> ChooseValueAsync(int id,string field,string entered,string archived,bool mayTransfer,CancellationToken ct)
        {
            Fields.Add(field);
            return Task.FromResult<bool?>(field!="Описание документа в архиве");
        }
    }

}
