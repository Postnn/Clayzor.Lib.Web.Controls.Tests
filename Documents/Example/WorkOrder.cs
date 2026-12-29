using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Inventory;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests.Documents.Example;

/// <summary>Только тестовая модель заявки на работы. Никакого типа в реальном архиве не создаётся.</summary>
public sealed record WorkOrder(string Project="",decimal? Budget=null,bool? Urgent=null);

/// <summary>Роль и лицо образуют составной бизнес-ключ. Имя отображается по справочнику.</summary>
public sealed record Assignment(int RoleId,int PersonId);

/// <summary>Сумма вычисляется по цене за единицу, количеству и скидке с однократным округлением.</summary>
public sealed record ServiceLine(int ServiceId,decimal Quantity,decimal UnitPrice,decimal Discount)
{
    /// <summary>Пределы полей проверяются до арифметики, в том числе при восстановлении.</summary>
    internal bool Valid => ValidQuantity(Quantity) && UnitPrice is >=0 and <=999999999.99m &&
        decimal.Round(UnitPrice,2)==UnitPrice && Discount is >=0 and <=100 && decimal.Round(Discount,2)==Discount;
    /// <summary>Диапазон и точность едины для ввода и итоговой проверки.</summary>
    internal static bool ValidQuantity(decimal value) => value is >0 and <=1000 && value==decimal.Round(value,3);
    /// <summary>Округляем только итог допустимой строки до копеек. Невалидная строка блокирует запись.</summary>
    public decimal Amount => Valid ? decimal.Round(Quantity*UnitPrice*(100-Discount)/100,2,MidpointRounding.AwayFromZero) : 0m;
}

/// <summary>Неизменяемая печатная строка документа-основания.</summary>
public sealed record RateLine(int Basis,string Caption,decimal Amount);

/// <summary>Собственная декларация нового типа. В основной регистрации этих кодов нет.</summary>
internal static class WorkOrderDefinition
{
    internal const int Code=910000;
    internal const string Roles="assignments";
    internal const string Services="services";
    internal const int Basis=6;
    internal static readonly DocumentTypeInfo Metadata=new(Code,"Заявка на работы",NumberMode.Automatic,0,
        false,true,false,false,0,null,
        [
            new(1,Code,"Text100_3",70,true,Size:100,Label:"Проект"),
            new(2,Code,"Money3",71,true,2,Label:"Бюджет"),
            new(3,Code,"Flag2",72,false,Label:"Срочно"),
            new(4,Code,"",73,false,Multiple:true),
            new(5,Code,"",74,false,Multiple:true),
            new(Basis,Code,"",75,false),
            new(7,Code,"",76,false,Calculated:true)
        ]);

    internal static DocumentDefinition<WorkOrder> Create(Func<DocumentSigning<WorkOrder>,string?>? restrict=null,bool multiple=false) => new(new DocumentMap<WorkOrder>(Code,()=>new(),
        DocumentField<WorkOrder>.Bind<string>(1,"Text100_3",70,x=>x.Project,(x,v)=>x with { Project=v },true,review:true),
        DocumentField<WorkOrder>.Bind<decimal?>(2,"Money3",71,x=>x.Budget,(x,v)=>x with { Budget=v },true,2,review:true),
        DocumentField<WorkOrder>.Bind<bool?>(3,"Flag2",72,x=>x.Urgent,(x,v)=>x with { Urgent=v },false,review:true),
        DocumentField<WorkOrder>.Section<Assignment>(4,73,Roles),
        DocumentField<WorkOrder>.Section<ServiceLine>(5,74,Services),
        DocumentField<WorkOrder>.NonScalar(Basis,75,FieldPurpose.Basis,multiple),
        DocumentField<WorkOrder>.Computed(7,76,input=>input.Links.Items.Any(x=>x.FieldId==Basis))))
    {
        Sections=[Roles,Services],
        Bases=[new(Basis,[900],multiple)],
        Check=Validate,
        RestrictSignature=restrict,
        RestrictSign=(input,kind)=>kind==SignatureKind.Final &&
            (input.Sections.Get<Assignment>(Roles).Rows.IsEmpty || input.Sections.Get<ServiceLine>(Services).Rows.IsEmpty)
                ? "Для завершения нужны исполнители и услуги." : null
    };

