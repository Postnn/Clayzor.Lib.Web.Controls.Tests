using System.Collections.Immutable;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using Clayzor.Lib.Entities.Inventory;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>Синтетическое содержимое отдельного процесса. Никаких подключений или изменений настроек стенда.</summary>
internal sealed class VacationFixture : TimeProvider,IDocumentActor,IVacationDirectory,IVacationCalendar,IVacationReplacements
{
    internal static readonly DocumentDefinition<VacationBody> Definition=VacationDefinition.Create();
    internal static readonly DocumentTypeInfo Contract = new(2353,"Заявление на отпуск", NumberMode.Automatic,20,
        false,false,true,true,0,null,[
            new(1277,2353,"КодСотрудника1",31,true,Label:"От работника"),
            new(1275,2353,"КодЛица1",32,true,Label:"Организация"),
            new(1276,2353,"КодЛица2",32,true,Label:"Руководителю организации"),
            new(1280,2353,"Int1",10,true,Label:"Вид отпуска"),
            new(1278,2353,"Дата2",5,true,Label:"Первый день отпуска"),
            new(1442,2353,"Int2",7,true,Label:"Продолжительность"),
            new(1279,2353,"Дата3",5,true,Label:"Последний день отпуска"),
            new(1479,2353,"КодЛица3",32,false,Label:"Лицо сотрудника")
        ]);
    private readonly Lock _gate=new();
    private readonly Dictionary<int,VacationReplacement> _rows=[];
    internal DateOnly Today=new(2027,2,1);
    internal int Role=101;
    internal bool Russian=true;
    internal bool CanReplace=true,ReadReplacements=true;
    internal int? Reject, Lose, MissingKey, LostBeforeApply;
    internal int ReplacementWrites, Attempts;
    internal Func<int,Task>? BeforeFind;
    internal Func<Task>? BeforeCalendar,BeforeVerify;

    /// <inheritdoc/>
    public async Task<Employee> VerifyAsync(CancellationToken ct)
    {
        if (BeforeVerify!=null) await BeforeVerify();
        return await CurrentAsync(ct);
    }
    internal bool HolidayFailure;
    internal readonly MemoryDocuments<VacationBody> Store;
    internal readonly VacationEditors Editors;
    internal static VacationBody Example => new(101,111,11,91,1,new(2027,3,1),10,new(2027,3,10));

    internal VacationFixture()
    {
        Store=new(Definition,Contract,()=>Today);
        Editors=new(Definition,Store,this,this,this,this,this);
        Store.Seed(31,Example,"Отпуск «Север» & <проверка>");
        Store.Seed(32);
        Store.Seed(33,Example,code:481);
        Store.Seed(34,Example with { EmployeeId=106,PersonId=116,OrganisationId=12,DirectorId=92 },"Исторические значения");
        Store.Seed(35,Example, new string('Я',450)+" <script>не исполнять</script>");
        Store.Seed(36,Example with { EmployeeId=103,PersonId=null });
    }

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow()=>new(Today.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero);

