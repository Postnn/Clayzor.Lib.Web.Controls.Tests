using Clayzor.Lib.Entities.BProjects;
using Dapper;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Синтетическое хранилище только тестового хоста. Не имеет подключения к базе.</summary>
internal sealed class BProjectFixture : ProjectDirectory
{
    private readonly object _gate = new();
    private readonly Dictionary<int,BusinessProject> _rows = [];
    private readonly HashSet<int> _closed = [];
    private readonly List<int> _order = [];
    private int _next=200;
    internal bool Writable = true;
    internal bool FailReadsAfterWrite;
    internal int Writes;
    internal int Closed => _closed.Count;

    internal BProjectFixture() : base(null!,null!)
    {
        void Add(int id,int? parent,string name)
        {
            _rows[id]=new(){Id=id, Parent=parent, VisibleParent=parent, Name=name};
            _order.Add(id);
        }
        Add(1,null,"Альфа");
        Add(10,1,"Бета");
        Add(100,10,"Дальний");
        Add(20,1,"Север");
        Add(30,1,"Филиал");
        Add(2,null,"Европа");
        Index();
    }

    private void Index()
    {
        var n=0;
        void Walk(int? parent)
        {
            foreach(var id in _order.Where(x=>_rows[x].Parent==parent && !_closed.Contains(x)))
            {
                var left=++n;
                Walk(id);
                _rows[id]=_rows[id] with { L=left, R=++n,HasChildren=n>left+1, Match=true };
            }
        }
        Walk(null);
    }

    /// <inheritdoc />
    public override Task<ProjectRights> Rights(int actor,CancellationToken ct) =>
        Task.FromResult(new ProjectRights{ Browse=actor>0,Inspect=true, Create=Writable,Edit=Writable,Close=Writable });

    /// <inheritdoc />
    public override Task<BusinessProject[]> Read(int actor, ProjectArea area, ProjectRead mode,
        CancellationToken ct, int id=0, int[]? ids=null,string? phrase=null,bool starts=false,
        Func<DynamicParameters,string?>? treeFilter=null)
    {
        ct.ThrowIfCancellationRequested();
        if (FailReadsAfterWrite && Writes>0 && mode==ProjectRead.Selected) throw SqlExceptionFactory.Create(-2);
        lock (_gate)
        {
            var active=_rows.Values.Where(x=>!_closed.Contains(x.Id)).OrderBy(x=>x.L).ToArray();
            if(area.Roots.Any(key=>!active.Any(x=>x.Id==key))) throw new FormatException("Неизвестный корень.");
            var rows=active.Where(x=>area.Roots.Length==0 || area.Roots.Any(key=>x.L>=_rows[key].L && x.R<=_rows[key].R)).ToArray();
            rows=rows.Select(x=>x with { VisibleParent=rows.Any(p=>p.Id==x.Parent)?x.Parent:null }).ToArray();
            var hits=rows.Where(x=>mode switch
            {
                ProjectRead.Reopen=>x.VisibleParent==null || ids!.Contains(x.VisibleParent.Value) || ids.Contains(x.Id),
                ProjectRead.Level=>(x.VisibleParent??0)==id,
                ProjectRead.Selected or ProjectRead.Path=>ids!.Contains(x.Id),
                ProjectRead.Branch=>x.L>=_rows[id].L && x.R<=_rows[id].R,
                ProjectRead.Similar=>x.Name.Contains(phrase??""),
                ProjectRead.Filter=>x.Id.ToString()==phrase || (starts? x.Name.StartsWith(phrase??""):x.Name.Contains(phrase??"")),
                ProjectRead.Parents=>id==0 || x.L<_rows[id].L || x.R>_rows[id].R,
                _=>false
            }).ToArray();
            if (mode is ProjectRead.Selected or ProjectRead.Path && !ids!.ToHashSet().SetEquals(hits.Select(x=>x.Id)))
                throw new FormatException("Код недоступен.");
            var result=mode is ProjectRead.Similar or ProjectRead.Filter or ProjectRead.Path?
                rows.Where(x=>hits.Any(h=>h.L>=x.L && h.R<=x.R)):hits;
            return Task.FromResult(result.Select(x=>x with { Match=hits.Contains(x),Total=hits.Length }).ToArray());
        }
    }

    /// <inheritdoc />
    public override async Task<int> Change(int actor,ProjectArea area,ProjectChange change,CancellationToken ct)
    {
        change.Validate(await Rights(actor,ct),area);
        lock(_gate)
        {
            var row=change.Original;
            var target=change.Target;
            foreach(var item in new[]{row,target,change.DropTarget}.OfType<BusinessProject>())
                if(_closed.Contains(item.Id) || !item.Same(_rows.GetValueOrDefault(item.Id))) throw new FormatException("Конфликт.");
            var id=row?.Id??0;
            switch(change.Action)
            {
                case ProjectAction.Create:
                case ProjectAction.Copy:
                    id=++_next;
                    _rows[id]=new(){Id=id,Name=change.Name,Parent=target?.Id};
                    _order.Add(id);
                    break;
                case ProjectAction.Sort:
                    var slot=_order.IndexOf(target!.Id);
                    _order.Remove(id);
                    _order.Insert(slot,id);
                    break;
                case ProjectAction.Close:
                    var branch=_rows.Values.Where(x=>!_closed.Contains(x.Id) && x.L>=row!.L && x.R<=row.R).ToArray();
                    if(!branch.Select(x=>x.Id).ToHashSet().SetEquals(change.Branch!.Select(x=>x.Id))) throw new FormatException();
                    _closed.UnionWith(branch.Select(x=>x.Id));
                    break;
                default:
                    _rows[id]=row! with { Name=change.Name,Parent=target?.Id };
                    break;
            }
            Writes++;
            Index();
            return id;
        }
    }
}
