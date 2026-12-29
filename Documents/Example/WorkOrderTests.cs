using AngleSharp.Dom;
using Bunit;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>Эксперимент DV18 только в тестовой сборке. Команды проходят через настоящие кнопки и контролы.</summary>
public sealed class WorkOrderTests
{
    private static BunitContext Host(out MemoryDocuments<WorkOrder> store)
    {
        var ctx=DocumentTestHost.Create("/test/works?id=31",WorkOrderDefinition.Register);
        store=ctx.Services.GetRequiredService<MemoryDocuments<WorkOrder>>();
        store.Seed(31,new WorkOrder("Север",1000m,null));
        store.Seed(92,new WorkOrder("Чужая карточка",500m,true));
        return ctx;
    }

    private static IElement Button<T>(IRenderedComponent<T> page,string text) where T:Microsoft.AspNetCore.Components.IComponent =>
        text switch
        {
            "Подписать"=>page.Find("a[data-document-command=Sign]"),
            "Завершить"=>page.Find("a[data-document-command=Finish]"),
            _=>page.FindAll("button").Single(button=>button.TextContent.Trim()==text || button.GetAttribute("aria-label")==text)
        };

    private static Task Click<T>(IRenderedComponent<T> page,string text) where T:Microsoft.AspNetCore.Components.IComponent => Button(page,text).ClickAsync(new MouseEventArgs());

    private static async Task RoleAsync(IRenderedComponent<MudDialogProvider> dialogs,IRenderedComponent<WorkOrderForm> page,
        bool add,string role,string person,bool cancel=false)
    {
        var pending=add ? page.Find("#example-roles .clay-grid-service-add").ClickAsync(new MouseEventArgs()) :
            Click(page,"Изменить роль");
        await dialogs.WaitForElement("[data-clay-field=role] input").InputAsync(role);
        await dialogs.Find("[data-clay-field=person] input").InputAsync(person);
        await Click(dialogs,cancel?"Отмена":"OK");
        await pending;
    }

