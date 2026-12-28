using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using Clayzor.Lib.Web.Controls.Components.Documents;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Границы допуска, маршрутов, связей, согласия и частичного подтверждения.</summary>
public sealed class DocumentContractTests
{
    /// <summary>Ключ не угадывается, контекст пути и повторяемые чужие параметры не теряются.</summary>
    [Fact]
    public void QueryAndPermanentKey()
    {
        static Uri U(string text)=>new("https://example.test/Docs/Holiday.aspx"+text);
        foreach (var query in new[]{"","?id=0","?extra=7&extra=8","?msg=yes"}) Assert.Equal(new DocumentEntry(0,false),DocumentEntry.Parse(U(query)));
        foreach (var query in new[]{"?id=","?id=-1","?id=2147483648","?id=x","?Id=1&id=1","?id=0&prn=yes",
            "?id=3&docID=17&fieldID=51","?docID=17&fieldID=1277","?fieldID=1442&docID=17","?CopyId=0","?copydoc=no"})
            Assert.Throws<FormatException>(()=>DocumentEntry.Parse(U(query)));
        Assert.Equal(17,DocumentEntry.Parse(U("?docID=17&fieldID=51"),[51]).BasisId);
        Assert.Equal(new(7,true,Messages:true),DocumentEntry.Parse(U("?id=007&Prn=YES&Msg=yEs")));
        Assert.Equal("https://example.test/Docs/Holiday.aspx?ctx=a&ctx=b&Id=31",
            DocumentEntry.Address(U("?id=0&ctx=a&ctx=b&msg=yes"),31));
        Assert.Throws<FormatException>(()=>DocumentEntry.Address(U(""),0));
    }

    /// <summary>Проверяем длину, тип, обязательность и допустимые нескалярные реквизиты отдельно.</summary>
    [Fact]
    public void ExplicitContracts()
    {
        var fields=VacationFixture.Contract.Fields;
        var definition=VacationFixture.Definition;
        Assert.Throws<DocumentRuleException>(()=>definition.Map.Resolve(fields.SetItem(0,fields[0] with { Required=false })));
        Assert.Throws<DocumentRuleException>(()=>definition.Map.Resolve(fields.SetItem(1,fields[1] with { Size=50 })));
        Assert.Throws<DocumentRuleException>(()=>definition.Map.Resolve(fields.SetItem(0,fields[0] with { Column="Int1;DELETE" })));
        var map=new DocumentMap<VacationBody>(5,()=>new(),
            DocumentField<VacationBody>.Bind<int?>(1,"Int1",7,x=>x.Days,(x,v)=>x with { Days=v }),
            DocumentField<VacationBody>.NonScalar(2,8,FieldPurpose.Basis),
            DocumentField<VacationBody>.NonScalar(3,9,FieldPurpose.Section,true),
            DocumentField<VacationBody>.NonScalar(4,10,FieldPurpose.Computed));
        var schema=map.Resolve([new(1,5,"Int1",7,true),new(2,5,"",8,false),new(3,5,"",9,false,Multiple:true),
            new(4,5,"",10,false,Calculated:true)]);
        Assert.Equal(5,schema.Read(schema.Write(new(Days:5),DocumentValues.Empty)).Days);
        Assert.Throws<DocumentRuleException>(()=>new DocumentRegistry().Add(definition).Add(definition));
        Assert.Throws<DocumentRuleException>(()=>new DocumentRegistry().Get<VacationBody>(1));
        var raw=DocumentValues.Names.ToDictionary(x=>x,x=>DocumentValues.Empty[x]);
        raw["Text100_2"]="õ";
        var historical=DocumentValues.Read(raw);
        Assert.Equal("õ",historical["Text100_2"]);
        Assert.Throws<DocumentRuleException>(()=>historical.Bind(new()));
    }

