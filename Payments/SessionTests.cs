using System.Collections.Immutable;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Payments;
using Clayzor.Lib.Entities.Documents.SZ;

namespace Clayzor.Lib.Web.Controls.Tests.Payments;

/// <summary>Три реальные карты и DocumentSession. Вместо SQL — управляемое хранилище тестов документов.</summary>
public class SessionTests
{
    private static readonly DateOnly Day=new(2026,1,14);
    private static readonly DocumentDefinition<SwiftTransfer> Definition=PaymentDefinitions.Swift();

    private static SwiftTransfer Value()=>new()
    {
        Payer=11,Recipient=12,PayerFor=13,RecipientFor=14,PayerName="А",RecipientName="Б",PayerNumber="0001",
        PayerAccount=1,RecipientAccount=2,Currency=184,Paid=Day,Received=Day,Purpose="Проверка",Amount=120,
        Rate=1,Credit=118,LossBearer=2,Tax=20,VatCode=3
    };

    private static MemoryDocuments<T> Store<T>(DocumentDefinition<T> definition) where T:Payment
    {
        var type=definition.Map.Type;
        var meta=new DocumentTypeInfo(type,"Платёж",NumberMode.Automatic,20,false,false,false,false,0,null,Fields(type));
        return new(definition,meta,()=>Day,id=>new([..definition.Sections.Select(k=>SzRules.Section(k,id,[]))]))
            {ReadSavedValues=true};
    }

    private static async Task<DocumentSession<T>> New<T>(DocumentDefinition<T> definition,MemoryDocuments<T> store,T body) where T:Payment
    {
        var editor=new DocumentSession<T>(definition,store,await store.ReadAsync(0,default),0,store.Actor);
        var data=editor.Input with {Body=body};
        foreach(var key in definition.Sections)
        {
            var set=data.Sections.Get<Allocation>(key);
            data=data with {Sections=data.Sections.With(set.Add(new(key=="vat"?3:7,120,key=="vat"?20:null)))};
        }
        editor.Change(data);
        return editor;
    }