    /// <summary>Состав, идентичность, ошибка второй секции и сохранение после исправления. Объект 92 не участвует.</summary>
    [Fact]
    public async Task EditAndRollback()
    {
        await using var b=Host(out var store);
        var dialogs=b.Render<MudDialogProvider>();
        var app=b.Render<WorkOrderForm>();
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        await app.WaitForElementAsync("[data-document-ready=yes] #example-print",TimeSpan.FromSeconds(5));
        Assert.Equal(3,app.FindAll(".clay-document-section").Count);
        var page=reader.Current!;
        Assert.Single(app.FindComponents<ClayDocumentEditorToolbar>());
        Assert.Single(app.FindComponents<ClayDocumentSignatures>());
        Assert.Single(app.FindAll("h1"));
        Assert.Equal("Заявка на работы №Т-31 от 01.02.2027",app.Find("h1").TextContent.Trim());
        Assert.DoesNotContain("Удалить",app.Find(".clay-form-toolbar").TextContent);
        Assert.True(Button(app,"Применить").HasAttribute("disabled"));
        Assert.Equal(7,Assert.Single(page.Assignments.Rows).Id);
        Assert.Equal(7,Assert.Single(page.Lines.Rows).Id);
        var foreign=await store.ReadAsync(92,default);
        Assert.Equal(31,Assert.Single(foreign.Content.Sections.Get<ServiceLine>("services").Rows).Id);
        await app.Find("[data-clay-field=project] input").InputAsync("");
        await Click(app,"Применить");
        Assert.Contains("Укажите проект.",app.Find("[data-clay-field=project]").TextContent);
        Assert.Equal(0,store.CoreWrites);
        await app.Find("[data-clay-field=project] input").InputAsync("Проект 2");
        await RoleAsync(dialogs,app,false,"3","51",true);
        Assert.Equal(new Assignment(2,42),page.Assignments.Rows[0].Data);
        await RoleAsync(dialogs,app,false,"3","51");
        Assert.Contains("Эксперт",app.Find("#example-roles").TextContent);
        Assert.Equal(7,page.Assignments.Rows[0].Id);
        await app.Find("[data-service='8'] input").InputAsync("текст");
        await Click(app,"Применить");
        Assert.Contains("Завершите ввод",app.Find("[data-service='8']").TextContent);
        Assert.Equal(0,store.SectionWrites);
        await app.Find("[data-service='8'] input").InputAsync("2");
        Assert.Equal("180.09",app.Find("#example-total").TextContent);
        await app.Find("#example-services .clay-grid-service-add").ClickAsync(new MouseEventArgs());
        await Click(app,"В начало 9");
        Assert.Equal(new[]{9,8},page.Lines.Rows.Select(x=>x.Data.ServiceId));
        Assert.Equal("205.09",app.Find("#example-total").TextContent);
        await Click(app,"Снять роль");
        Assert.Empty(page.Assignments.Rows);
        var local=page.Lines.Rows[0].LocalId;
        store.FailSection="services";
        await Click(app,"Применить");
        Assert.Contains("Отказ второй секции",app.Markup);
        Assert.Equal(0,store.CoreWrites);
        Assert.Equal(0,store.SectionWrites);
        Assert.Null(page.Lines.Rows[0].Id);
        Assert.True(page.Session.Modified);
        var unchanged=await store.ReadAsync(31,default);
        Assert.Equal("Север",unchanged.Content.Body.Project);
        Assert.Equal(42,Assert.Single(unchanged.Content.Sections.Get<Assignment>("assignments").Rows).Data.PersonId);
        Assert.Equal(1,Assert.Single(unchanged.Content.Sections.Get<ServiceLine>("services").Rows).Data.Quantity);
        store.FailSection=null;
        await Click(app,"Применить");
        app.WaitForAssertion(()=>Assert.False(reader.Current!.Session.Modified));
        var saved=reader.Current!;
        Assert.Equal(local,saved.Lines.Rows[0].LocalId);
        Assert.True(saved.Lines.Rows[0].Id>0);
        Assert.Empty(saved.Assignments.Rows);
        Assert.Equal("Проект 2",saved.Session.Input.Body.Project);
        Assert.Equal(205.09m,saved.Total);
        Assert.True(Button(app,"Применить").HasAttribute("disabled"));
        await Click(app,"Обновить");
        Assert.Equal(1,store.CoreWrites);
        Assert.Equal(3,store.SectionWrites);
        Assert.Equal(0,store.NumberCalls);
        Assert.True(foreign.SameVersion(await store.ReadAsync(92,default)));
        Assert.Empty(app.FindAll("a[data-document-command=Finish]"));
        Assert.Equal("подписать",Button(app,"Подписать").TextContent.Trim());
        Assert.Contains("Для завершения нужны исполнители и услуги.",app.Markup);
        Assert.Equal(0,store.SignWrites);
        await RoleAsync(dialogs,app,true,"5","51");
        await Click(app,"Применить");
        Assert.Equal(1,store.CoreWrites);
        Assert.Equal(4,store.SectionWrites);
        await Click(app,"Подписать");
        Assert.True(reader.Current!.Session.Source.Signs.Signed);
        Assert.False(reader.Current.Session.Editable);
        Assert.Equal(1,store.SignWrites);
        Assert.Equal(1,store.CoreWrites);
    }