    /// <summary>Изменения одной стороны оставляют порядок, неопределённое поле и аудит другой стороны без изменений.</summary>
    [Fact]
    public void OnlyDeclaredLinkChanges()
    {
        var a=new DocumentLink(1,10,2,70,31,9,4,new(2024,1,1),20);
        var b=a with { Id=2,FieldId=11,BasisOrder=8,ChildOrder=6 };
        var hidden=a with { Id=3,FieldId=null,BasisId=5 };
        BasisRule[] rules=[new(10,[70],false),new(11,[70,71],true)];
        var links=new DocumentLinks(31,[a,b,hidden],rules);
        var removed=links.Set(10);
        Assert.Equal(a,Assert.Single(removed.Removed));
        Assert.Contains(b,removed.Items);
        Assert.Contains(hidden,removed.Items);
        Assert.False(removed.Set(10,new BasisChoice(2,70)).Modified);
        var replacement=removed.Set(11,new BasisChoice(7,70),new BasisChoice(8,71));
        Assert.Equal(2,replacement.Removed.Count());
        Assert.Equal(2,replacement.Added.Count());
        Assert.True(replacement.Matches(links));
        Assert.False(replacement.Matches(new(31,[a,b with { ChangedBy=44 },hidden],rules)));
        Assert.False(replacement.Matches(new(31,[a,b with { ChildOrder=1 },hidden],rules)));
        Assert.Throws<DocumentRuleException>(()=>links.Set(11,new BasisChoice(8,71),new BasisChoice(8,71)));
        Assert.Throws<DocumentRuleException>(()=>links.Set(10,new BasisChoice(31,70)));
        Assert.Throws<DocumentRuleException>(()=>links.Set(10,new BasisChoice(2,71)));
        Assert.Throws<DocumentRuleException>(()=>links.Set(14,new BasisChoice(3,70)));
        Assert.Throws<DocumentRuleException>(()=>new DocumentLinks(31,[a with { ChildId=5 }]));
        Assert.Throws<DocumentRuleException>(()=>new DocumentLinks(31,[a],rules,false).Set(10));
        var basis=new DocumentTypeNode(12,7,5,6,false);
        var declared=new DocumentTypeNode(7,4,4,8,false);
        var child=new DocumentTypeNode(1,2,10,16,true);
        Assert.True(DocumentLinkDisplay.Show(basis,basis,child,[],0,true));
        Assert.False(DocumentLinkDisplay.Show(basis,declared,child,[],0,true));
        Assert.True(DocumentLinkDisplay.Show(basis,declared,child,[],1,true));
        Assert.True(DocumentLinkDisplay.Show(basis,declared,child,[declared],3,true));
        Assert.False(DocumentLinkDisplay.Show(basis,declared,child,[declared],3,false));
        Assert.False(DocumentLinkDisplay.Show(basis,declared,child with { HasForm=false },[declared],3,true));
    }

    /// <summary>Номер остаётся текстом, выдача и ручное подтверждение различаются.</summary>
    [Fact]
    public async Task NumberAndSimilarity()
    {
        var type=VacationFixture.Contract with { NumberMode=NumberMode.Manual,AllowNoNumber=true };
        var manual=new DocumentHeader(new(2027,2,1),"","000Б-5","",NumberChoice.Text);
        manual.Validate(type,null);
        var blank=manual with { Choice=NumberChoice.Without,Number="" };
        blank.Validate(type,null);
        var auto=blank with { Choice=NumberChoice.Generate };
        Assert.Throws<DocumentRuleException>(()=>auto.Validate(type,null));
        type=type with { NumberMode=NumberMode.Optional };
        auto.Validate(type,null);
        Assert.Throws<DocumentRuleException>(()=>auto.Validate(type,manual));
        Assert.Throws<DocumentRuleException>(()=>auto.Validate(type with { CanGenerate=false },null));
        Assert.Throws<DocumentRuleException>(()=>manual.Validate(VacationFixture.Contract,null));
        Assert.Throws<DocumentRuleException>(()=>blank.Validate(VacationFixture.Contract,null));
        var f=new VacationFixture();
        var store=new MemoryDocuments<VacationBody>(VacationFixture.Definition,type,()=>f.Today);
        var empty=await store.ReadAsync(0,default);
        var m=new DocumentSession<VacationBody>(VacationFixture.Definition,store,empty,0,101);
        Assert.Empty(m.Input.Sections.Items);
        m.Change(m.Input with { Header=manual,Body=VacationFixture.Example });
        Assert.Equal(DocumentOutcome.Cancelled,(await m.ExecuteAsync(DocumentIntent.Apply,new Answers { Yes=false })).Outcome);
        Assert.Equal(0,store.CoreWrites);
        Assert.True((await m.ExecuteAsync(DocumentIntent.Apply,new Answers())).Succeeded);
        Assert.Equal("000Б-5",m.Input.Header.Number);
        Assert.Equal(0,store.NumberCalls);
        var changed=m.Source.Values.With("КодЛица1",null).With("КодЛица2",null).With("КодЛица3",null);
        var snapshot=m.Source with {Archive=m.Source.Archive with { Persons=[91,11,45,111] }};
        var similarity=SimilarKey.From(snapshot,manual,changed);
        Assert.Equal("45",similarity.Persons);
        var shared=snapshot with { Archive=snapshot.Archive with { CardPersons=[45,91] } };
        Assert.Equal("45,91",SimilarKey.From(shared,manual,changed).Persons);
        Assert.Equal("2,45,99",SimilarKey.From(snapshot,manual,changed.With("КодЛица4",99)
            .With("КодЛица5",2).With("КодЛица6",99)).Persons);
        Assert.NotEqual(similarity,SimilarKey.From(snapshot,manual with { Date=manual.Date.AddDays(1) },changed));
        Assert.NotEqual(similarity,SimilarKey.From(snapshot,blank,changed));
    }

