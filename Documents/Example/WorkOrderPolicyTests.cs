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

    /// <summary>Начальное основание из URL уже меняет чистую модель. Это не отменяет запрет неизвестного создания.</summary>
    [Fact]
    public async Task PendingCreateWithInitialBasis()
    {
        await using var b=Host(out var store);
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        var scope=new ClayDocumentDraftOwner();
        var address=new DocumentEntry(0,false,17,6);
        var source=await reader.OpenAsync(address,default);
        source.SetBody(new("Проверить заявку",1000m));
        source.AttachDraft(scope,_=>Task.CompletedTask);
        store.Uncertain=true;
        var result=await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        var next=await reader.OpenAsync(address,default);
        Assert.True(next.Session.Modified);
        next.AttachDraft(scope,_=>Task.CompletedTask);
        await next.RestoreAsync(source.Draft,default);
        Assert.True(next.Session.Unknown);
        Assert.Contains(next.UnconfirmedInput,x=>x.Contains("Проверить заявку"));
        Assert.Equal(17,Assert.Single(next.Projection.Rows).Basis);
        Assert.False((await next.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal((1,1,0),(store.CoreWrites,store.NumberCalls,store.SignWrites));
    }

    /// <summary>R2-01. Меняется только состав оснований. Сверка не заменяет свежие связи старой проекцией.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangedBasisUnderSameAudit(bool uncertain)
    {
        await using var b=Host(out var store);
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        var rates=b.Services.GetRequiredService<RateSource>();
        var scope=new ClayDocumentDraftOwner();
        var page=await reader.OpenAsync(new(31,false),default);
        page.AttachDraft(scope,_=>Task.CompletedTask);
        await page.SelectBasisAsync(17,default);
        if (uncertain)
        {
            store.Uncertain=true;
            Assert.Equal(DocumentOutcome.Unknown,(await page.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
            store.Uncertain=false;
        }
        var input=page.Draft;
        store.Mutate(31,s=>s with {Content=s.Content with {Links=new DocumentLinks(31,
            [new(21,6,18,900,31,1,1,default,101)],WorkOrderDefinition.Create().Bases)}});
        for (var i=0;i<2;i++)
        {
            var next=await reader.OpenAsync(new(31,false),default);
            Assert.Equal(page.Session.Source.Audit,next.Session.Source.Audit);
            next.AttachDraft(scope,_=>Task.CompletedTask);
            var count=rates.Reads;
            if (uncertain)
            {
                await next.RestoreAsync(input,default);
                Assert.True(next.View is { Unknown:true,Blocked:true });
                Assert.Contains(next.UnconfirmedInput,x=>x.Contains("№6") && x.Contains("17"));
                Assert.False((await next.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
                input=next.Draft;
            }
            else await Assert.ThrowsAsync<DocumentConflictException>(()=>next.RestoreAsync(input,default));
            Assert.Equal(count,rates.Reads);
            Assert.Equal(18,Assert.Single(next.Session.Input.Links.Items).BasisId);
            Assert.Equal(18,Assert.Single(next.Projection.Rows).Basis);
            Assert.Equal((0,0,0),(store.CoreWrites,store.SectionWrites,store.SignWrites));
        }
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
        var scope=new ClayDocumentDraftOwner();
        page.AttachDraft(scope,_=>Task.CompletedTask);
        var draft=page.Draft;
        store.Mutate(31,s=>s with {Content=s.Content with {Sections=new DocumentSections(page.Assignments,
            new DocumentSection<ServiceLine>("services",31,SectionState.Complete,[current with { Version=11 }],
                inputColumns:[nameof(ServiceLine.Quantity)]))}});
        var fresh=await reader.OpenAsync(new(31,false),default);
        fresh.AttachDraft(scope,_=>Task.CompletedTask);
        await Assert.ThrowsAsync<DocumentConflictException>(()=>fresh.RestoreAsync(draft,default));
        Assert.Empty(fresh.Session.Raw);
        store.Seed(31,new WorkOrder("Север",1000m));
        page=await reader.OpenAsync(new(31,false),default);
        page.Update(page.Lines.Add(new(11,2,100m,0)));
        var local=page.Lines.Rows.Last();
        var pending=page.Lines.CellKey(local.LocalId,nameof(ServiceLine.Quantity));
        page.Session.SetRaw(pending,"abc");
        var copied=await reader.OpenAsync(new(31,false),default);
        scope=new();
        page.AttachDraft(scope,_=>Task.CompletedTask);
        copied.AttachDraft(scope,_=>Task.CompletedTask);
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

    /// <summary>До первого сохранения обе подсказки типа видны независимо от доступных ссылок.</summary>
    [Fact]
    public async Task DeniedNewFormShowsBothReasons()
    {
        var core=WorkOrderDefinition.Create();
        var definition=new DocumentDefinition<WorkOrder>(core.Map)
        {
            Sections=core.Sections,Bases=core.Bases,
            RestrictSign=(_,kind)=>kind==SignatureKind.Final ? "Нет итогового расчёта." : "Не указан ответственный."
        };
        var store=new MemoryDocuments<WorkOrder>(definition,WorkOrderDefinition.Metadata,()=>new(2027,2,1),WorkOrderDefinition.Initial);
        var page=new WorkOrderPage(new(definition,store,await store.ReadAsync(0,default),0,101),
            new WorkOrderDefinition.ExampleEmployee(),store,new RateSource());
        await using var b=DocumentTestHost.Create("/test/works?id=0",_=>{});
        var ui=b.Render<ClayDocumentSignatures>(p=>p.Add(x=>x.Panel,page.View.Signs));
        Assert.Contains("Не указан ответственный",ui.Markup);
        Assert.Contains("Нет итогового расчёта",ui.Markup);
        Assert.Contains("Не указан ответственный",ui.Find("[data-denial=Sign]").TextContent);
        Assert.Contains("Нет итогового расчёта",ui.Find("[data-denial=Finish]").TextContent);
        Assert.Empty(ui.FindAll("a[data-document-command]"));
    }

    /// <summary>R2-05. Сигнал процедуры для одной команды не скрывает причины запрета другой.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DenialPerSignatureCommand(short output)
    {
        bool allow=false;
        var definition=WorkOrderDefinition.Create(ctx=>allow ? null :
            ctx.Kind==SignatureKind.Final ? "Нужно согласование руководителя." : "Все пары недоступны.");
        var store=new MemoryDocuments<WorkOrder>(definition,WorkOrderDefinition.Metadata,()=>new(2027,2,1),WorkOrderDefinition.Initial)
            {Grant=output};
        var source=store.Seed(31,new WorkOrder("Север",1000m));
        var page=new WorkOrderPage(new(definition,store,source,31,101),new WorkOrderDefinition.ExampleEmployee(),store,new RateSource());
        await using var b=DocumentTestHost.Create("/test/works?id=31",_=>{});
        var ui=b.Render<ClayDocumentSignatures>(p=>p.Add(x=>x.Panel,page.View.Signs));
        Assert.Contains("Все пары недоступны",ui.Markup);
        Assert.Contains("Все пары недоступны",ui.Find("[data-denial=Sign]").TextContent);
        Assert.Contains(output==1 ? "Нужно согласование" : "Нет допуска",ui.Find("[data-denial=Finish]").TextContent);
        Assert.Empty(ui.FindAll("a[data-document-command]"));
        Assert.False((await page.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal(0,store.SignWrites);
        var print=b.Render<ClayDocumentSignatures>(p=>p.Add(x=>x.Panel,page.View.Signs).Add(x=>x.Print,true));
        Assert.Empty(print.FindAll("a, [data-denial]"));
        Assert.DoesNotContain("Все пары",print.Markup);
        allow=true;
        var allowed=b.Render<ClayDocumentSignatures>(p=>p.Add(x=>x.Panel,page.View.Signs));
        Assert.Single(allowed.FindAll("a[data-document-command=Sign]"));
        Assert.Empty(allowed.FindAll("[data-denial=Sign]"));
        Assert.Equal(output==1,allowed.FindAll("a[data-document-command=Finish]").Any());
    }

    /// <summary>В истории причина принадлежит конкретному событию. Повторно проверяем решение при отправке.</summary>
    [Fact]
    public async Task DenialBelongsToEvent()
    {
        int? protect=null;
        var definition=WorkOrderDefinition.Create(ctx=>ctx.Removal is {} row && row.Fact.Id==protect ?
            "Подпись исполнителя обязательна." : null);
        var store=new MemoryDocuments<WorkOrder>(definition,WorkOrderDefinition.Metadata,()=>new(2027,2,1),WorkOrderDefinition.Initial);
        var source=store.Seed(31,new WorkOrder("Север",1000m));
        var session=new DocumentSession<WorkOrder>(definition,store,source,31,101);
        var page=new WorkOrderPage(session,new WorkOrderDefinition.ExampleEmployee(),store,new RateSource());
        Assert.True((await session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.True((await session.ExecuteAsync(DocumentIntent.Sign,new Answers {Representative=202})).Succeeded);
        var first=session.Source.Signs.History[0].Fact.Id;
        var last=session.Source.Signs.History[1].Fact.Id;
        protect=last;
        await using var b=DocumentTestHost.Create("/test/works?id=31",_=>{});
        var ui=b.Render<ClayDocumentSignatures>(p=>p.Add(x=>x.Panel,page.View.Signs));
        Assert.Single(ui.FindAll($"[data-event='{first}'] a[data-document-command=Revoke]"));
        Assert.Empty(ui.FindAll($"[data-event='{first}'] [data-denial]"));
        Assert.Contains("Подпись исполнителя обязательна",ui.Find($"[data-event='{last}']").TextContent);
        Assert.Contains("Подпись исполнителя обязательна",ui.Find($"[data-event='{last}'] [data-denial=Revoke]").TextContent);
        Assert.Empty(ui.FindAll($"[data-event='{last}'] a[data-document-command=Revoke]"));
        Assert.False((await session.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:last)).Succeeded);
        Assert.Equal(2,store.SignWrites);
        var print=b.Render<ClayDocumentSignatures>(p=>p.Add(x=>x.Panel,page.View.Signs).Add(x=>x.Print,true));
        Assert.Equal(2,print.FindAll("[data-event]").Count);
        Assert.Empty(print.FindAll("a, [data-denial]"));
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

    /// <summary>R2-03. Явное решение о номере предшествует единственной записи в архивную карточку.</summary>
    [Theory]
    [InlineData(NumberMode.Manual,NumberChoice.Text,"А-1",true)]
    [InlineData(NumberMode.Manual,NumberChoice.Text,"А-1",false)]
    [InlineData(NumberMode.Manual,NumberChoice.Text,"Т-32",true)]
    [InlineData(NumberMode.Optional,NumberChoice.Without,"",true)]
    [InlineData(NumberMode.Automatic,NumberChoice.Generate,"",true)]
    public async Task NumberWhenJoining(NumberMode mode,NumberChoice choice,string entered,bool accept)
    {
        var definition=WorkOrderDefinition.Create();
        var type=WorkOrderDefinition.Metadata with { NumberMode=mode,AllowNoNumber=mode==NumberMode.Optional };
        var store=new MemoryDocuments<WorkOrder>(definition,type,()=>new(2027,2,1),WorkOrderDefinition.Initial);
        store.Seed(32);
        store.DuplicateTarget=32;
        var session=new DocumentSession<WorkOrder>(definition,store,await store.ReadAsync(0,default),0,101);
        var input=session.Input with {Body=new("Проект",1000m),Header=session.Input.Header with {Number=entered,Choice=choice}};
        session.Change(input);
        var q=new Compare { Attach=accept,BeforeAttach=()=>Assert.Equal((0,0),(store.NumberCalls,store.CoreWrites)) };
        var result=await session.ExecuteAsync(DocumentIntent.Apply,q);
        Assert.True(q.Offered);
        Assert.Contains("Карточка №32",q.Summary);
        Assert.Contains("Номер после присоединения — «Т-32»",q.Summary);
        if(entered=="А-1") Assert.Contains("Введённый номер «А-1» не переносится",q.Summary);
        if(entered=="Т-32") Assert.DoesNotContain("не переносится",q.Summary);
        if(choice==NumberChoice.Generate) Assert.Contains("Новый номер не запрашивается",q.Summary);
        if(choice==NumberChoice.Without) Assert.Contains("без номера",q.Summary);
        Assert.Equal(accept?DocumentOutcome.Accepted:DocumentOutcome.Cancelled,result.Outcome);
        Assert.Equal((0,accept?1:0,0),(store.NumberCalls,store.CoreWrites,store.SectionWrites));
        Assert.Equal("Т-32",(await store.ReadAsync(32,default)).Content.Header.Number);
        if(accept)
        {
            Assert.Equal(32,session.Source.Id);
            Assert.Equal(("Т-32",NumberChoice.Text),(session.Input.Header.Number,session.Input.Header.Choice));
        }
        else
        {
            Assert.Equal(0,session.Source.Id);
            Assert.Same(input,session.Input);
            Assert.True(session.Modified);
        }
    }

    private static DocumentLink[] Historical(int count) =>
        [..Enumerable.Range(0,count).Select(i=>new DocumentLink(i+1,6,17+i,900,31,1,1,default,101))];

    /// <summary>R2-04. Два основания одиночного поля обнаружены до расчёта и до появления команд.</summary>
    [Fact]
    public async Task AmbiguousHistoryBeforeProjection()
    {
        await using var b=Host(out var store);
        var rows=Historical(2);
        var links=new DocumentLinks(31,rows,WorkOrderDefinition.Create().Bases);
        store.Seed(31,new WorkOrder("История",1000m),links:links);
        var form=b.Render<WorkOrderForm>();
        form.WaitForAssertion(()=>Assert.Contains("поле основания №6",form.Markup,StringComparison.OrdinalIgnoreCase));
        Assert.Contains("несколько оснований",form.Markup,StringComparison.OrdinalIgnoreCase);
        Assert.Empty(form.FindAll("[data-document-ready=yes], [data-service], .clay-document-signatures"));
        Assert.Equal(0,b.Services.GetRequiredService<RateSource>().Reads);
        Assert.Null(b.Services.GetRequiredService<WorkOrderReader>().Current);
        Assert.Throws<FormatException>(()=>links.Set(6,new BasisChoice(17,900)));
        Assert.Equal(rows,(await store.ReadAsync(31,default)).Content.Links.Items);
        Assert.Equal((0,0,0),(store.CoreWrites,store.SectionWrites,store.SignWrites));
    }

    /// <summary>Пустое необязательное и заполненное одиночное поле, а также историческое множественное поле допустимы.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ValidBasisHistory(int count)
    {
        await using var b=Host(out var store);
        var definition=WorkOrderDefinition.Create();
        var links=new DocumentLinks(31,Historical(count),definition.Bases);
        store.Seed(31,new WorkOrder("История",1000m),links:links);
        var page=await b.Services.GetRequiredService<WorkOrderReader>().OpenAsync(new(31,false),default);
        Assert.Equal(count,page.Projection.Rows.Length);
        Assert.Equal(count,b.Services.GetRequiredService<RateSource>().Reads);
        var multiple=WorkOrderDefinition.Create(multiple:true);
        var many=new DocumentLinks(31,Historical(2),multiple.Bases);
        var source=page.Session.Source;
        var snapshot=source with
        {
            Type=source.Type with {Fields=[..source.Type.Fields.Select(x=>x.Id==6 ? x with {Multiple=true} : x)]},
            Content=source.Content with {Links=many}
        };
        var session=new DocumentSession<WorkOrder>(multiple,store,snapshot,31,101);
        Assert.Equal(Historical(2),session.Input.Links.Items);
        Assert.Empty(session.Input.Links.Validate());
        Assert.False(session.Modified);
        Assert.Equal((0,0),(store.CoreWrites,store.SectionWrites));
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
        internal string? Summary;
        internal bool Attach=true;
        internal Action? BeforeAttach;
        /// <inheritdoc/>
        public Task<bool> ConfirmAsync(string title,string text,CancellationToken ct)
        {
            if (title!="Добавить электронную форму?") return Task.FromResult(true);
            Summary=text;
            BeforeAttach?.Invoke();
            return Task.FromResult(Attach);
        }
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
