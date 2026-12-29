using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.SZ;
using Xunit;
namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Проверки у команды редактора, с настоящей проверкой снятия прав модели.</summary>
public class LifecycleTests
{
    /// <summary>Команды на пустой форме доступны как в Vacation. Прямой вызов показывает ошибки без записи.</summary>
    [Fact]
    public async Task EmptyEditorOffersBothActionsWithoutSigningInvalidData()
    {
        await Check(SzDefinitions.DomesticForm());
        await Check(SzDefinitions.CorrespondentForm());
        await Check(SzDefinitions.CurrencyTransferForm());
        await Check(SzDefinitions.TaxPaymentForm());
        await Check(SzDefinitions.ContributionsForm());
        static async Task Check<T>(DocumentDefinition<T> definition) where T:Memo
        {
            var store=SzTests.Store(definition);
            var session=new DocumentSession<T>(definition,store,await store.ReadAsync(0,default),0,101);
            Assert.Empty(session.Issues);
            foreach(var kind in new[]{SignatureKind.Final,SignatureKind.Ordinary})
            {
                var decision=session.Signature(kind);
                Assert.Null(decision.Denial);
                Assert.True(decision.Allowed);
                var questions=new Answers();
                var result=await session.ExecuteAsync(kind==SignatureKind.Final?DocumentIntent.Finish:DocumentIntent.Sign,questions);
                Assert.Equal(DocumentOutcome.Refused,result.Outcome);
                Assert.Contains(session.Issues,x=>x.Blocks && x.Path=="Account");
                Assert.Equal(0,questions.Prompts);
                Assert.Equal((0,0,0),(store.DocumentRequests,store.SignatureRequests,store.NumberCalls));
            }
        }
    }

    /// <summary>Прямой вызов команды хранилища повторно проверяет данные, даже если доступность команды подтверждена.</summary>
    [Theory]
    [InlineData(SignatureKind.Ordinary)]
    [InlineData(SignatureKind.Final)]
    public void StorageRejectsInvalidSignature(SignatureKind kind)
    {
        var definition=SzDefinitions.DomesticForm();
        var store=SzTests.Store(definition);
        var invalid=store.Seed(31,AccessTests.Body with {Amount=null});
        Assert.True(definition.Decide(invalid,invalid.Content,kind).Allowed);
        var command=new SignatureWrite<Domestic>(invalid,kind,101,null,FinancialEffect.None);
        Assert.Throws<DocumentRuleException>(()=>command.Verify(invalid,definition,FinancialEffect.None));
    }

    /// <summary>Ограничение старой группы ЕНП повторяется на границе добавления, но не запрещает допустимое снятие.</summary>
    [Theory]
    [InlineData(SignatureKind.Ordinary)]
    [InlineData(SignatureKind.Final)]
    public void StoredTaxSignature(SignatureKind kind)
    {
        var definition=SzDefinitions.TaxPaymentForm(new(DateTime.Today.Year,12,123,"Новый","Шаблон"));
        var archive=SzTests.Store(definition);
        var body=new TaxPayment {TaxKind=100,Recipient=12,Account=13,Payer=11,Amount=150,Due=new(2026,1,2),
            Kbk="Прежний код",Purpose="Архивный платёж",Status=1,Currency=183};
        var confirmed=archive.Seed(31,body);
        var other=archive.Seed(32,body with {Recipient=19});
        void Add(DocumentSnapshot<TaxPayment> source)=>
            new SignatureWrite<TaxPayment>(source,kind,101,null,FinancialEffect.None).Verify(source,definition,FinancialEffect.None);
        Add(confirmed);
        Assert.Throws<DocumentRuleException>(()=>Add(other));
        var fact=new SignFact(5,32,null,101,101,new DateTime(2020,1,1),kind);
        var signed=other with {Signs=new(32,1,new Dictionary<short,SignAccess>(),
            [new(fact,"Подписано","Автор","Автор",true)],[fact],[],true,true)};
        new SignatureWrite<TaxPayment>(signed,kind,101,5,FinancialEffect.None).Verify(signed,definition,FinancialEffect.None);
        Assert.Equal(0,archive.SignWrites);
    }

