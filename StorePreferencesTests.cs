using Clayzor.Lib.Entities.Stores;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Личные настройки без изменения рабочей БД.</summary>
public sealed class StorePreferencesTests
{
    private sealed class Memory : IStorePreferences
    {
        internal readonly Dictionary<(StoreOwner,string),string> Rows = [];
        internal int Writes;
        internal TaskCompletionSource<IReadOnlyDictionary<string,string>>? Delay;
        public Task<IReadOnlyDictionary<string,string>> LoadAsync(StoreOwner owner, CancellationToken token)
        {
            if (Delay is {} wait) { Delay = null; return wait.Task; }
            var result = new Dictionary<string,string> { ["StoreSrchFields"]="Valid", ["StoreSrchText"]="default" };
            foreach (var row in Rows.Where(x => x.Key.Item1 == owner)) result[row.Key.Item2] = row.Value;
            return Task.FromResult<IReadOnlyDictionary<string,string>>(result);
        }
        public Task SaveAsync(StoreOwner owner, string key, string value, CancellationToken token)
        {
            Writes++;
            Rows[(owner,key)] = value;
            return Task.CompletedTask;
        }
    }

    /// <summary>Два сотрудника с двумя CLID, пустое значение и разовое окно.</summary>
    [Fact]
    public async Task Isolation()
    {
        var data = new Memory();
        var session = new StorePreferenceSession(data);
        StoreOwner[] owners = [new(1,1,false),new(1,2,false),new(2,1,false),new(2,2,false)];
        foreach (var owner in owners)
        {
            var count = data.Writes;
            await session.OpenAsync(owner);
            Assert.Equal(count, data.Writes);
            Assert.Equal("default",session.Values["StoreSrchText"]);
            session.Edit("StoreSrchText", owner == owners[0] ? "" : owner.ToString());
            session.Edit("StoreSrchWndTop","1");
            session.Edit("StoreSrchSort","От ASC, IBAN DESC, По ASC, Склад ASC, Филиал ASC");
            await session.PageCloseAsync();
            await session.PageCloseAsync();
            Assert.Equal(count+2,data.Writes);
            await session.OpenAsync(owner with { Selection = true });
            Assert.Equal("Valid",Assert.Single(session.Values).Value);
            session.Edit("StoreSrchText","разово");
            await session.PageCloseAsync();
            Assert.Equal(count+2,data.Writes);
        }
        foreach (var owner in owners)
        {
            await session.OpenAsync(owner);
            Assert.Equal(owner == owners[0] ? "" : owner.ToString(),session.Values["StoreSrchText"]);
            Assert.Equal("От ASC, IBAN DESC, По ASC, Склад ASC",session.Values["StoreSrchSort"]);
        }
    }

    /// <summary>Возврат к прежнему CLID не восстанавливает старую ревизию.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task Late(bool error)
    {
        var data = new Memory();
        var wait = data.Delay = new();
        var session = new StorePreferenceSession(data);
        var first = session.OpenAsync(new(1,1,false));
        Assert.False(first.IsCompleted);
        session.Edit("StoreSrchText","лишнее");
        await session.OpenAsync(new(1,2,false));
        await session.OpenAsync(new(1,1,false));
        if (error) wait.SetException(new FormatException());
        else wait.SetResult(new Dictionary<string,string>{{"StoreSrchText","старое"}});
        Assert.False(await first);
        Assert.Equal("default",session.Values["StoreSrchText"]);
        session.Edit("StoreSrchResults","5");
        await session.PageCloseAsync();
        Assert.Equal(1,data.Writes);
    }

    /// <summary>Отдельные границы хранения и представления.</summary>
    [Fact]
    public void Modes()
    {
        foreach (var n in Enumerable.Range(1,4).Concat(Enumerable.Range(11,14)).Append(10021).Append(777))
        {
            var raw = StorePreferenceSession.Decode(n,n>4);
            Assert.Equal(n switch { 10021=>10010, 777=>777, <=4=>n-1, _=>n-11 },raw);
            Assert.Equal(n, StorePreferenceSession.Encode(raw,n>4));
        }
        Assert.Equal("",StorePreferenceSession.Sort("bad DESC"));
    }

    /// <summary>Ожидание записи и потеря подтверждения не приводят к повторному INSERT.</summary>
    [Fact]
    public async Task UnknownOutcome()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var remote = new ScriptedConnection(new([Script.Rows(),Script.Rows(Script.Row(("КодСотрудника",1))),new ScriptEntry
        {
            Started=started, Release=release, Exception=SqlExceptionFactory.Create(547,"fixture")
        }]),false);
        using var db = new Clayzor.Lib.DALC.DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>remote);
        var session = new StorePreferenceSession(new StorePreferences(db,new(){Id=1},()=>Task.FromResult<string?>("fixture")));
        await session.OpenAsync(new(1,7,false));
        session.Edit("StoreSrchSort","Склады.Склад ASC, По DESC");
        var saving = session.PageCloseAsync();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await session.PageCloseAsync();
            Assert.Equal(3,remote.CommandLog.Count);
            Assert.Single(remote.CommandLog,x=>x.Contains("INSERT"));
        }
        finally { release.TrySetResult(); }
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>saving);
        await session.PageCloseAsync();
        Assert.Equal(3,remote.CommandLog.Count);
        Assert.Single(remote.CommandLog,x=>x.Contains("INSERT"));
        Assert.Equal("Склад ASC, По DESC",remote.ParameterLog.Last()["Value"]);
    }
}