    /// <summary>Вторая команда во время ожидания и после потерянного ответа не выдаёт второй номер.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Busy(bool lost)
    {
        var store=Store(Definition);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BeforeWrite=()=>{entered.TrySetResult();return release.Task;};
        store.Uncertain=lost;
        var editor=await New(Definition,store,Value());
        var first=editor.ExecuteAsync(DocumentIntent.Apply,new Answers());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(editor.Busy);
        Assert.Equal(DocumentPhase.Document,editor.PendingWrite?.Phase);
        Assert.Equal(DocumentOutcome.Refused,(await editor.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        Assert.Equal((1,0,0),(store.DocumentRequests,store.CoreWrites,store.NumberCalls));
        release.SetResult();
        var result=await first;
        Assert.Equal(lost?DocumentOutcome.Unknown:DocumentOutcome.Accepted,result.Outcome);
        Assert.Equal(lost?DocumentOutcome.Unknown:DocumentOutcome.Unchanged,(await editor.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
        Assert.Equal((1,1,1,2),(store.DocumentRequests,store.CoreWrites,store.NumberCalls,store.SectionWrites));
        var read=await store.ReadAsync(1001,default);
        Assert.Equal(Value(),read.Content.Body);
        Assert.Equal(120,Assert.Single(read.Content.Sections.Get<Allocation>("budget").Rows).Data.Amount);
        Assert.Equal(20,Assert.Single(read.Content.Sections.Get<Allocation>("vat").Rows).Data.Tax);
        if(lost)
        {
            var recovered=await New(Definition,store,Value());
            recovered.BlockUncertain(editor.PendingWrite!);
            Assert.Equal(DocumentOutcome.Unknown,(await recovered.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
            Assert.Equal(1,store.CoreWrites);
        }
    }

    /// <summary>Отказ секции не публикует даже успешную первую квитанцию. Повтор завершает обе строки.</summary>
    [Theory]
    [InlineData("vat")]
    [InlineData("budget")]
    public async Task Failure(string key)
    {
        var store=Store(Definition);
        store.FailSection=key;
        var editor=await New(Definition,store,Value());
        var input=editor.Input;
        var failed=await editor.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.False(failed.Succeeded);
        Assert.Equal((0,0,0,0),(store.CoreWrites,store.SectionWrites,store.NumberCalls,editor.Source.Id));
        Assert.Same(input,editor.Input);
        store.FailSection=null;
        Assert.True((await editor.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal((1,2,1),(store.CoreWrites,store.SectionWrites,store.NumberCalls));
    }

    /// <summary>Изменения разных секций сохраняют независимость ключей и физический порядок.</summary>
    [Fact]
    public async Task Multi()
    {
        var store=Store(Definition);
        var editor=await New(Definition,store,Value());
        Assert.True((await editor.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        var input=editor.Input;
        var sets=input.Sections;
        foreach(var key in Definition.Sections)
        {
            var original=sets.Get<Allocation>(key);
            var first=original.Rows.Single();
            var split=original.Update(first.LocalId,first.Data with {Amount=60,Tax=key=="vat"?10:null}).Add(new(8,60,key=="vat"?0:null));
            sets=sets.With(split);
        }
        editor.Change(input with {Sections=sets,Body=input.Body with {Tax=10,VatCode=null}});
        Assert.True((await editor.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        input=editor.Input;
        sets=input.Sections;
        foreach(var key in Definition.Sections)
        {
            var pair=sets.Get<Allocation>(key);
            var single=pair.Remove(pair.Rows[0].LocalId).Update(pair.Rows[1].LocalId,new(8,120,key=="vat"?0:null));
            sets=sets.With(single);
        }
        editor.Change(input with {Sections=sets,Body=input.Body with {Tax=0,VatCode=8}});
        Assert.True((await editor.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        var fresh=await store.ReadAsync(editor.Source.Id,default);
        Assert.True(editor.Input.Sections.Matches(fresh.Content.Sections));
        foreach(var key in Definition.Sections)
            Assert.Equal(8,Assert.Single(fresh.Content.Sections.Get<Allocation>(key).Rows).Data.Item);
        Assert.Equal(10,store.SectionWrites);
    }

    /// <summary>Представитель выбирается отдельно от сторон и перепроверяется после диалога.</summary>
    [Theory]
    [InlineData(null,false)]
    [InlineData(202,true)]
    [InlineData(202,false)]
    public async Task Representative(int? choice,bool lost)
    {
        var store=Store(Definition);
        var editor=await New(Definition,store,Value());
        var answers=new Answers{Representative=choice};
        if(lost)answers.BeforeAnswer=()=>{if(store.CoreWrites==1)store.Signers=[new(101,"Автор")];};
        var result=await editor.ExecuteAsync(DocumentIntent.Sign,answers);
        Assert.True(result.CoreSaved);
        Assert.Equal(1,store.CoreWrites);
        Assert.Equal(1001,result.Id);
        var fresh=await store.ReadAsync(result.Id,default);
        Assert.Equal(13,fresh.Content.Body.PayerFor);
        Assert.Equal(14,fresh.Content.Body.RecipientFor);
        if(choice==null || lost)
        {
            Assert.False(result.SignatureSaved);
            Assert.Equal(0,store.SignWrites);
            Assert.False(fresh.Signs.Signed);
        }
        else
        {
            Assert.True(result.SignatureSaved);
            var signature=Assert.Single(fresh.Signs.History).Fact;
            Assert.Equal((101,202),(signature.Actor,signature.EmployeeFor));
        }
    }

    /// <summary>Окно подписи не использует допуск, отозванный после первого чтения.</summary>
    [Fact]
    public async Task Stale()
    {
        var store=Store(Definition);
        var first=await New(Definition,store,Value());
        var result=await first.ExecuteAsync(DocumentIntent.Apply,new Answers());
        var other=new DocumentSession<SwiftTransfer>(Definition,store,await store.ReadAsync(result.Id,default),result.Id,101);
        Assert.True((await first.ExecuteAsync(DocumentIntent.Finish,new Answers())).SignatureSaved);
        Assert.False((await other.ExecuteAsync(DocumentIntent.Sign,new Answers())).SignatureSaved);
        Assert.Equal(1,store.SignWrites);
        Assert.True((await store.ReadAsync(result.Id,default)).Signs.Finished);
    }

    /// <summary>Три типа проходят чтение из полного набора полей, а не из модели до сохранения.</summary>
    [Fact]
    public async Task ThreeMaps()
    {
        await Verify(PaymentDefinitions.Order(),new PaymentOrder{Paid=Day,Received=Day,PayerBankName="Банк",RecipientBankName="Банк",
            PayerBic="01",RecipientBic="02",PayerClearing="03",RecipientClearing="04"});
        await Verify(Definition,Value());
        await Verify(PaymentDefinitions.Memorial(),new MemorialOrder());
        static async Task Verify<T>(DocumentDefinition<T> definition,T body) where T:Payment
        {
            var store=Store(definition);
            var value=body with {Currency=183,Payer=11,PayerFor=11,Recipient=12,RecipientFor=12,Amount=120,Tax=20,
                VatCode=3,Rate=1,PayerName="А",RecipientName="Б",PayerAccount=1,RecipientAccount=2,
                PayerNumber="001",RecipientNumber="002",Purpose="Тест"};
            var s=await New(definition,store,value);
            var result=await s.ExecuteAsync(DocumentIntent.Apply,new Answers());
            Assert.True(result.Succeeded,result.Message);
            var fresh=await store.ReadAsync(result.Id,default);
            Assert.Equal(value,definition.Bind(fresh).Read(fresh.Values));
            Assert.Equal(DocumentOutcome.Unchanged,(await s.ExecuteAsync(DocumentIntent.Apply,new Answers())).Outcome);
            Assert.Equal((1,1),(store.CoreWrites,store.NumberCalls));
        }
    }
    // Независимый структурный снимок ПоляДокументов. Значений платежей здесь нет.
    private static ImmutableArray<DocumentFieldInfo> Fields(int type)=>type switch
    {
        2066=>[
            new(1,type,"КодЛица3",32,true,-1,Multiple:false),
            new(2,type,"КодЛица4",32,true,-1,Multiple:false),
            new(3,type,"КодСклада1",34,false,-1,Multiple:false),
            new(4,type,"КодСклада2",34,true,-1,Multiple:false),
            new(5,type,"КодРесурса1",4,true,-1,Multiple:false),
            new(7,type,"Дата3",5,true,-1,Multiple:false),
            new(8,type,"Text300_1",2,true,-1,Multiple:false),
            new(9,type,"Text300_2",2,true,-1,Multiple:false),
            new(10,type,"Text50_1",1,false,-1,Multiple:false),
            new(11,type,"Text50_2",1,false,-1,Multiple:false),
            new(12,type,"Text50_3",1,false,-1,Multiple:false),
            new(13,type,"Text50_4",1,false,-1,Multiple:false),
            new(14,type,"Text100_3",2,false,-1,Multiple:false),
            new(15,type,"Text50_5",1,false,-1,Multiple:false),
            new(16,type,"Text50_6",1,true,-1,Multiple:false),
            new(17,type,"Text50_7",1,true,-1,Multiple:false),
            new(18,type,"Text50_8",1,true,-1,Multiple:false),
            new(19,type,"Text100_4",2,true,-1,Multiple:false),
            new(22,type,"Text1000_1",2,true,-1,Multiple:false),
            new(23,type,"Money1",8,true,2,Multiple:false),
            new(24,type,"Text100_5",1,false,-1,Multiple:false),
            new(25,type,"Text100_6",1,false,-1,Multiple:false),
            new(26,type,"Text300_5",2,false,-1,Multiple:false),
            new(27,type,"Text300_6",2,false,-1,Multiple:false),
            new(50,type,"",21,false,-1,Multiple:true),
            new(451,type,"",21,false,-1,Multiple:false),
            new(452,type,"",21,false,-1,Multiple:false),
            new(494,type,"",21,false,-1,Multiple:true),
            new(578,type,"Дата2",5,true,-1,Multiple:false),
            new(666,type,"Int4",4,false,-1,Multiple:false),
            new(667,type,"Money2",8,false,-1,Multiple:false),
            new(755,type,"Text300_7",1,false,-1,Multiple:false),
            new(756,type,"Text300_3",1,false,-1,Multiple:false),
            new(757,type,"Text300_4",1,false,-1,Multiple:false),
            new(788,type,"КодЛица1",32,false,-1,Multiple:false),
            new(1048,type,"Decimal1",8,true,8,Multiple:false),
            new(1437,type,"КодДокумента",65,true,-1,Multiple:true),
            new(1444,type,"КодЛица2",32,false,-1,Multiple:false),
            new(1467,type,"КодДокумента",66,false,-1,Multiple:true),
            new(1512,type,"",21,false,-1,Multiple:false),
            new(1623,type,"",21,false,-1,Multiple:true),
            new(1626,type,"",21,false,-1,Multiple:true),
            new(1627,type,"",21,false,-1,Multiple:true),
            new(1773,type,"КодЛица5",32,false,-1,Multiple:false),
            new(1796,type,"Flag1",7,false,-1,Multiple:false),
        ],
        2259=>[
            new(458,type,"КодЛица3",32,true,-1,Multiple:false),
            new(459,type,"КодЛица4",32,true,-1,Multiple:false),
            new(460,type,"КодСклада1",34,false,-1,Multiple:false),
            new(461,type,"КодСклада2",34,false,-1,Multiple:false),
            new(462,type,"Money1",8,true,-1,Multiple:false),
            new(463,type,"",21,false,-1,Multiple:false),
            new(490,type,"",21,false,-1,Multiple:false),
            new(491,type,"КодРесурса1",10,true,-1,Multiple:false),
            new(492,type,"",21,false,-1,Multiple:true),
            new(493,type,"Text1000_1",1,true,-1,Multiple:false),
            new(670,type,"Int3",4,false,-1,Multiple:false),
            new(671,type,"Money2",8,false,-1,Multiple:false),
            new(673,type,"",21,false,-1,Multiple:true),
            new(675,type,"Дата2",3,false,-1,Multiple:false),
            new(789,type,"КодЛица1",32,false,-1,Multiple:false),
            new(908,type,"Дата3",5,false,-1,Multiple:false),
            new(909,type,"Money3",8,true,-1,Multiple:false),
            new(1438,type,"КодДокумента",65,true,-1,Multiple:true),
            new(1443,type,"КодЛица2",32,false,-1,Multiple:false),
            new(1451,type,"Text300_1",1,true,-1,Multiple:false),
            new(1452,type,"Text300_2",1,true,-1,Multiple:false),
            new(1453,type,"Text50_1",1,true,-1,Multiple:false),
            new(1454,type,"Text50_2",1,false,-1,Multiple:false),
            new(1468,type,"КодДокумента",66,false,-1,Multiple:true),
            new(1480,type,"Int1",7,false,-1,Multiple:false),
            new(1482,type,"Decimal1",8,false,-1,Multiple:false),
            new(1513,type,"",21,false,-1,Multiple:false),
            new(1628,type,"",21,false,-1,Multiple:true),
            new(1629,type,"",21,false,-1,Multiple:true),
            new(1630,type,"",21,false,-1,Multiple:true),
            new(1775,type,"КодЛица5",32,false,-1,Multiple:false),
            new(1792,type,"Text50_3",1,false,-1,Multiple:false),
            new(1793,type,"Text50_5",1,false,-1,Multiple:false),
        ],
        2339=>[
            new(774,type,"КодЛица3",32,true,-1,Multiple:false),
            new(775,type,"КодЛица4",32,true,-1,Multiple:false),
            new(776,type,"КодСклада1",34,false,-1,Multiple:false),
            new(777,type,"Money1",8,true,-1,Multiple:false),
            new(778,type,"Text1000_1",1,true,-1,Multiple:false),
            new(782,type,"КодСклада2",34,false,-1,Multiple:false),
            new(783,type,"",21,false,-1,Multiple:false),
            new(784,type,"Int1",7,false,-1,Multiple:false),
            new(785,type,"Money2",8,false,-1,Multiple:false),
            new(786,type,"",21,false,-1,Multiple:false),
            new(787,type,"КодРесурса1",10,true,-1,Multiple:false),
            new(790,type,"КодЛица1",32,false,-1,Multiple:false),
            new(1439,type,"КодДокумента",65,true,-1,Multiple:true),
            new(1445,type,"КодЛица2",32,false,-1,Multiple:false),
            new(1455,type,"Text300_1",1,true,-1,Multiple:false),
            new(1456,type,"Text300_2",1,true,-1,Multiple:false),
            new(1457,type,"Text50_1",1,false,-1,Multiple:false),
            new(1458,type,"Text50_2",1,false,-1,Multiple:false),
            new(1514,type,"",21,false,-1,Multiple:false),
            new(1794,type,"Text50_3",1,false,-1,Multiple:false),
            new(1795,type,"Text50_5",1,false,-1,Multiple:false),
            new(1804,type,"Decimal1",8,false,-1,Multiple:false),
        ],
        _=>throw new ArgumentOutOfRangeException(nameof(type))
    };
}
