using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверка фактических команд подбора и смены владельца.</summary>
public sealed class StoreLookupTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>Подпись, исключение выбранного и единое ограничение.</summary>
    [Theory, InlineData(-1), InlineData(-2), InlineData(1), InlineData(2)]
    public async Task Store(int group)
    {
        var row = Script.Row(("Id",8),("Name","ABC"),("Iban","XYZ"));
        using var remote = new ScriptedConnection(new([Script.Rows(row),Script.Rows(row),Script.Rows(row)]),false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        using var source = new StoreSelectDataSource(new(StoreCatalog.Store,[],[7],group,4,5, new(2026,12,21)),db,null,new(){Id=3});
        Assert.Null(await source.GetByIdAsync(7));
        Assert.Equal("ABC/XYZ",Assert.Single((await source.SearchAsync(new(){Limit=5})).Items).DisplayName);
        Assert.Equal("ABC/XYZ",(await source.GetByIdAsync(8))!.FullName);
        Assert.Equal("XYZ/ABC",Assert.Single(await source.ExpandAsync("ABC")).GetCaption());
        Trace(remote,"store"+group);
        Assert.Equal(3,remote.CommandLog.Count);
        Assert.Single(remote.CommandLog.Distinct());
        Assert.Contains("s.КодРесурса=@VirtualResource",remote.CommandLog[0]);
        Assert.Contains("s.КодСклада<0",remote.CommandLog[0]);
        Assert.All(remote.ParameterLog,p=>Assert.Equal(Math.Abs(group),p["VirtualResource"]));
        Assert.All(remote.ParameterLog,p => {
            Assert.Equal(4,p["Manager"]);
            Assert.Equal(5,p["Resource"]);
            Assert.Equal(group,p["GroupId"]);
            Assert.Equal(7,p["Selected1"]);
        });
    }

    /// <summary>Ожидание старого подразделения с возвратом к первой компании.</summary>
    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public async Task Department(int outcome)
    {
        var wait = new TaskCompletionSource<StoreOption[]>();
        var first = true;
        CancellationToken initial = default;
        StoreScope Scope(int company) => new(StoreCatalog.Department,[company],[]);
        using var source = new StoreSelectDataSource(Scope(1),(filter,_,_,_,token) =>
        {
            if (!first) return Task.FromResult(new[] { new StoreOption { Id=filter.Ids.Single()+10 } });
            first = false;
            initial = token;
            return wait.Task;
        });
        var old = source.ExpandAsync("");
        Assert.False(old.IsCompleted);
        source.Change(Scope(2));
        Assert.True(initial.IsCancellationRequested);
        Assert.Equal(12,Assert.Single(await source.ExpandAsync("")).Id);
        source.Change(Scope(1));
        if (outcome == 0) wait.SetCanceled(initial);
        if (outcome == 1) wait.SetResult([new(){Id=9}]);
        if (outcome == 2) wait.SetException(new FormatException());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
        Assert.Equal(11,(await source.GetByIdAsync(11))!.Id);
    }

    /// <summary>Документы, корни и участники. Ошибка ограничения не снимает фильтр.</summary>
    [Fact]
    public async Task Filters()
    {
        using var remote = new ScriptedConnection(new(Enumerable.Range(0,12).Select(_ => Script.Rows())),false);
        using var db = new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        Task<StoreOption[]> Read(StoreScope s,int? id=null) => StoreLookup.ReadAsync(db,db,new Employee{Id=1},s,"",id,10,default);
        await Assert.ThrowsAsync<FormatException>(()=>Read(new(StoreCatalog.Department,[],[])));
        Assert.Empty(remote.CommandLog);
        foreach (var catalog in new[]{StoreCatalog.Bank,StoreCatalog.Keeper})
        {
            var scope = new StoreScope(catalog,[],[]);
            Assert.Empty(await Read(scope));
            Assert.Empty(await Read(scope,8));
            foreach (var sql in remote.CommandLog.TakeLast(2)) Assert.Equal(catalog==StoreCatalog.Bank,sql.Contains("БИК <>"));
        }
        foreach (var ids in new[]{new[]{1},new[]{1,2}})
        foreach (var card in new int?[]{null,12})
        {
            await Read(new(StoreCatalog.Agreement,ids,[],CardType:card));
            Assert.Equal(card == null ? 1 : ids.Length, remote.ParameterLog.Last()["Required"]);
            Assert.Contains("COUNT(DISTINCT",remote.CommandLog.Last());
        }
        await Read(new(StoreCatalog.Resource,[2],[]));
        Assert.Contains("a.L<=r.L",remote.CommandLog.Last());
        await Read(new(StoreCatalog.Storage,[],[]));
        Assert.Contains("МестаХранения",remote.CommandLog.Last());
        await Read(new(StoreCatalog.Department,[7],[]));
        Assert.Contains("КодЛица IN",remote.CommandLog.Last());
        await Read(new(StoreCatalog.Type,[],[],-2));
        Assert.Contains("КорневойРесурс",remote.CommandLog.Last());
        Trace(remote,"scope");
    }

    /// <summary>Отдельные соединения, явное отсутствие отбора и отказ при ошибке ограничения.</summary>
    [Fact]
    public async Task Scope145()
    {
        using var people=new ScriptedConnection(new(Enumerable.Range(0,12).Select(_=>Script.Rows())),false);
        using var docs=new ScriptedConnection(new([Script.Rows(),Script.Rows(),Script.Rows()]),false);
        using var personDb=new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>people);
        using var docDb=new DbManager("Server=documents",new FakeSqlErrorHandler(),()=>docs);
        var actor=new Employee{Id=1};
        var agreement=new StoreScope(StoreCatalog.Agreement,[1,2],[]);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>StoreLookup.ReadAsync(personDb,null,actor,agreement,"",null,5,default));
        foreach (var catalog in new[]{StoreCatalog.Department,StoreCatalog.Resource,StoreCatalog.Agreement})
        {
            var empty=new StoreScope(catalog,[],[]);
            await Assert.ThrowsAsync<FormatException>(()=>StoreLookup.ReadAsync(personDb,docDb,actor,empty,"",null,5,default));
            await StoreLookup.ReadAsync(personDb,docDb,actor,empty with {NoDependency=true},"",null,5,default);
        }
        await StoreLookup.ReadAsync(personDb,docDb,actor,agreement,"",null,5,default);
        await StoreLookup.ReadAsync(personDb,docDb,actor,agreement with {CardType=1},"",null,5,default);
        Assert.Equal(3,docs.CommandLog.Count);
        Assert.All(docs.CommandLog,sql=>Assert.Contains("vwДокументы",sql));
        Assert.Equal(2,people.CommandLog.Count);
        var managers=new[]{4,8};
        var types=new[]{20,21};
        var scope=new StoreScope(StoreCatalog.Store,[],[],Types:types,Managers:managers);
        using var source=new StoreSelectDataSource(scope,personDb,docDb,actor);
        managers[0]=99;
        types[0]=99;
        await source.SearchAsync(new(){Limit=20});
        await source.ExpandAsync("");
        await source.GetByIdAsync(8);
        await source.GetByIdAsync(10);
        source.Change(scope with { Managers=[4,8], Types=[20,21], AddVirtual=true });
        await source.ExpandAsync("");
        Assert.All(people.ParameterLog.Skip(2),args=>Assert.Equal(4,args["Managers1"]));
        Trace(people,"people");
        Trace(docs,"docs");
    }

    private void Trace(ScriptedConnection db,string name)
    {
        for (var i=0;i<db.CommandLog.Count;i++)
            output.WriteLine("LOOKUP "+System.Text.Json.JsonSerializer.Serialize(new
            {
                name=name+"."+i,sql=db.CommandLog[i],args=db.ParameterLog[i]
            }));
    }
}
