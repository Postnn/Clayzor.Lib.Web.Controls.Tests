using Bunit;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Documents;
using Clayzor.Lib.Web.Settings;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Прерывания живой ЭФ у нового потребителя.</summary>
public class InterruptionTests
{
    private readonly DocumentDefinition<Domestic> definition=SzDefinitions.DomesticForm();
    private readonly Vacation.VacationFixture actor=new();
    private readonly MemoryDocuments<Domestic> store;
    private readonly ClayDocumentDraftOwner owner=new();

    /// <summary>Одна область на опыт.</summary>
    public InterruptionTests()
    {
        store=SzTests.Store(definition);
        store.Seed(31,AccessTests.Body);
    }

    private async Task<DocumentPage<Domestic>> Read(CancellationToken ct=default)
        =>new(new(definition,store,await store.ReadAsync(31,ct),31,101),actor,store);

    /// <summary>Доставка снимка, потеря ответа и повтор чтения до привязки.</summary>
    [Theory]
    [InlineData(1,false)]
    [InlineData(2,true)]
    public async Task BeforeBind(int failures,bool after)
    {
        var source=await Read();
        string? protection=null;
        source.AttachDraft(owner,_=>{protection=source.Draft;return Task.CompletedTask;});
        store.Uncertain=true;
        var result=await source.Session.ExecuteAsync(DocumentIntent.Sign,new Answers());
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        var issued=source.Draft;
        var saved=after?issued:protection;
        await using var b=DocumentTestHost.Create("/sz1.aspx?id=31",s=>s.AddSingleton(new ClayDraftSettings {Enabled=true}));
        b.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam",_=>true).SetResult(new("sz",true,1,saved));
        b.JSInterop.Setup<ClayDraftEditorCloseState>("clayDraftStore.readEditorCloseState",_=>true).SetResult(new(1,false,["main"]));
        int calls=0;
        DocumentPage<Domestic>? next=null;
        var page=b.Render<ClayDocumentEditor<DocumentPage<Domestic>>>(parameters=>parameters
            .AddCascadingValue(nameof(ClayDocumentDraftOwner),owner)
            .Add(x=>x.Options,new ClayDocumentEditorOptions { FormKey="docs.sz.sz1",Title="Записка" })
            .Add(x=>x.LoadAsync,async (_,ct)=>
            {
                if(++calls<=failures) throw new TimeoutException();
                return next=await Read(ct);
            })
            .Add(x=>x.Body,_=>builder=>builder.AddContent(0,"Записка")));
        for(int i=0;i<failures;i++)
        {
            Assert.Empty(b.JSInterop.Invocations["clayDraftStore.registerRam"]);
            await page.FindAll("button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        }
        var registration=Assert.Single(b.JSInterop.Invocations["clayDraftStore.registerRam"]);
        Assert.Equal(owner.Instance.ToString(),registration.Arguments[5]);
        Assert.Contains("Номер — Т-31",page.Markup);
        Assert.True(next!.Session.Unknown);
        Assert.False((await next.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal((1,1,0),(store.SignatureRequests,store.SignWrites,store.CoreWrites));
        Assert.Empty(b.JSInterop.Invocations["clayDraftStore.replaceEditorScope"]);
    }

    /// <summary>После подтверждения, пока уведомление формируется, стирается только своя версия.</summary>
    [Theory]
    [InlineData(6,true)]
    [InlineData(7,true)]
    [InlineData(7,false)]
    [InlineData(8,false)]
    public async Task Notification(int received,bool resumeFirst)
    {
        var source=await Read();
        string? text=null;
        source.AttachDraft(owner,_=>{
            text=source.Draft;
            owner.ExpectStorage(owner.Revision,7);
            return Task.CompletedTask;
        });
        var delay=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.SignatureDelay=()=>{started.SetResult();return delay.Task;};
        var sending=source.Session.ExecuteAsync(DocumentIntent.Sign,new Answers());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(7L,owner.FinishedRevision(text));
        Assert.Null(owner.FinishedRevision(text+"x"));
        if(!resumeFirst){delay.SetResult(null);await sending;}
        await using var b=DocumentTestHost.Create("/sz1.aspx?id=31",s=>s.AddSingleton(new ClayDraftSettings {Enabled=true}));
        b.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam",_=>true).SetResult(new("sz",true,received,text));
        b.JSInterop.Setup<ClayDraftEditorCloseState>("clayDraftStore.readEditorCloseState",_=>true).SetResult(new(received,received>7,["main"]));
        b.JSInterop.Setup<bool>("clayDraftStore.replaceEditorScope",_=>true).SetResult(true);
        var page=b.Render<ClayDocumentEditor<DocumentPage<Domestic>>>(parameters=>parameters
            .AddCascadingValue(nameof(ClayDocumentDraftOwner),owner)
            .Add(x=>x.Options,new ClayDocumentEditorOptions {FormKey="docs.sz.sz1"})
            .Add(x=>x.LoadAsync,(_,ct)=>Read(ct))
            .Add(x=>x.Body,_=>builder=>builder.AddContent(0,"Записка")));
        if(resumeFirst){delay.SetResult(null);await sending;}
        Assert.Equal(received==7?1:0,b.JSInterop.Invocations["clayDraftStore.replaceEditorScope"].Count);
        // После успешной условной очистки JS получает запрос на оставшийся ввод той же регистрации.
        Assert.Equal(received>=7?1:0,b.JSInterop.Invocations["clayDraftStore.applyRaw"].Count);
        if(received==7)
        {
            var clear=Assert.Single(b.JSInterop.Invocations["clayDraftStore.replaceEditorScope"]);
            Assert.Equal(7L,clear.Arguments[2]);
            Assert.Null(clear.Arguments[3]);
        }
        if(received==7)
        {
            var reads=store.Reads;
            await page.FindAll("button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
            Assert.True(store.Reads>reads);
            Assert.Equal(2,b.JSInterop.Invocations["clayDraftStore.replaceEditorScope"].Count);
        }
        Assert.Single((await store.ReadAsync(31,default)).Signs.History);
        Assert.Equal((1,1,0),(store.SignatureRequests,store.SignWrites,store.CoreWrites));
    }

    /// <summary>Вклад основания переживает две смены представления, снятие сохраняет ручную строку с той же ставкой.</summary>
    [Fact]
    public async Task BasisSurvivesTwoRemounts()
    {
        async Task<DocumentPage<Domestic>> Fresh()
        {
            var page=await Read();
            page.AttachDraft(owner,_=>Task.CompletedTask);
            return page;
        }
        var first=await Fresh();
        var input=first.Session.Input;
        var manual=input.Sections.Get<Allocation>("vat").Add(new(7,50,8.33m));
        input=input with {Body=input.Body with {Amount=50,Vat=7},Sections=input.Sections.With(manual)};
        var bill=new Choice {Id=5,Kind=2283,Currency=183,Manager=2,Other=1,Amount=120};
        first.Session.Change(Settlement.Add(input,74,bill,[new(7,120,20)]).Data);
        for(var i=0;i<2;i++)
        {
            var draft=first.Draft;
            first=await Fresh();
            await first.RestoreAsync(draft,default);
            Assert.Equal(170,first.Session.Input.Body.Amount);
        }
        var restored=first.Session.Input;
        var receipt=Assert.Single(restored.Body.Effects!).Value;
        var lines=restored.Sections.Get<Allocation>("vat");
        var edited=restored with {Sections=restored.Sections.With(lines.Update(receipt.Rows.Single().LocalId,new(7,119,19.83m)))};
        Assert.Throws<DocumentConflictException>(()=>Settlement.Remove(edited,74,receipt));
        var result=Settlement.Remove(restored,74,receipt);
        Assert.Null(result.Body.Effects);
        Assert.Equal(50,result.Body.Amount);
        Assert.Equal(manual.Rows.Single(),result.Sections.Get<Allocation>("vat").Rows.Single());
        Assert.Empty(result.Links.Items);
        Assert.Equal(0,store.DocumentRequests);
    }

    /// <summary>Исправление одной суммы в исторической разбивке не меняет другой набор и строку 8.</summary>
    [Theory]
    [InlineData(2294,"vat")]
    [InlineData(2294,"budget")]
    [InlineData(2327,"vat")]
    [InlineData(2327,"budget")]
    [InlineData(2295,"budget")]
    public Task SingleAmount(int type,string section)=>type switch
    {
        2294=>Cell(definition,AccessTests.Body,section,true),
        2327=>Cell(SzDefinitions.CorrespondentForm(),new Correspondent {CorrespondentAccount=4},section,true),
        _=>Cell(SzDefinitions.CurrencyTransferForm(),new CurrencyTransfer {PaymentCurrency=184},section,true)
    };

    /// <summary>Сырой ввод переживает новые GUID только у той же строки, секции и версии.</summary>
    [Theory]
    [InlineData(2294,"vat")]
    [InlineData(2294,"budget")]
    [InlineData(2327,"vat")]
    [InlineData(2327,"budget")]
    [InlineData(2295,"budget")]
    public Task Remount(int type,string section)=>type switch
    {
        2294=>Cell(definition,AccessTests.Body,section),
        2327=>Cell(SzDefinitions.CorrespondentForm(),new Correspondent {CorrespondentAccount=4},section),
        _=>Cell(SzDefinitions.CurrencyTransferForm(),new CurrencyTransfer {PaymentCurrency=184},section)
    };

    private async Task Cell<T>(DocumentDefinition<T> d,T initial,string key,bool single=false) where T:Memo
    {
        var archive=SzTests.Store(d);
        var body=initial with {Amount=120,Currency=183,Due=new(2026,1,2),Payer=1,Recipient=2,Account=3,Purpose="Проверка"};
        DocumentSections Sets(long version)=>new([..d.Sections.Select(k=>SzRules.Section(k,31,
            [new(Guid.NewGuid(),31,k,7,version,new(1,single && k==key?90:100,null)),new(Guid.NewGuid(),31,k,8,10,new(2,20,k=="vat"?0:null))]))]);
        archive.Seed(31,body,initial:Sets(10));
        async Task<DocumentPage<T>> Fresh()
        {
            var model=new DocumentPage<T>(new(d,archive,await archive.ReadAsync(31,default),31,101),actor,archive);
            model.AttachDraft(owner,_=>Task.CompletedTask);
            return model;
        }
        var first=await Fresh();
        var rows=first.Session.Input.Sections.Get<Allocation>(key);
        var path=rows.CellKey(rows.Rows[0].LocalId,"Amount");
        first.Raw(path,"abc");
        var snapshot=first.Draft;
        void Renew(long v)=>archive.Mutate(31,x=>x with {Content=x.Content with {Sections=Sets(v)}});
        Renew(11);
        var conflict=await Fresh();
        await Assert.ThrowsAsync<DocumentConflictException>(()=>conflict.RestoreAsync(snapshot,default));
        Renew(10);
        var page=await Fresh();
        await page.RestoreAsync(snapshot,default);
        var current=page.Session.Input.Sections.Get<Allocation>(key);
        Assert.NotEqual(rows.Rows[0].LocalId,current.Rows[0].LocalId);
        Assert.Equal("abc",page.Session.Raw[current.CellKey(current.Rows[0].LocalId,"Amount")]);
        Assert.Single(page.Session.Raw);
        page.Raw(path,null);
        var next=current.Update(current.Rows[0].LocalId,current.Rows[0].Data with {Amount=single?100:90});
        if(!single)next=next.Update(current.Rows[1].LocalId,current.Rows[1].Data with {Amount=30});
        page.Session.Change(page.Session.Input with {Sections=page.Session.Input.Sections.With(next)});
        var saved=await page.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.True(saved.Succeeded,saved.Message);
        var fresh=await archive.ReadAsync(31,default);
        foreach(var k in d.Sections)
        {
            var actual=fresh.Content.Sections.Get<Allocation>(k);
            Assert.Equal(k==key && !single?90:100,actual.Rows[0].Data.Amount);
            Assert.Equal(k==key && !single?30:20,actual.Rows[1].Data.Amount);
            Assert.Equal(7,actual.Rows[0].Id);
            Assert.Equal(8,actual.Rows[1].Id);
            if(k!=key || single)Assert.Equal(10,actual.Rows[1].Version);
            if(k!=key)Assert.Equal(10,actual.Rows[0].Version);
        }
        Assert.Equal((1,single?1:2,0),(archive.DocumentRequests,archive.SectionWrites,archive.CoreWrites));
    }
}
