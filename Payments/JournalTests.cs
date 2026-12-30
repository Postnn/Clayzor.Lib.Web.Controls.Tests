using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Payments.Bank;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Docs.Payments.Bank;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests.Payments;

/// <summary>Принятие уведомления и состояние журнала с настоящими календарями и таблицей.</summary>
public sealed class JournalTests
{
    private sealed class Source : IBankJournal
    {
        private readonly BankClient client=new(3,5,7,"Организация","Банк","",DateTime.UnixEpoch);
        internal int Calls;
        internal BankLine[]? Rows;
        internal int? CurrencyId;
        internal Exception? Failure;
        internal TaskCompletionSource? Hold;
        internal readonly TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Loaded;

        Task<BankClient[]> IBankJournal.Clients(CancellationToken ct)=>Task.FromResult<BankClient[]>([client]);

        async Task<Journal> IBankJournal.Load(BankPeriod filter,CancellationToken ct)
        {
            Calls++;
            if(Failure!=null)throw Failure;
            if(Hold!=null)
            {
                Entered.TrySetResult();
                await Hold.Task;
            }
            if(Rows!=null)return new(filter,client,1,[..Rows],true,true);
            var date=filter.Start.ToDateTime(default);
            var first=new ArchiveRow{DocumentId=101,Kind=2066,Number="Т1",Payer=5,Recipient=9,Amount=30,Date=date};
            var second=first with {DocumentId=102,Number="Т2",Amount=50,Loaded=Loaded};
            var repeat=new ExchangeRow{Id=6,DocumentId=102,Client=3,Exported=date,Imported=Loaded?date:null};
            var additional=new ExchangeRow{Id=7,DocumentId=101,Client=3,Exported=date,ExportedBy=1};
            return new(filter,client,1,[..BankLine.Compose(5,[first,second],Written?[repeat,additional]:[repeat])],true,true);
        }

        Task<ExchangeRow[]> IBankJournal.Details(int? record,int? document,int? client,CancellationToken ct)=>throw new NotSupportedException();
        Task<int?> IBankJournal.Currency(ExchangeRow row,CancellationToken ct)=>Task.FromResult(CurrencyId);
        Task<BankPreview> IBankJournal.Preview(int client,int organization,byte[] bytes,CancellationToken ct)=>throw new NotSupportedException();
        Task<DateOnly[]> IBankJournal.Import(BankPreview preview,CancellationToken ct)=>throw new NotSupportedException();
        internal int Packages,MarkCalls;
        internal BankPackage? Issued;
        internal bool Written;
        internal Exception? MarkError;
        internal bool LoseReply;
        Task<BankPackage> IBankJournal.Prepare(Journal source,int[] ids,CancellationToken ct)
        {
            Packages++;
            Assert.Equal(new[]{101},ids);
            Issued=new(source,[..ids],[1,2,3]);
            return Task.FromResult(Issued);
        }

        Task IBankJournal.Mark(BankPackage package,CancellationToken ct)
        {
            MarkCalls++;
            Assert.Same(Issued,package);
            if(MarkError!=null)throw MarkError;
            Written=true;
            if(LoseReply)throw new DocumentWriteException("Ответ потерян.",true,new IOException());
            return Task.CompletedTask;
        }
        Task IBankJournal.Pair(Journal source,int record,int document,bool remove,CancellationToken ct)=>throw new NotSupportedException();
        Task IBankJournal.MatchAll(Journal source,IReadOnlyList<(int Record,int Document)> pairs,CancellationToken ct)=>throw new NotSupportedException();
    }