    /// <summary>Матрица запретов карточки без собственной электронной формы.</summary>
    [Theory]
    [InlineData(true,true,false)]
    [InlineData(false,true,true)]
    [InlineData(true,false,true)]
    [InlineData(false,false,true)]
    public async Task Attach(bool children,bool exported,bool expected)
    {
        var f=new VacationFixture();
        f.Store.Seed(32,description:"Старое описание",archive:ArchiveState.New with { HasChildren=children,Exported=exported });
        var m=await f.Editors.OpenAsync(32,false,default);
        Assert.Equal(expected,m.Session.Source.CanAttach);
        if (expected)
        {
            await m.SelectAsync(VacationLookup.Kind,1,default);
            await m.PeriodAsync(PeriodChange.First,new(2027,3,1),null,default);
            await m.PeriodAsync(PeriodChange.Days,null,12,default);
        }
        var result=await m.Session.ExecuteAsync(DocumentIntent.Attach,new Answers());
        Assert.Equal(expected,result.Succeeded);
        Assert.Equal(expected?1:0,f.Store.CoreWrites);
        Assert.Equal("Старое описание",m.Session.Input.Header.Description);
        Assert.Equal(32,result.Id);
    }

    /// <summary>После подтверждённой подписи отказ текста не повторяет операцию.</summary>
    [Fact]
    public async Task TextFailureAndDuplicateButton()
    {
        var f=new VacationFixture();
        var m=await f.NewAsync();
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Store.BeforeWrite=()=>gate.Task;
        f.Store.FailSignatureText=true;
        var pending=m.Session.ExecuteAsync(DocumentIntent.Sign,new Answers());
        Assert.True(m.Session.Busy);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.Sign,new Answers())).Succeeded);
        gate.SetResult();
        var result=await pending;
        Assert.True(result.Succeeded && result.SignatureSaved);
        Assert.Contains("прочитать",result.Message);
        Assert.NotNull(result.Failure);
        Assert.True(m.Session.Source.Signs.Signed);
        Assert.Equal(1,f.Store.SignWrites);
        Assert.Equal(1,f.Store.CoreWrites);
    }

    /// <summary>Ровно одна отмена или удаление формы с сохранением изображений по проверенному договору.</summary>
    [Fact]
    public async Task ConfirmedDeletion()
    {
        var f=new VacationFixture();
        f.Store.Seed(37,VacationFixture.Example,archive:new(false,false,false,true,[7],[],"Будет сохранено одно изображение."));
        var m=await f.Editors.OpenAsync(37,false,default);
        Assert.True(m.Session.CanDelete);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.DeleteForm,new Answers { Yes=false })).Succeeded);
        Assert.Equal(0,f.Store.Deletes);
        Assert.True((await m.Session.ExecuteAsync(DocumentIntent.DeleteForm,new Answers())).Succeeded);
        var fresh=await f.Store.ReadAsync(37,default);
        Assert.Equal(7,Assert.Single(fresh.Archive.Images));
        Assert.False(fresh.HasForm);
        Assert.False((await m.Session.ExecuteAsync(DocumentIntent.DeleteForm,new Answers())).Succeeded);
        Assert.Equal(1,f.Store.Deletes);
    }

    /// <summary>Независимо читаем полосу GIF от первого до последнего чёрного пикселя по независимым маскам из BarCodeHandler V4.</summary>
    [Fact]
    public void BarcodeDecodesToPeriodAndId()
    {
        const int id=1023456789;
        var bytes=DocumentBarcode.Gif(id);
        using var bitmap=SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(bytes);
        var row=Enumerable.Range(0,bitmap.Width).Select(x=>bitmap[x,20].R<128).ToArray();
        var run=new List<int>();
        var begin=Array.IndexOf(row,true);
        var end=Array.LastIndexOf(row,true);
        for (int i=begin;i<=end;)
        {
            var next=i+1;
            while (next<=end && row[next]==row[i]) next++;
            run.Add(next-i);
            i=next;
        }
        var narrow=run.Min();
        Assert.True(begin>=10*narrow && bitmap.Width-1-end>=10*narrow);
        Assert.All(run,n=>Assert.True(n==narrow || n==3*narrow));
        var codes=new Dictionary<int,char>
        {
            [0x034]='0',[0x121]='1',[0x061]='2',[0x160]='3',[0x031]='4',
            [0x130]='5',[0x070]='6',[0x025]='7',[0x124]='8',[0x064]='9',[0x184]='.',[0x094]='*'
        };
        var symbols=new List<char>();
        foreach(var symbol in run.Chunk(10))
        {
            if (symbol.Length==10) Assert.Equal(narrow,symbol[9]);
            var bits=symbol.Take(9).Aggregate(0,(n,x)=>2*n+(x>narrow ? 1 : 0));
            symbols.Add(codes[bits]);
        }
        Assert.Equal("*.1023456789*",new string(symbols.ToArray()));
    }

    /// <summary>Печать не использует название работодателя как имя согласующего.</summary>
    [Fact]
    public void PrintedNames()
    {
        VacationPrintNames names=new("Организация","Адресат","Директору","Специалист",13,"Н. Н.","Руководитель");
        Assert.Empty(names.Approval(null));
        Assert.Empty(names.Approval(13));
        Assert.Empty((names with { SupervisorPost=null }).Approval(12));
        Assert.Equal("Руководитель Н. Н.",names.Approval(12));
        Assert.Throws<ArgumentOutOfRangeException>(()=>DocumentBarcode.Gif(0));
        Assert.Equal("GIF",System.Text.Encoding.ASCII.GetString(DocumentBarcode.Gif(12),0,3));
    }
}
