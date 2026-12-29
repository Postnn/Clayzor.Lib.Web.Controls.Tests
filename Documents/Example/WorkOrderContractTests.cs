using Bunit;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>R2. Проверки владельца правил и непринятого ввода у фактического второго типа.</summary>
public sealed class WorkOrderContractTests
{
    internal static BunitContext Host(out MemoryDocuments<WorkOrder> store)
    {
        var ctx=DocumentTestHost.Create("/test/works?id=31",WorkOrderDefinition.Register);
        store=ctx.Services.GetRequiredService<MemoryDocuments<WorkOrder>>();
        store.Seed(31,new WorkOrder("Север",1000m));
        return ctx;
    }

    /// <summary>ЭФ-04. Одно изменение обязательности запрещает обычную запись пустого состава.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public async Task RequiredAtOrdinarySave(int field)
    {
        var def=WorkOrderDefinition.Create();
        var type=WorkOrderDefinition.Metadata;
        type=type with { Fields=[..type.Fields.Select(x=>x.Id==field?x with { Required=true }:x)] };
        var store=new MemoryDocuments<WorkOrder>(def,type,()=>new(2027,2,1),WorkOrderDefinition.Initial);
        var s=new DocumentSession<WorkOrder>(def,store,await store.ReadAsync(0,default),0,101);
        s.Change(s.Input with { Body=new("Север",100m) });
        var result=await s.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.False(result.Succeeded);
        Assert.Equal(0,store.CoreWrites);
        Assert.Contains(s.Issues,x=>x.Blocks);
        if(field==4) s.Change(s.Input with { Sections=s.Input.Sections.With(
            s.Input.Sections.Get<Assignment>(WorkOrderDefinition.Roles).Add(new(2,42))) });
        else s.Change(s.Input with { Links=s.Input.Links.Set(6,new BasisChoice(17,900)) });
        Assert.True((await s.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal(1,store.CoreWrites);
    }

    /// <summary>ЭФ-05. Смена объекта не снимает контроль уникальности, лица и перечня доступных колонок.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task RejectUntrustedSection(int route)
    {
        await using var b=Host(out var store);
        var page=await b.Services.GetRequiredService<WorkOrderReader>().OpenAsync(new(31,false),default);
        var list=page.Assignments;
        var replacement=new DocumentSection<Assignment>(list.Key,31,SectionState.Complete,list.Rows);
        var forged=replacement.Add(new(2,route==1?99:42));
        try
        {
            if(route==0) page.Update(forged);
            if(route==1) page.Session.Change(page.Session.Input with { Sections=new DocumentSections(forged,page.Lines) });
            if(route==2) page.Update(page.Lines.Update(page.Lines.Rows[0].LocalId,page.Lines.Rows[0].Data with { UnitPrice=1m }));
            if(route==3)
            {
                var swapped=new DocumentSection<ServiceLine>(page.Lines.Key,31,SectionState.Complete,page.Lines.Rows,
                    same:(_,_)=>true,ordered:false);
                page.Session.Change(page.Session.Input with { Sections=new DocumentSections(list,swapped.Add(new(11,1,1,0))) });
            }
            Assert.False((await page.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        }
        catch(DocumentRuleException) { }
        Assert.Equal((0,0),(store.SectionWrites,store.CoreWrites));
    }

    /// <summary>ЭФ-06. После перечитывания новый GUID строки не теряет единственную ошибку и текст.</summary>
    [Fact]
    public async Task UnacceptedQuantityOnNewObjects()
    {
        await using var b=Host(out var store);
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        var app=b.Render<WorkOrderForm>();
        var previous=await app.WaitForElementAsync("[data-document-ready=yes] [data-service='8'] input",TimeSpan.FromSeconds(5));
        await previous.InputAsync("abc");
        var old=reader.Current!;
        Assert.Empty(old.Lines.Changes);
        Assert.True(old.Session.Modified);
        var scope=new ClayDocumentDraftOwner();
        old.AttachDraft(scope,_=>Task.CompletedTask);
        var draft=old.Draft;
        app.Dispose();
        store.Mutate(31,s=>s with {Content=s.Content with {Sections=WorkOrderDefinition.Initial(31)}});
        var restored=b.Render<ClayDocumentEditor<WorkOrderPage>>(p=>p
            .Add(x=>x.Options,new ClayDocumentEditorOptions { FormKey="test.works" })
            .Add(x=>x.LoadAsync,async (entry,ct)=>
            {
                var next=await reader.OpenAsync(entry,ct);
                if(store.SectionWrites==0)
                {
                    next.AttachDraft(scope,_=>Task.CompletedTask);
                    await next.RestoreAsync(draft,ct);
                }
                return next;
            })
            .Add(x=>x.Body,_=>builder=>{})
            .Add(x=>x.Sections,model=>builder=>
            {
                builder.OpenComponent<WorkSections>(0);
                builder.AddAttribute(1,"Page",model);
                builder.CloseComponent();
            }));
        var field=await restored.WaitForElementAsync("[data-document-ready=yes] [data-service='8'] input",TimeSpan.FromSeconds(5));
        Assert.NotEqual(old.Lines.Rows[0].LocalId,reader.Current!.Lines.Rows[0].LocalId);
        Assert.Equal("abc",field.GetAttribute("value"));
        Assert.Contains("Завершите ввод",restored.Find("[data-service='8']").TextContent);
        await field.InputAsync("3");
        Assert.Empty(reader.Current.Session.Raw);
        await restored.FindAll("button").Single(x=>x.TextContent.Trim()=="Применить").ClickAsync(new MouseEventArgs());
        Assert.Equal((0,1),(store.CoreWrites,store.SectionWrites));
        Assert.Equal(3m,(await store.ReadAsync(31,default)).Content.Sections.Get<ServiceLine>("services").Rows.Single().Data.Quantity);
    }

    /// <summary>ЭФ-10. Отсутствие ролей не допускает предложение завершения, обычная подпись доступна.</summary>
    [Fact]
    public async Task OfferHonoursType()
    {
        await using var b=Host(out _);
        var page=await b.Services.GetRequiredService<WorkOrderReader>().OpenAsync(new(31,false),default);
        Assert.True(page.View.Signs.CanFinish);
        page.Update(page.Assignments.Remove(page.Assignments.Rows[0].LocalId));
        Assert.False(page.View.Signs.CanFinish);
        Assert.True(page.View.Signs.CanSign);
    }
}