    private static IEnumerable<DocumentIssue> Validate(DocumentContent<WorkOrder> state)
    {
        if (string.IsNullOrWhiteSpace(state.Body.Project)) yield return new("project","Укажите проект.");
        if (state.Body.Budget is null or <0 || state.Body.Budget<Total(state))
            yield return new("budget","Стоимость услуг превышает бюджет.");
    }

    internal static decimal Total(DocumentContent<WorkOrder> input) =>
        input.Sections.Get<ServiceLine>(Services).Rows.Sum(x=>x.Data.Amount);

    internal static DocumentSections Initial(int parent)
    {
        var key=parent==31 ? 7 : 31;
        DocumentRow<TRow> Row<TRow>(string name,TRow data) where TRow:notnull =>
            new(Guid.NewGuid(),parent,name,key,10,data);
        return new(RoleRows(parent,parent==0 ? [] : [Row(Roles,new Assignment(2,42))]),
            ServiceRows(parent,parent==0 ? [] : [Row(Services,new ServiceLine(8,1,100.05m,10))]));
    }

    internal static DocumentSection<Assignment> RoleRows(int parent,IEnumerable<DocumentRow<Assignment>> rows) =>
        new(Roles,parent,SectionState.Complete,rows,unique:x=>$"{x.RoleId}/{x.PersonId}",
            validate:x=>x.RoleId<=0 || x.PersonId is not (42 or 51) ? "Уточните роль и лицо." : null,
            review:new("Исполнители",x=>$"роль {x.RoleId}, лицо {x.PersonId}"));

    internal static DocumentSection<ServiceLine> ServiceRows(int parent,IEnumerable<DocumentRow<ServiceLine>> rows) =>
        new(Services,parent,SectionState.Complete,rows,unique:x=>x.ServiceId.ToString(),
            validate:x=>x.ServiceId>0 && x.Valid ? null : "Проверьте услугу, количество, цену и скидку.",ordered:true,
            checkChange:x=>x is { Before.Data:var old,After.Data:var next } && old with { Quantity=next.Quantity }!=next
                ? "У сохранённой услуги разрешено менять только количество." : null,
            inputColumns:[nameof(ServiceLine.Quantity)],
            review:new("Услуги",x=>$"количество {x.Quantity}",key=>key==nameof(ServiceLine.Quantity) ? "количество" : null));

    internal static void Register(IServiceCollection services)
    {
        var definition=Create();
        services.AddSingleton(new DocumentRegistry().Add(definition));
        services.AddSingleton<IDocumentActor,ExampleEmployee>();
        services.AddSingleton(new MemoryDocuments<WorkOrder>(definition,Metadata,()=>new(2027,2,1),Initial)
        {
            Signers=[new(101,"Автор")]
        });
        services.AddSingleton<IDocumentStore<WorkOrder>>(sp=>sp.GetRequiredService<MemoryDocuments<WorkOrder>>());
        services.AddSingleton<RateSource>();
        services.AddScoped<WorkOrderReader>();
    }

    internal sealed class ExampleEmployee : IDocumentActor
    {
        /// <inheritdoc/>
        public Task<Employee> CurrentAsync(CancellationToken ct) => Task.FromResult(new Employee { Id=101,Name="Автор" });
    }
}

/// <summary>Независимая проекция. В тесте поддерживается задержанный ответ, игнорирующий отмену.</summary>
public sealed class RateSource
{
    internal Func<int,Task>? BeforeRead;
    internal int Reads;
    internal async Task<IEnumerable<RateLine>> ReadAsync(int basis,CancellationToken ct)
    {
        Reads++;
        if (BeforeRead!=null) await BeforeRead(basis);
        return [new RateLine(basis,$"Из основания {basis}",basis*10)];
    }
}