    /// <summary>Проекция заполнена из основания 18 после опоздавшего ответа 17. Редактируемые коллекции не заменены.</summary>
    [Fact]
    public async Task DelayedProjectionAndGridIndependence()
    {
        await using var b=Host(out var store);
        var rates=b.Services.GetRequiredService<RateSource>();
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        var page=b.Render<WorkOrderForm>();
        await page.WaitForElementAsync("[data-document-ready=yes] #example-services [data-service='8'] input",TimeSpan.FromSeconds(5));
        Assert.NotNull(reader.Current);
        var context=reader.Current!;
        await page.Find("#example-services .clay-grid-service-add").ClickAsync(new MouseEventArgs());
        await page.Find("[data-service='8'] input").InputAsync("3");
        await page.Find("#example-roles tbody tr").ClickAsync(new MouseEventArgs());
        Assert.Single(page.FindAll("#example-roles tr.selected"));
        Assert.Empty(page.FindAll("#example-services tr.selected"));
        await page.Find("#example-services tbody tr").ClickAsync(new MouseEventArgs());
        Assert.Single(page.FindAll("#example-services tr.selected"));
        Assert.Single(page.FindAll("#example-roles tr.selected"));
        var assignments=context.Assignments;
        var lines=context.Lines;
        await page.Find("#example-services [data-col-sql=Service]").ClickAsync(new MouseEventArgs());
        await page.Find("#example-services [data-col-sql=Service]").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(()=>Assert.Equal(new[]{"9","8"},
            page.FindAll("#example-services [data-service]").Select(x=>x.GetAttribute("data-service"))));
        Assert.Single(page.FindAll("#example-roles tr.selected"));
        Assert.Same(lines,context.Lines);
        Assert.Same(assignments,context.Assignments);
        Assert.Empty(page.FindAll("#example-print .clay-grid-service-add"));
        Assert.Equal(0,store.SectionWrites);
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rates.BeforeRead=id=>id==17?gate.Task:Task.CompletedTask;
        var pending=Click(page,"Основание 17");
        try
        {
            page.WaitForAssertion(()=>Assert.Equal(1,rates.Reads));
            Assert.False(pending.IsCompleted);
            await Click(page,"Основание 18");
            Assert.Contains("Из основания 18",page.Find("#example-print").TextContent);
        }
        finally { gate.SetResult(); await pending; }
        Assert.Contains("Из основания 18",page.Find("#example-print").TextContent);
        Assert.DoesNotContain("Из основания 17",page.Markup);
        Assert.Same(assignments,context.Assignments);
        Assert.Same(lines,context.Lines);
        Assert.Equal(295.14m,context.Total);
        await Click(page,"Применить");
        var writes=store.SectionWrites;
        Assert.Equal(2,writes);
        Assert.Equal(0,store.CoreWrites);
        Assert.Equal(2,reader.Current!.Session.Input.Sections.Items.Length);
        Assert.Equal(18,Assert.Single(reader.Current.Session.Input.Links.Items).BasisId);
        Assert.False(reader.Current.Session.Modified);
        await Click(page,"Пересчитать печать");
        Assert.False(reader.Current.Session.Modified);
        Assert.Equal(writes,store.SectionWrites);
        Assert.True(Button(page,"Применить").HasAttribute("disabled"));
    }

    /// <summary>Крайний допустимый decimal не должен падать при попытке предварительно показать итог.</summary>
    [Fact]
    public async Task OutOfRangeQuantityAndRestoredProjection()
    {
        await using var b=Host(out var store);
        var app=b.Render<WorkOrderForm>();
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        await (await app.WaitForElementAsync("[data-document-ready=yes] [data-service='8'] input",TimeSpan.FromSeconds(5))).InputAsync(decimal.MaxValue.ToString());
        await Click(app,"Применить");
        Assert.Contains("Завершите ввод",app.Find("[data-service='8']").TextContent);
        Assert.Equal(0,store.SectionWrites);
        Assert.Equal(90.05m,reader.Current!.Total);
        await app.Find("[data-service='8'] input").InputAsync("3");
        await Click(app,"Основание 18");
        var scope=new ClayDocumentDraftOwner();
        reader.Current!.AttachDraft(scope,_=>Task.CompletedTask);
        var text=reader.Current.Draft;
        var restored=await reader.OpenAsync(new(31,false),default);
        Assert.Empty(restored.Projection.Rows);
        restored.AttachDraft(scope,_=>Task.CompletedTask);
        await restored.RestoreAsync(text,default);
        Assert.Equal(18,Assert.Single(restored.Projection.Rows).Basis);
        Assert.Equal(270.14m,restored.Total);
        Assert.Equal(0,store.SectionWrites);
    }

