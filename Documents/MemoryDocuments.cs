using System.Collections.Immutable;
using Clayzor.Lib.Entities.Documents;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Только для изолированных испытаний. Каждый экземпляр хранит свой набор документов.</summary>
internal sealed class MemoryDocuments<T>(DocumentDefinition<T> definition,DocumentTypeInfo type,Func<DateOnly> today,
    Func<int,DocumentSections>? sections=null) : IDocumentStore<T> where T:class
{
    private readonly Dictionary<int,DocumentSnapshot<T>> _records=[];
    private readonly Lock _lock=new();
    private int _next=1000;
    private int _signId=200;
    private int _rowId=80;
    private long _time;
    internal int Actor=101;
    internal int DocumentRequests,SignatureRequests;
    // Для типов с метаданными ввода, не хранящимися в физических полях, имитируем перечитывание тела из архива.
    internal bool ReadSavedValues;
    internal int CoreWrites,NumberCalls,SignWrites,DescriptionWrites,Deletes,Reads,SectionWrites;
    internal int? DuplicateTarget;
    internal bool FailSignatureText,FailAfterFinance;
    internal int FinanceStarted,FinanceCommitted;
    internal bool Uncertain,FailReadAfterWrite,RejectNext,FailNextRead,ForbidDelete,FailAccessProbe;
    internal string? FailSection;
    internal bool Permit=true,PermitDescription=true,PermitRevoke=true;
    internal short? Grant=1;
    internal SigningPerson[] Signers=[new(101,"Иванова А. В."),new(202,"Соколов П. С.")];
    internal FinancialEffect Effect=FinancialEffect.None;
    internal Func<Task>? BeforeWrite,BeforeRead;
    internal int? HiddenId;

    private DateTime Stamp() => new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(++_time);

    private DocumentSignatures Signs(int id,IEnumerable<DocumentSignature> entries)
    {
        if (id==0) return DocumentSignatures.Empty;
        var rows=entries.Select(x=>x with { Removable=PermitRevoke && x.Fact.Id>0 }).ToArray();
        return new(id,Grant,new Dictionary<short,SignAccess>
        {
            [-1]=SignAccess.None,[0]=SignAccess.Ordinary,[1]=SignAccess.Ordinary|SignAccess.Final
        },rows,rows.Where(x=>x.Fact.Id>0).Select(x=>x.Fact),Signers,Permit,PermitRevoke);
    }

    private DocumentSnapshot<T> Fresh(int id)
    {
        if (id==HiddenId || Actor<=0) throw new DocumentRuleException("Эта карточка недоступна.",true,id);
        DocumentSnapshot<T> value;
        if (id==0)
        {
            var empty=DocumentValues.Empty;
            var header=new DocumentHeader(today(),"","","",type.NumberMode==NumberMode.Automatic?
                NumberChoice.Generate:NumberChoice.Without);
            value=new(0,Actor,type,new(null,null,null),ArchiveState.New,empty,
                new(header,definition.Map.Resolve(type.Fields).Read(empty),new(0,[],definition.Bases),
                    sections?.Invoke(0)??DocumentSections.None),DocumentSignatures.Empty,DocumentRights.ReadOnly);
        }
        else value=_records.GetValueOrDefault(id)??throw new DocumentRuleException("Заявление не найдено.");
        var result=value with
        {
            Actor=Actor, Signs=Signs(id,value.Signs.History),
            Rights=new(Permit,Permit,Permit,Permit && PermitDescription,!ForbidDelete && Permit,Permit)
        };
        result.Require(type.Code,id,Actor);
        return result;
    }

    internal DocumentSnapshot<T> Seed(int id,T? body=null,string description="",DocumentSections? initial=null,
        DocumentLinks? links=null,ArchiveState? archive=null,int? code=null)
    {
        lock (_lock)
        {
            var empty=Fresh(0);
            var header=empty.Content.Header with { Number=$"Т-{id}",Choice=NumberChoice.Text,Description=description };
            var model=body??empty.Content.Body;
            return _records[id]=empty with
            {
                Id=id, Type=type with { Code=code??type.Code },
                Archive=archive??(ArchiveState.New with { ImagesComplete=false }),
                Content=new(header,model,links??new(id,[],definition.Bases),initial??sections?.Invoke(id)??DocumentSections.None),
                Values=definition.Map.Resolve(type.Fields).Write(model,empty.Values),
                Audit=new(Stamp(),body==null?null:Stamp(),Actor,"Тестовый сотрудник"),
                Signs=Signs(id,[])
            };
        }
    }

    internal void Mutate(int id,Func<DocumentSnapshot<T>,DocumentSnapshot<T>> change)
    {
        lock(_lock) _records[id]=change(_records[id]);
    }

    /// <inheritdoc/>
    public Task<bool?> PresenceAsync(DocumentSnapshot<T> original,CancellationToken ct)
    {
        lock (_lock)
        {
            if (FailAccessProbe) { FailAccessProbe=false; throw new TimeoutException(); }
            var current=Fresh(original.Id);
            return Task.FromResult<bool?>(current.Actor==original.Actor ? current.Editable : null);
        }
    }

    /// <inheritdoc/>
    public async Task<DocumentSnapshot<T>> ReadAsync(int id,CancellationToken ct)
    {
        var wait=BeforeRead;
        if (wait!=null) await wait();
        lock (_lock)
        {
            Reads++;
            if (FailNextRead) { FailNextRead=false; throw new DocumentRuleException("Тестовый отказ чтения."); }
            return Fresh(id);
        }
    }

    private ImmutableArray<SimilarCard> Matches(SimilarKey key)
    {
        if (DuplicateTarget is not int id || key.Id==id) return [];
        var row=Fresh(id);
        return [new(id,row.Content.Header.Caption(type,false),row.CanAttach,row.Audit.HeaderUtc!.Value)];
    }

    /// <inheritdoc/>
    public Task<ImmutableArray<SimilarCard>> FindSimilarAsync(SimilarKey key,CancellationToken ct)
    {
        lock(_lock) return Task.FromResult(Matches(key));
    }

    /// <inheritdoc/>
    public async Task<DocumentSnapshot<T>> WriteAsync(DocumentWrite<T> command,CancellationToken ct)
    {
        Interlocked.Increment(ref DocumentRequests);
        var wait=BeforeWrite;
        if (wait!=null) await wait();
        lock (_lock)
        {
            var fresh=Fresh(command.Original.Id);
            var input=command.Verify(fresh,definition);
            if (command.Similarity!=null && !command.Candidates.SequenceEqual(Matches(command.Similarity)))
                throw new DocumentConflictException();
            if (RejectNext) { RejectNext=false; throw new DocumentRuleException("Запись отклонена."); }
            var id=fresh.Id==0?_next+1:fresh.Id;
            var header=input.Header;
            var number=header.Choice==NumberChoice.Generate;
            if (number) header=header with { Number=(NumberCalls+1).ToString("0000"),Choice=NumberChoice.Text };
            List<RowReceipt> receipts=[];
            var count=0;
            foreach(var section in input.Sections.Items)
            {
                if (!section.Modified) continue;
                if (FailSection==section.Key) throw new DocumentRuleException("Отказ второй секции.");
                foreach (var change in section.Changes)
                {
                    if (change.Owner!=fresh.Id || change.Section!=section.Key)
                        throw new DocumentRuleException("Строка не принадлежит документу.");
                    if (!change.Deleted) receipts.Add(new(section.Key,change.LocalId,change.Key??++_rowId,++_time));
                    count++;
                }
            }
            var accepted=input.Sections.Accept(id,receipts);
            var links=new DocumentLinks(id,input.Links.Items.Select(x=>x.Id!=0?x:
                x with { ChildId=id,Id=++_rowId,ChangedBy=Actor,ChangedAt=Stamp() }),definition.Bases);
            var result=fresh with
            {
                Id=id,Content=input with { Header=header,Links=links,Sections=accepted,
                    Body=ReadSavedValues?definition.Map.Resolve(type.Fields).Read(command.Values):input.Body },
                Values=command.Values,Signs=Signs(id,fresh.Signs.History),
                Audit=command.SaveHeader ? new(Stamp(),Stamp(),Actor,"Тестовый сотрудник") : fresh.Audit
            };
            _records[id]=result;
            if (fresh.Id==0) _next=id;
            if (number) NumberCalls++;
            if (command.SaveHeader) CoreWrites++;
            SectionWrites+=count;
            if (Uncertain) throw new DocumentWriteException("Ответ потерян.",true,new TimeoutException());
            if (FailReadAfterWrite) { FailReadAfterWrite=false; FailNextRead=true; }
            return result;
        }
    }

    /// <inheritdoc/>
    public Task<DocumentSnapshot<T>> DescribeAsync(DocumentSnapshot<T> original,string text,CancellationToken ct)
    {
        lock (_lock)
        {
            var current=Fresh(original.Id);
            if (!original.SameVersion(current)) throw new DocumentConflictException();
            if (!current.HasForm || !current.Rights.Description || text.Length>500)
                throw new DocumentRuleException("Описание недоступно.");
            if (RejectNext) { RejectNext=false; throw new DocumentRuleException("Описание не принято."); }
            DescriptionWrites++;
            return Task.FromResult(_records[original.Id]=current with
            {
                Content=current.Content with { Header=current.Content.Header with { Description=text } },
                Audit=current.Audit with { HeaderUtc=Stamp() }
            });
        }
    }

    /// <inheritdoc/>
    public bool CanVerifyFinancialEffects => true;

    /// <inheritdoc/>
    public Task<FinancialEffect> ReadEffectAsync(DocumentSnapshot<T> original,CancellationToken ct) => Task.FromResult(Effect);

    /// <inheritdoc/>
    public Task<DocumentSnapshot<T>> ChangeSignatureAsync(SignatureWrite<T> command,CancellationToken ct)
    {
        Interlocked.Increment(ref SignatureRequests);
        lock (_lock)
        {
            var current=Fresh(command.Original.Id);
            command.Verify(current,definition,command.RemoveId!=null && command.Kind==SignatureKind.Final ? Effect : FinancialEffect.None);
            if (RejectNext) { RejectNext=false; throw new DocumentRuleException("Подпись не принята."); }
            var finance=command.RemoveId!=null && command.Kind==SignatureKind.Final && !Effect.Transactions.IsEmpty;
            if (finance)
            {
                FinanceStarted++;
                if (FailAfterFinance)
                    throw new DocumentWriteException("Откат после первой команды.",false,new InvalidOperationException());
            }
            var rows=current.Signs.History;
            if (command.RemoveId is int sign)
                rows=rows.Remove(current.Signs.RequireRemoval(current.Id,sign));
            else
            {
                var person=Signers.Single(x=>x.Id==command.EmployeeFor);
                rows=rows.Add(new(new(++_signId,current.Id,null,Actor,person.Id,Stamp(),command.Kind),
                    command.Kind==SignatureKind.Final?"Работа завершена":"Подписал",Signers.FirstOrDefault(x=>x.Id==Actor)?.Name??"Автор",person.Name,false));
            }
            var signed=Signs(current.Id,rows);
            current.Signs.ConfirmChange(signed,Actor,command.EmployeeFor,command.Kind,command.RemoveId);
            _records[current.Id]=current with { Signs=signed };
            if (finance) { FinanceCommitted++; Effect=FinancialEffect.None; }
            SignWrites++;
            if (Uncertain) throw new DocumentWriteException("Ответ потерян.",true,new TimeoutException());
            return Task.FromResult(_records[current.Id]);
        }
    }

    internal Func<Task<string?>>? SignatureDelay;

    /// <inheritdoc/>
    public Task<string?> SignatureTextAsync(DocumentSnapshot<T> signed,SignatureKind kind,CancellationToken ct) =>
        SignatureDelay!=null ? SignatureDelay() : FailSignatureText ? throw new InvalidOperationException("Ошибка чтения шаблона") : Task.FromResult<string?>(null);

    /// <inheritdoc/>
    public Task DeleteFormAsync(DocumentSnapshot<T> original,CancellationToken ct)
    {
        lock (_lock)
        {
            var current=Fresh(original.Id);
            if (!original.SameVersion(current) || !current.HasForm || current.Signs.Signed ||
                !current.Rights.Delete || !current.Archive.ImagesComplete || current.Archive.VerifiedDeletionEffect==null)
                throw new DocumentConflictException();
            _records[current.Id]=current with { Audit=current.Audit with { BodyUtc=null },Values=DocumentValues.Empty,
                Content=current.Content with { Body=definition.Map.Resolve(type.Fields).Read(DocumentValues.Empty) } };
            Deletes++;
            return Task.CompletedTask;
        }
    }
}

internal sealed class Answers : IDocumentQuestions
{
    internal bool Yes=true;
    internal int? Choose=0;
    internal int? Representative=101;
    internal int Prompts;
    internal Action? BeforeAnswer;
    /// <inheritdoc/>
    public Task<bool> ConfirmAsync(string title,string text,CancellationToken ct)
    {
        Prompts++;
        BeforeAnswer?.Invoke();
        return Task.FromResult(Yes);
    }
    /// <inheritdoc/>
    public Task<int?> ChooseSimilarAsync(ImmutableArray<SimilarCard> candidates,CancellationToken ct)
    {
        BeforeAnswer?.Invoke();
        return Task.FromResult(Choose);
    }
    /// <inheritdoc/>
    public Task<int?> ChooseRepresentativeAsync(ImmutableArray<SigningPerson> candidates,CancellationToken ct)
    {
        BeforeAnswer?.Invoke();
        return Task.FromResult(Representative);
    }
}