    private static IRenderedComponent<JournalPage> Open(BunitContext ctx,Source source,int count=2)
    {
        ctx.JSInterop.Mode=JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddScoped<ClayErrorService>();
        ctx.Services.AddScoped(_=>new DbManager("Server=test"));
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["URI_person_form"]="http://localhost/test-person"}).Build());
        ctx.Services.AddSingleton<ClayFormWindowService>();
        ctx.Services.AddSingleton<IBankJournal>(source);
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/BC/default.aspx?orgid=5&bcid=3");
        ctx.Render<MudPopoverProvider>();
        var cut=ctx.Render<JournalPage>();
        Show(cut);
        cut.WaitForAssertion(()=>Assert.Equal(count,cut.FindAll("tbody tr").Count));
        return cut;
    }

    private static void Show(IRenderedComponent<JournalPage> cut)=>
        cut.FindAll("button").Single(x=>x.TextContent.Trim()=="Показать").Click();

    /// <summary>Возврат ребёнка сохраняет ручную отметку выгруженного ПП и снятый выбор новой строки.</summary>
    [Fact]
    public async Task Selection()
    {
        await using var ctx=new BunitContext();
        var source=new Source();
        var cut=Open(ctx,source);
        var boxes=cut.FindAll("tbody input[type=checkbox]");
        Assert.Equal(2,boxes.Count);
        boxes[0].Change(false);
        boxes[1].Change(true);
        Assert.Contains("Выбрано 1 · 50",cut.Find(".pager").TextContent);
        Assert.True(await cut.InvokeAsync(()=>cut.Instance.RefreshFromChildAsync(0)));
        Assert.Contains("Выбрано 1 · 50",cut.Find(".pager").TextContent);
        source.Loaded=true;
        Assert.True(await cut.InvokeAsync(()=>cut.Instance.RefreshFromChildAsync(0)));
        Assert.Contains("Выбрано 0 · 0",cut.Find(".pager").TextContent);
        Assert.Equal(3,source.Calls);
    }

    /// <summary>Ввод, уже отправленный при возврате, делает старое чтение непригодным для ACK.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task LatePeriod(int side)
    {
        await using var ctx=new BunitContext();
        var source=new Source();
        var cut=Open(ctx,source);
        source.Hold=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending=cut.InvokeAsync(()=>cut.Instance.RefreshFromChildAsync(0));
        await source.Entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
        try
        {
            cut.WaitForAssertion(()=>Assert.True(Command(cut,"Показать").HasAttribute("disabled")));
            var date=cut.FindAll(".filter input[data-clay-picker-kind=date]")[side];
            await date.InputAsync(new ChangeEventArgs{Value="31.11.2026"});
            Assert.Empty(cut.FindAll(".pager"));
        }
        finally{source.Hold.TrySetResult();}
        Assert.False(await pending);
        Assert.Empty(cut.FindAll(".pager"));
        cut.WaitForAssertion(()=>Assert.False(Command(cut,"Показать").HasAttribute("disabled")));
        await Command(cut,"Показать").ClickAsync(new MouseEventArgs());
        Assert.Equal(2,source.Calls);
        Assert.Contains("период",cut.Markup);
        await Command(cut,"День").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(()=>Assert.DoesNotContain("корректный период",cut.Markup));
        await Command(cut,"Показать").ClickAsync(new MouseEventArgs());
        cut.WaitForAssertion(()=>Assert.Equal(2,cut.FindAll("tbody tr").Count));
        Assert.Equal(3,source.Calls);
        Assert.False(await cut.InvokeAsync(()=>cut.Instance.RefreshFromChildAsync(0)));
    }

    /// <summary>Сетевая ошибка сохраняет того же владельца. Отзыв доступа закрывает обратный канал.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChildRetry(bool revoked)
    {
        await using var ctx=new BunitContext();
        var source=new Source();
        var cut=Open(ctx,source);
        var boxes=cut.FindAll("tbody input[type=checkbox]");
        boxes[0].Change(false);
        boxes[1].Change(true);
        source.Failure=revoked?new DocumentRuleException("Доступ отозван.",true):new IOException("Потеря связи");
        Assert.False(await cut.InvokeAsync(()=>cut.Instance.RefreshFromChildAsync(0)));
        Assert.Empty(cut.FindAll(".pager"));
        source.Failure=null;
        Assert.Equal(!revoked,await cut.InvokeAsync(()=>cut.Instance.RefreshFromChildAsync(0)));
        Assert.Equal(revoked?2:3,source.Calls);
        if(revoked)Assert.Empty(cut.FindAll(".pager"));
        else Assert.Contains("Выбрано 1 · 50",cut.Find(".pager").TextContent);
    }

    /// <summary>При недоступности DS_user у выданного пакета нет ложного отзыва права и записи отметок.</summary>
    [Fact]
    public async Task UnavailableNetwork()
    {
        var started=0;
        var archiveReads=0;
        using var users=new DbManager("Server=test",null,connectionFactory:()=>
        {
            started++;
            throw new IOException("Инвентаризация недоступна");
        });
        using var archive=new DbManager("Server=test",null,connectionFactory:()=>
        {
            archiveReads++;
            throw new InvalidOperationException("Не должно быть запроса в архив");
        });
        var actor=new DocumentActor(users,()=>Task.FromResult<string?>("Test"));
        var journal=new SqlBankJournal(new(archive,users,archive,archive,actor),()=>"127.0.0.1");
        var day=new DateOnly(2026,1,1);
        var data=await ((IBankJournal)new Source()).Load(new(5,3,day,day),default);
        var package=new BankPackage(data,[101],[1]);
        var failure=await Assert.ThrowsAsync<DocumentWriteException>(()=>journal.Mark(package,default));
        Assert.False(failure.Uncertain);
        Assert.IsType<IOException>(failure.InnerException);
        Assert.Equal(1,started);
        Assert.Equal(0,archiveReads);
    }

    private static AngleSharp.Dom.IElement Command(IRenderedComponent<JournalPage> cut,string text)=>
        cut.FindAll("button").Single(x=>x.TextContent.Trim()==text);

    /// <summary>Полученный файл и отметка — разные команды. Неизвестный ответ требует сверки.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reconcile(bool applied)
    {
        await using var ctx=new BunitContext();
        var source=new Source{LoseReply=applied};
        if(!applied)source.MarkError=new DocumentWriteException("Неизвестный результат.",true,new IOException());
        var cut=Open(ctx,source);
        const string confirm="Подтвердить получение и отметить выгрузку";
        Command(cut,"Выгрузить").Click();
        Assert.True(Command(cut,"День").HasAttribute("disabled"));
        Assert.False(await cut.InvokeAsync(()=>cut.Instance.RefreshFromChildAsync(0)));
        Command(cut,confirm).Click();
        Assert.True(Command(cut,confirm).HasAttribute("disabled"));
        Command(cut,confirm).Click();
        Assert.Equal(1,source.MarkCalls);
        Command(cut,"Сверить отметки").Click();
        Assert.Equal(1,source.MarkCalls);
        if(applied)Assert.Contains("подтверждены новые отметки",cut.Markup);
        else
        {
            Assert.Contains("Отметки не менялись",cut.Markup);
            source.MarkError=null;
            Command(cut,confirm).Click();
            Assert.Equal(2,source.MarkCalls);
        }
        Assert.Equal(1,source.Packages);
        Assert.True(source.Written);
        Assert.Contains("Выбрано 0",cut.Find(".pager").TextContent);
        Assert.Single(ctx.JSInterop.Invocations["paymentDownload"]);
    }

    /// <summary>Известный отказ до отметки не удаляет пакет. Отзыв прав удаляет его.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarkRetry(bool revoked)
    {
        await using var ctx=new BunitContext();
        var source=new Source();
        var cut=Open(ctx,source);
        source.MarkError=revoked?new DocumentRuleException("БК недоступен.",true):
            new DocumentWriteException("Отметок нет.",false,new IOException());
        const string confirm="Подтвердить получение и отметить выгрузку";
        Command(cut,"Выгрузить").Click();
        Command(cut,confirm).Click();
        Assert.False(source.Written);
        Assert.Equal(1,source.MarkCalls);
        Assert.DoesNotContain("Сверить отметки",cut.Markup);
        if(revoked)
        {
            Assert.DoesNotContain(confirm,cut.Markup);
            Assert.Empty(cut.FindAll(".pager"));
        }
        else
        {
            source.MarkError=null;
            Command(cut,confirm).Click();
            Assert.True(source.Written);
            Assert.Equal(2,source.MarkCalls);
        }
        Assert.Equal(1,source.Packages);
        Assert.Single(ctx.JSInterop.Invocations["paymentDownload"]);
    }

    /// <summary>Исключение при выдаче не предлагает отметить неполученный файл.</summary>
    [Fact]
    public async Task FailedDownload()
    {
        await using var ctx=new BunitContext();
        ctx.JSInterop.SetupVoid("paymentDownload",_=>true).SetException(new Microsoft.JSInterop.JSException("test"));
        var source=new Source();
        var cut=Open(ctx,source);
        Command(cut,"Выгрузить").Click();
        Assert.Contains("Выдача файла не подтверждена",cut.Markup);
        Assert.DoesNotContain("Подтвердить получение",cut.Markup);
        Assert.Equal(0,source.MarkCalls);
        Show(cut);
        Assert.Single(ctx.JSInterop.Invocations["paymentDownload"]);
        Assert.Equal(1,source.Packages);
        Assert.Contains("Выбрано 1 · 30",cut.Find(".pager").TextContent);
    }

    /// <summary>Отрицательный результат функции отличается от сбоя DS_user, запись не начинается.</summary>
    [Fact]
    public async Task ForbiddenNetwork()
    {
        var connection=new ScriptedConnection(new([Script.Scalar(0),Script.Scalar(0)]));
        using var users=new DbManager("Server=test",null,connectionFactory:()=>connection);
        using var archive=new DbManager("Server=test",null,connectionFactory:()=>throw new InvalidOperationException("Архив не нужен"));
        var actor=new DocumentActor(users,()=>Task.FromResult<string?>("Test"));
        var journal=new SqlBankJournal(new(archive,users,archive,archive,actor),()=>"192.0.2.1");
        var day=new DateOnly(2026,1,1);
        var data=await ((IBankJournal)new Source()).Load(new(5,3,day,day),default);
        var package=new BankPackage(data,[101],[1]);
        var file=await Assert.ThrowsAsync<DocumentRuleException>(()=>journal.Prepare(data,[101],default));
        var mark=await Assert.ThrowsAsync<DocumentRuleException>(()=>journal.Mark(package,default));
        Assert.True(file.AccessRevoked && mark.AccessRevoked);
        Assert.Equal(2,connection.CommandLog.Count);
        Assert.All(connection.CommandLog,sql=>Assert.Contains("fn_РабочаяСеть",sql));
    }

    /// <summary>Задержавшийся запрос перевода фокуса не повторяет выбор даты поверх нового ввода.</summary>
    [Fact]
    public async Task DelayedCalendarFocus()
    {
        await using var ctx=new BunitContext();
        var script=ctx.JSInterop.SetupModule("./_content/Clayzor/js/clayEditorFocus.js");
        var focus=script.Setup<long?>("claimPopupSelection",_=>true);
        var source=new Source();
        var cut=Open(ctx,source);
        const string selector=".filter input[data-clay-picker-kind=date]";
        var date=cut.FindComponents<ClayConfirmedDateInput>()[0].Instance;
        await cut.FindAll(selector)[0].InputAsync(new ChangeEventArgs{Value="31.11.2026"});
        var confirmation=cut.InvokeAsync(()=>date.Submitted.InvokeAsync(date.Date));
        try
        {
            cut.WaitForAssertion(()=>Assert.Single(script.Invocations["claimPopupSelection"]));
            Assert.False(confirmation.IsCompleted);
            await cut.FindAll(selector)[0].InputAsync(new ChangeEventArgs{Value="31.02.2027"});
        }
        finally{focus.SetResult(17);}
        await confirmation;
        Show(cut);
        Assert.Equal(1,source.Calls);
        Assert.Contains("период",cut.Markup);
        Command(cut,"День").Click();
        Show(cut);
        Assert.Equal(2,source.Calls);
    }

    /// <summary>Каждый тип независимо проходит через список кандидатов на отрисованной форме.</summary>
    [Theory]
    [InlineData(2066)]
    [InlineData(2259)]
    [InlineData(2339)]
    public async Task Candidates(int kind)
    {
        await using var ctx=new BunitContext();
        var date=DateTime.Today;
        var row=new ExchangeRow{Id=8,Client=3,Imported=date,Number="012",Date=date,Debit="01",Credit="02",Amount=12};
        var doc=new ArchiveRow{DocumentId=52,Kind=kind,Payer=5,Recipient=7,Number="012",Date=date,Debit="01",Credit="02",Amount=12};
        var source=new Source{Rows=BankLine.Compose(5,[doc],[row])};
        var cut=Open(ctx,source);
        Assert.Single(cut.FindAll(".match"));
        Assert.Contains("Выбрать пару 8 и 52",cut.Find(".match input").GetAttribute("aria-label"));
        foreach(var changed in new[]{row with {Number="12"},row with {Date=date.AddDays(1)},row with {Amount=13},
            row with {Debit="03"},row with {Credit="04"},row with {Incoming=true}})
        {
            source.Rows=BankLine.Compose(5,[doc],[changed]);
            Show(cut);
            Assert.Empty(cut.FindAll(".match"));
        }
        source.Rows=BankLine.Compose(5,[doc with {Payer=7,Recipient=5}],[row with {Incoming=true}]);
        Show(cut);
        Assert.Single(cut.FindAll(".match"));
        source.Rows=BankLine.Compose(5,[doc with {WithoutAccount=true}],[row with {Debit="03"}]);
        Show(cut);
        Assert.Equal(kind==2066,cut.FindAll(".match").Count==1);
        source.Rows=BankLine.Compose(5,[doc with {WithoutAccount=true}],[row with {Credit="04"}]);
        Show(cut);
        Assert.Empty(cut.FindAll(".match"));
        Assert.Equal(0,source.MarkCalls);
    }

    /// <summary>Для загруженной выписки выводятся ровно поддерживаемые типы и точная сумма.</summary>
    [Theory]
    [InlineData("0000081000",183,"+ 2066|+ 2339")]
    [InlineData("0000064300",183,"+ 2339")]
    [InlineData("0000084000",184,"+ 2259|+ 2339")]
    [InlineData("0000084000",183,"")]
    [InlineData("810",183,"")]
    public async Task Targets(string account,int currency,string expected)
    {
        await using var ctx=new BunitContext();
        var row=new ExchangeRow{Id=8,Client=3,Number="012",Imported=DateTime.Today,Date=DateTime.Today,
            Debit=account,Credit="02",Amount=17,Payload="<ImportDocument/>"};
        var source=new Source{Rows=BankLine.Compose(5,[],[row,row with {Id=9,Amount=1.235m}]),CurrencyId=currency};
        var cut=Open(ctx,source);
        var cells=cut.FindAll("tbody tr");
        Assert.Equal(expected,string.Join("|",cells[0].QuerySelectorAll("a").Select(a=>a.TextContent.Trim()).Where(x=>x.StartsWith('+'))));
        Assert.Contains("точнее сотых",cells[1].TextContent);
        Assert.Contains(1.235m.ToString("#,0.00##"),cells[1].TextContent);
        Assert.DoesNotContain("+ 2",cells[1].TextContent);
    }

    /// <summary>При переводе между собственными счетами доход имеет приоритет, а у свободной выписки нет ссылки на ЭФ.</summary>
    [Fact]
    public async Task Directions()
    {
        await using var ctx=new BunitContext();
        var outgoing=new ArchiveRow{DocumentId=51,Kind=2066,Payer=5,Recipient=7,PayerName="Свой",RecipientName="Получатель",
            Number="11",Date=DateTime.Today,Amount=17,Currency="RUB",Purpose="Исходящий"};
        var incoming=outgoing with {DocumentId=52,Payer=7,PayerName="Отправитель",Recipient=5,Number="12",Currency="USD",Purpose="Входящий"};
        var own=outgoing with {DocumentId=53,Recipient=5,RecipientName="Свой",Number="13",Purpose="Внутренний"};
        var row=new ExchangeRow{Id=8,Client=3,Imported=DateTime.Today,Date=DateTime.Today,Number="14",Debit="0000081000",
            Credit="02",RecipientName="Получатель БК",Amount=12};
        var source=new Source{Rows=BankLine.Compose(5,[outgoing,incoming,own],[row])};
        var cut=Open(ctx,source,4);
        var lines=cut.FindAll("tbody tr");
        foreach(var (index,label,income,party,currency,purpose) in new[]{
            (0,"Получатель",false,7,"RUB","Исходящий"),(1,"Отправитель",true,7,"USD","Входящий"),(2,"Свой",true,5,"RUB","Внутренний")})
        {
            var cells=lines[index].QuerySelectorAll("td");
            Assert.Equal((11+index).ToString(),cells[2].QuerySelector("a")?.TextContent.Trim());
            Assert.Equal(label,cells[3].TextContent.Trim());
            Assert.EndsWith("?id="+party,cells[3].QuerySelector("a")?.GetAttribute("href"));
            Assert.Contains(17m.ToString("N2"),cells[income?5:4].TextContent);
            Assert.Empty(cells[income?4:5].TextContent.Trim());
            Assert.Equal(currency,cells[6].TextContent.Trim());
            Assert.Equal(purpose,cells[8].TextContent.Trim());
        }
        Assert.Equal("14",lines[3].QuerySelectorAll("td")[2].TextContent.Trim());
        Assert.Contains("Получатель БК",lines[3].TextContent);
    }
}