    /// <summary>Для сверки добавления, удаления, перестановки и сырого значения не нужна подмена текущего снимка.</summary>
    [Fact]
    public void SectionReviewListsOnlyDeclaredFields()
    {
        var seed=WorkOrderDefinition.ServiceRows(31,
        [
            new(Guid.NewGuid(),31,"services",7,10,new ServiceLine(8,1,10m,0)),
            new(Guid.NewGuid(),31,"services",8,10,new ServiceLine(9,2,20m,0)),
            new(Guid.NewGuid(),31,"services",9,10,new ServiceLine(10,4,30m,0))
        ]);
        var lines=seed.Remove(seed.Rows[1].LocalId).MoveAfter(seed.Rows[2].LocalId,Guid.Empty)
            .Add(new ServiceLine(11,5,111.11m,25m));
        var input=new DocumentSections(lines).SaveInput();
        var raw=new Dictionary<string,string>
        {
            [lines.CellKey(lines.Rows[^1].LocalId,nameof(ServiceLine.Quantity))]="abc",
            ["cell/31/services/pk/7/10/UnitPrice"]="скрыто"
        };
        var current=new DocumentSections(WorkOrderDefinition.ServiceRows(31,
            seed.Rows.Select(x=>x with {LocalId=Guid.NewGuid(),Version=11})));
        var text=string.Join(" ",current.ForReview(input,raw));
        Assert.Contains("строка 8, удаление",text);
        Assert.Contains("строка 9, перемещение",text);
        Assert.Contains("новая строка 3, добавление",text);
        Assert.Contains("новая строка 3, непринятый ввод (количество) — abc",text);
        Assert.DoesNotContain("скрыто",text);
        Assert.DoesNotContain("111",text);
        Assert.False(current.Modified);
        Assert.Throws<DocumentConflictException>(()=>current.RestoreInput(input));
        var foreign=new DocumentSections(WorkOrderDefinition.ServiceRows(92,[]));
        Assert.Throws<DocumentConflictException>(()=>foreign.ForReview(input,raw).ToArray());
    }