    /// <summary>Снятие собственной подписи с исторической неполной формы не требует правки защищённого тела.</summary>
    [Fact]
    public async Task RevokeWithIncompleteLegacyBody()
    {
        var definition=SzDefinitions.DomesticForm();
        var store=SzTests.Store(definition);
        store.Seed(31,AccessTests.Body with {Amount=null});
        var fact=new SignFact(5,31,null,101,101,new DateTime(2010,1,1),SignatureKind.Ordinary);
        store.Mutate(31,s=>s with { Signs=new(31,1,new Dictionary<short,SignAccess>(),
            [new(fact,"Подписано","Автор","Автор",true)],[fact],[],true,true) });
        var session=new DocumentSession<Domestic>(definition,store,await store.ReadAsync(31,default),31,101);
        Assert.False(session.Editable);
        Assert.Contains(definition.Check!(session.Input),x=>x.Blocks);
        var result=await session.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:5);
        Assert.True(result.Succeeded,result.Message);
        var fresh=await store.ReadAsync(31,default);
        Assert.Empty(fresh.Signs.History);
        Assert.Null(fresh.Content.Body.Amount);
        Assert.Equal((0,1,1),(store.DocumentRequests,store.SignatureRequests,store.SignWrites));
    }

    /// <summary>При отказе в завершении сохранение остаётся принятым. После повтора не выдаётся второй номер.</summary>
    [Fact]
    public async Task DeclineFinalAfterCommit()
    {
        var definition=SzDefinitions.DomesticForm();
        var store=SzTests.Store(definition);
        store.Signers=[new(101,"Автор")];
        var page=new DocumentSession<Domestic>(definition,store,await store.ReadAsync(0,default),0,101);
        page.Change(page.Input with {Body=AccessTests.Body});
        var questions=new Answers();
        int adopted=0;
        var outcome=await page.ExecuteAsync(DocumentIntent.Finish,questions,keyAccepted:id=>
        {
            adopted=id;
            questions.Yes=false;
            return Task.CompletedTask;
        });
        Assert.True(adopted>0);
        Assert.Equal(adopted,page.Source.Id);
        Assert.Equal(DocumentOutcome.Partial,outcome.Outcome);
        Assert.Contains("Подпись не добавлена",outcome.Message);
        Assert.Equal((1,1,1,0,0),(store.DocumentRequests,store.CoreWrites,store.NumberCalls,store.SignatureRequests,store.SignWrites));
        var fresh=new DocumentSession<Domestic>(definition,store,await store.ReadAsync(adopted,default),adopted,101);
        var signature=await fresh.ExecuteAsync(DocumentIntent.Finish,new Answers());
        Assert.True(signature.Succeeded,signature.Message);
        Assert.True(fresh.Source.Signs.Finished);
        Assert.False((await fresh.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        Assert.Equal((1,1,1,1,1),(store.DocumentRequests,store.CoreWrites,store.NumberCalls,store.SignatureRequests,store.SignWrites));
    }

    /// <summary>Отзыв представительства, повторное открытие, подпись от имени другого сотрудника и снятие.</summary>
    [Fact]
    public async Task AllTypes()
    {
        await Verify(SzDefinitions.DomesticForm(),new Domestic());
        await Verify(SzDefinitions.CorrespondentForm(),new Correspondent {CorrespondentAccount=4});
        await Verify(SzDefinitions.CurrencyTransferForm(),new CurrencyTransfer { PaymentCurrency=184 });
        await Verify(SzDefinitions.TaxPaymentForm(),new TaxPayment {TaxKind=1,Kbk="010",Oktmo="00123456",Status=1});
        await Verify(SzDefinitions.ContributionsForm(),new Contributions {Status=1,Period="МС.01.2017",Reg1="001",Sum1=120,Oktmo="00123456"});

        static async Task Verify<T>(DocumentDefinition<T> definition,T value) where T:Memo
        {
            var store=SzTests.Store(definition);
            var body=value with { Payer=1,Recipient=2,Currency=183,Account=3,Purpose="Проверка",Due=new(2026,1,2),Amount=120 };
            var empty=store.Seed(31);
            var attach=new DocumentSession<T>(definition,store,empty,31,101);
            var input=attach.Input with {Body=body};
            foreach(var key in definition.Sections)
                input=input with {Sections=input.Sections.With(input.Sections.Get<Allocation>(key).Add(new(1,120,key=="vat"?20:null)))};
            attach.Change(input);
            var saved=await attach.ExecuteAsync(DocumentIntent.Attach,new Answers());
            Assert.True(saved.Succeeded,saved.Message);
            var first=store.Signers;
            var question=new Answers {Representative=202,BeforeAnswer=()=>store.Signers=[first[0]]};
            Assert.False((await attach.ExecuteAsync(DocumentIntent.Sign,question)).Succeeded);
            Assert.Equal(0,store.SignWrites);
            store.Signers=first;
            var next=new DocumentSession<T>(definition,store,await store.ReadAsync(31,default),31,101);
            var signed=await next.ExecuteAsync(DocumentIntent.Sign,new Answers {Representative=202});
            Assert.True(signed.Succeeded,signed.Message);
            Assert.False(next.Editable);
            var signature=Assert.Single(next.Source.Signs.History).Fact;
            Assert.Equal((101,202),(signature.Actor,signature.EmployeeFor));
            var revoked=await next.ExecuteAsync(DocumentIntent.Revoke,new Answers(),signatureId:signature.Id);
            Assert.True(revoked.Succeeded,revoked.Message);
            Assert.Empty((await store.ReadAsync(31,default)).Signs.History);
            Assert.Equal((1,0,2),(store.CoreWrites,store.NumberCalls,store.SignWrites));
        }
    }

    /// <summary>Пустая история не расширяет допуск. Учитывается выход процедуры.</summary>
    [Theory]
    [InlineData(-1,false,false)]
    [InlineData(0,true,false)]
    [InlineData(1,true,true)]
    [InlineData(2,false,false)]
    [InlineData(9,false,false)]
    [InlineData(null,false,false)]
    public void EmptyHistory(int? code,bool ordinary,bool final)
    {
        var d=SzDefinitions.DomesticForm();
        var archive=SzTests.Store(d);
        archive.Grant=(short?)code;
        var page=new DocumentSession<Domestic>(d,archive,archive.Seed(31,AccessTests.Body),31,101);
        Assert.Empty(page.Source.Signs.History);
        Assert.Equal(ordinary,page.Signature(SignatureKind.Ordinary).Allowed);
        Assert.Equal(final,page.Signature(SignatureKind.Final).Allowed);
        Assert.Equal(0,archive.SignatureRequests);
    }

    /// <summary>Повтор команды в том же экземпляре и отзыв прав до первой записи.</summary>
    [Fact]
    public async Task Overlap()
    {
        var d=SzDefinitions.DomesticForm();
        var store=SzTests.Store(d);
        var page=new DocumentSession<Domestic>(d,store,store.Seed(31,AccessTests.Body),31,101);
        page.Change(page.Input with {Body=AccessTests.Body with { Purpose="Оплата" }});
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BeforeWrite=()=>{started.SetResult();return release.Task;};
        var a=page.ExecuteAsync(DocumentIntent.Apply,new Answers());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.False((await page.ExecuteAsync(DocumentIntent.Ok,new Answers())).Succeeded);
        Assert.Equal((1,0),(store.DocumentRequests,store.CoreWrites));
        store.Permit=false;
        release.SetResult();
        Assert.Equal(DocumentOutcome.Conflict,(await a).Outcome);
        Assert.Equal((1,0),(store.DocumentRequests,store.CoreWrites));
        Assert.Equal("Оплата",page.Input.Body.Purpose);
        Assert.Equal("Проверка",(await store.ReadAsync(31,default)).Content.Body.Purpose);
    }
}