    /// <inheritdoc/>
    public Task<Employee> CurrentAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new Employee { Id=Role, Name="Тестовый сотрудник",Language=Russian?"ru":"en" });
    }

    private static VacationOption Item(int id,string name,int? person=null,string? sex=null,int? employer=null,
        int status=1,int? region=null,string? shortName=null) => new()
        { Id=id, Name=name,ShortName=shortName??name,PersonId=person,Sex=sex,EmployerId=employer,Status=status,RegionId=region };

    private static readonly VacationOption[] Workers=[
        Item(101,"Иванова Анна Викторовна",111,"Ж",11,shortName:"Иванова А. В."),
        Item(102,"Петров Пётр Сергеевич",112,"М",11,shortName:"Петров П. С."),
        Item(103,"Посменная группа",status:0),
        Item(104,"Нет должности",114),
        Item(105,"Две должности",115),
        Item(106,"Архивная запись",116,"М",11,3),
        Item(107,"Васильева Александра Константиновна с очень длинной подписью для проверки узкого окна",117,"Ж",11)
    ];

    private static readonly VacationOption[] Companies=[
        Item(11,"ООО «Север»",region:188),Item(12,"АО «Заря»",region:189),Item(13,"ООО «Без руководителя»")
    ];

    private static readonly VacationOption[] Heads=[Item(91,"Ильин Алексей Олегович"),Item(92,"Власова Елена Павловна"),
        Item(93,"Григорьев Виктор Олегович")];

    private static IEnumerable<VacationOption> Deputies() =>
        Enumerable.Range(201,25).Select(n=>Item(n,n switch
        {
            201=>"Алексеева Ирина Юрьевна",202=>"Соколов Павел Сергеевич",203=>"Беляев Алексей Юрьевич",
            _=>$"Сотрудник {n}"
        }));

    /// <inheritdoc/>
    public async Task<IReadOnlyList<VacationOption>> FindAsync(VacationFilter filter,string text,int limit,int? id,CancellationToken ct)
    {
        if (id!=null && BeforeFind!=null) await BeforeFind(id.Value);
        var all=filter.Historical;
        IEnumerable<VacationOption> candidates=filter.Lookup switch
        {
            VacationLookup.Worker=>Workers.Where(x=>all || !x.Group && x.Status<=2 &&
                (filter.Organisation==null || x.EmployerId==filter.Organisation)),
            VacationLookup.Company=>Companies.Where(x=>all || filter.Person switch
            {
                111 or 112 or 117 => x.Id==11,
                115 => x.Id is 11 or 12,
                null => filter.Director switch { 91=>x.Id==11,92 or 93=>x.Id==12,_=>true },
                _ => false
            }),
            VacationLookup.Director=>Heads.Where(x=>all || filter.Organisation switch
            {
                11=>x.Id==91 && filter.Date<new DateOnly(2030,1,1),
                12=>x.Id is 92 or 93, null=>true, _=>false
            }),
            VacationLookup.Kind=>new[]{
                Item(1,Russian?"Ежегодный основной оплачиваемый отпуск":"Annual leave",shortName:Russian?"Основной отпуск":"Annual"),
                Item(3,"Отпуск без сохранения заработной платы [по заявлению]",shortName:"За свой счёт"),
                Item(4,"Отпуск по беременности и родам",shortName:"Декрет")
            }.Where(x=>all || x.Id!=4 || filter.Sex=="Ж"),
            VacationLookup.Deputy=>Deputies(),
            _=>[]
        };
        return candidates.Where(x=>(id==null || x.Id==id) &&
            (text.Length==0 || x.Name.Contains(text,StringComparison.OrdinalIgnoreCase) || x.Id.ToString()==text))
            .Take(limit).ToArray();
    }

    /// <inheritdoc/>
    public Task<VacationChecks> CheckAsync(VacationBody body,DateOnly date,CancellationToken ct) =>
        Task.FromResult(new VacationChecks(true,true,true,body.DirectorId!=93,body.EmployeeId!=105));

    /// <inheritdoc/>
    public Task<VacationPrintNames> PrintNamesAsync(VacationBody body,DateOnly date,CancellationToken ct) =>
        Task.FromResult(new VacationPrintNames("ООО «Север»","Ильину А. О.","Директору","Специалист",92,"Власова Е. П.","Руководитель отдела"));

    /// <inheritdoc/>
    public async Task<IReadOnlyList<DateOnly>> HolidaysAsync(int region,DateOnly first,DateOnly until,CancellationToken ct)
    {
        if (BeforeCalendar!=null) await BeforeCalendar();
        if (HolidayFailure) throw new InvalidOperationException("Календарь недоступен.");
        DateOnly[] days=region==189 ? [] : [new(2027,2,23),new(2028,2,27),new(2028,2,27),new(2028,2,29)];
        return days.Where(x=>x>=first && x<until).ToArray();
    }

    /// <inheritdoc/>
    public Task<DateOnly> WorkdayAsync(int region,DateOnly from,CancellationToken ct)
    {
        if (HolidayFailure) throw new InvalidOperationException("Календарь недоступен.");
        while (from!=new DateOnly(2027,2,20) && (from.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ||
            from==new DateOnly(2028,3,2) || from==new DateOnly(2027,2,22) || from==new DateOnly(2027,2,23)))
            from=from.AddDays(1);
        return Task.FromResult(from);
    }

    /// <inheritdoc/>
    public Task<bool> CanReadAsync(CancellationToken ct) => Task.FromResult(ReadReplacements);

    /// <inheritdoc/>
    public Task<ReplacementSnapshot> ReadAsync(int actor,int documentId,int? employeeId,CancellationToken ct)
    {
        lock (_gate)
            return Task.FromResult(!ReadReplacements ? new ReplacementSnapshot(new(false,false,false),[],false) :
                new ReplacementSnapshot(new(CanReplace,CanReplace,CanReplace),
                [.._rows.Values.Where(x=>x.DocumentId==documentId).Select(x=>x with { LocalId=Guid.NewGuid() })]));
    }

    /// <inheritdoc/>
    public async Task<VacationReplacement?> ApplyAsync(DocumentSnapshot<VacationBody> owner,VacationReplacement? before,
        VacationReplacement? after,CancellationToken ct)
    {
        var current=await Store.ReadAsync(owner.Id,ct);
        if (!owner.SameVersion(current)) throw new DocumentConflictException();
        lock (_gate)
        {
            if (!CanReplace || owner.Actor!=Role) throw new DocumentRuleException("Недостаточно прав для замещения.");
            if (before!=null && (before.Id==null || !_rows.TryGetValue(before.Id.Value,out var stored) ||
                stored with { LocalId=before.LocalId }!=before))
                throw new DocumentConflictException();
            var value=after??before!;
            if (value.EmployeeId!=owner.Content.Body.EmployeeId) throw new DocumentConflictException();
            Attempts++;
            if (Attempts==LostBeforeApply) throw new DocumentWriteException("Ответ о замещении потерян.",true,new TimeoutException());
            if (Attempts==Reject) throw new DocumentRuleException("Тестовый отказ строки.");
            if (after==null && before!.First>Today)
            {
                _rows.Remove(before.Id!.Value);
                ReplacementWrites++;
                return null;
            }
            if (after==null) value=value with { Last=Today };
            value.Validate(owner.Content.Body,Today,before);
            var id=before?.Id??700+Attempts;
            var saved=value with { Id=id,DocumentId=owner.Id,Version=GetUtcNow().UtcDateTime.AddSeconds(Attempts),
                State=ReplacementState.Saved };
            _rows[id]=saved;
            ReplacementWrites++;
            if (Attempts==Lose) throw new DocumentWriteException("Ответ потерян.",true,new TimeoutException());
            return Attempts==MissingKey ? saved with { Id=null } : saved;
        }
    }

    internal async Task<VacationEditor> NewAsync()
    {
        var model=await Editors.OpenAsync(0,false,default);
        await model.SelectAsync(VacationLookup.Kind,1,default);
        await model.PeriodAsync(PeriodChange.First,new DateOnly(2027,3,1),null,default);
        await model.PeriodAsync(PeriodChange.Days,null,12,default);
        return model;
    }
}