    /// <summary>Та же статическая форма с собственными данными без кнопок, сценариев и записи.</summary>
    [Fact]
    public async Task StaticProjectionUsesCommonPrint()
    {
        await using var b=Host(out var store);
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        var draft=await reader.OpenAsync(new(31,false),default);
        await draft.SelectBasisAsync(18,default);
        Assert.True((await draft.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        var print=await reader.OpenAsync(new(31,true),default);
        var page=b.Render<WorkOrderPrint>(set=>set.Add(x=>x.Page,print));
        Assert.Single(page.FindAll("img.barcode"));
        Assert.Single(page.FindAll("h1"));
        Assert.Contains("Север",page.Markup);
        Assert.Contains("Из основания 18",page.Markup);
        Assert.Contains("90.05",page.Markup);
        Assert.Empty(page.FindAll("script,button,input,textarea,select,a"));
        Assert.Equal(0,store.CoreWrites);
        Assert.Equal(0,store.SectionWrites);
        Assert.False((await print.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal(0,store.SignWrites);
    }

    /// <summary>На время применения позиция закрыта от корректировок, двойная команда не обгоняет сохранение.</summary>
    [Fact]
    public async Task RowsWhileApplyingAndFinalConfirmation()
    {
        await using var b=Host(out var store);
        var dialogs=b.Render<MudDialogProvider>();
        var app=b.Render<WorkOrderForm>();
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        await (await app.WaitForElementAsync("[data-document-ready=yes] [data-service='8'] input",TimeSpan.FromSeconds(5))).InputAsync("3");
        await app.Find("#example-services .clay-grid-service-add").ClickAsync(new MouseEventArgs());
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BeforeWrite=()=>{ entered.TrySetResult();return gate.Task; };
        var first=Click(app,"Применить");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            app.WaitForAssertion(()=>Assert.Equal("true",Button(app,"Подписать").GetAttribute("aria-disabled")));
            Assert.True(Button(app,"Убрать услугу 8").HasAttribute("disabled"));
            Assert.True(app.Find("[data-service='8'] input").HasAttribute("readonly"));
            var owner=reader.Current!;
            var rows=owner.Lines;
            var roles=owner.Assignments;
            await app.Find("[data-service='9'] input").InputAsync("8");
            await Click(app,"Подписать");
            Assert.Same(roles,owner.Assignments);
            Assert.Same(rows,owner.Lines);
            Assert.Equal(1,owner.Lines.Rows.Single(x=>x.Data.ServiceId==9).Data.Quantity);
            Assert.Equal(0,store.SignWrites);
            Assert.Equal(0,store.SectionWrites);
        }
        finally { gate.SetResult(); await first; }
        Assert.Equal(2,store.SectionWrites);
        Assert.Equal(0,store.CoreWrites);
        Assert.Equal(295.14m,reader.Current!.Total);
        var finish=Click(app,"Завершить");
        dialogs.WaitForAssertion(()=>Assert.Contains("Завершить документ",dialogs.Markup));
        await Click(dialogs,"Да");
        await finish;
        Assert.True(reader.Current!.Session.Source.Signs.Finished);
        Assert.Equal(1,store.SignWrites);
        Assert.Equal(2,store.SectionWrites);
        Assert.Equal(0,store.CoreWrites);
    }

    /// <summary>Предметные условия не повышают общие полномочия даже при полном составе.</summary>
    [Fact]
    public async Task CompleteSectionsCannotExpandGrant()
    {
        await using var b=Host(out var store);
        store.Grant=0;
        var page=await b.Services.GetRequiredService<WorkOrderReader>().OpenAsync(new(31,false),default);
        Assert.False((await page.Session.ExecuteAsync(DocumentIntent.Finish,new Answers())).Succeeded);
        Assert.Equal(0,store.SignWrites);
        Assert.True((await page.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal(1,store.SignWrites);
        Assert.False(page.Session.Source.Signs.Finished);
    }

    /// <summary>У нового типа одна обычная подпись допустима без ролей. Финальная требует обе секции.</summary>
    [Fact]
    public async Task TypePolicyAndRollbackOfProvisionalRow()
    {
        await using var b=Host(out var store);
        var reader=b.Services.GetRequiredService<WorkOrderReader>();
        var page=await reader.OpenAsync(new(31,false),default);
        page.Update(page.Assignments.Remove(page.Assignments.Rows[0].LocalId).Add(new(7,51)));
        page.Update(page.Lines.Add(new(9,1,1m,0)));
        var added=page.Assignments.Rows[0].LocalId;
        store.FailSection="services";
        Assert.False((await page.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal(0,store.SignWrites);
        Assert.Null(page.Assignments.Rows[0].Id);
        Assert.Equal(0,store.SectionWrites);
        Assert.Equal(7,(await store.ReadAsync(31,default)).Content.Sections.Get<Assignment>("assignments").Rows[0].Id);
        store.FailSection=null;
        Assert.True((await page.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal(added,page.Assignments.Rows[0].LocalId);
        Assert.True(page.Assignments.Rows[0].Id>0);
        Assert.Equal(0,store.CoreWrites);
        Assert.Equal(3,store.SectionWrites);
        Assert.Equal(DocumentOutcome.Unchanged,(await page.Session.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        Assert.Equal(0,store.CoreWrites);
        Assert.Equal(3,store.SectionWrites);
        Assert.Equal(0,store.NumberCalls);
        page.Update(page.Assignments.Remove(added));
        Assert.False((await page.Session.ExecuteAsync(DocumentIntent.Finish,new Answers())).Succeeded);
        Assert.Equal(0,store.SignWrites);
        Assert.True((await page.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal(1,store.SignWrites);
        Assert.False((await page.Session.ExecuteAsync(DocumentIntent.Finish,new Answers())).Succeeded);
        Assert.Equal(1,store.SignWrites);
    }
}
