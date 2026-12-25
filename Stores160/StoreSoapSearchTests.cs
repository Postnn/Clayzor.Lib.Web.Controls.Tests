using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Фактические команды после Dapper для verify_search.py.</summary>
public sealed class StoreSoapSearchTests(ITestOutputHelper trace)
{
    /// <summary>Одинаковые данные для сервиса и контрольного запроса интерфейса.</summary>
    [Fact]
    public async Task Commands()
    {
        using var remote=new ScriptedConnection(new(),false){Respond=_=>Script.Rows()};
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        var actor=new Employee{Id=54};
        void Capture(string tag)=>trace.WriteLine("S19 "+JsonSerializer.Serialize(new{tag,sql=remote.CommandLog.Last(),args=remote.ParameterLog.Last()}));
        foreach(var (tag,text,filter) in new (string,string?,string?)[]
        {
            ("zero","absent",null),("one","AX",null),("two","Dock",null),("nickname","North",null),
            ("ordered","  Dock    North  ",null),("reverse","North Dock",null),("empty","",null),("null",null,null),
            ("emptyKeeper","West",""),("missingKeeper","East",null),("nullName","NullName",null),
            ("all","Dock","StoreKeeper=7&STOREMANAGER=9&StoreResource=4&storetype=1,2&STOREEXCEPT=102"),
            ("duplicate","Dock","storekeeper=7&StoreKeeper=7&storetype=1,1,2&STORETYPE=2,3"),
            ("disjoint","Dock","storetype=1&storetype=2"),("except","Dock","storeexcept=101&StoreExcept=102"),
            ("manager","Dock","storemanager=10"),("resource","Dock","storeresource=5"),
            ("literal","O'Brien",null)
        })
        {
            await StoreSoapSearch.FindAsync(db,actor,text,filter,default);
            Assert.DoesNotContain("O'Brien",remote.CommandLog.Last());
            Capture(tag);
        }
        await StoreDirectoryRow.ReadAsync(db,actor,"North",1,50,[],null,[],default,
            new StoreFilter(Text:new StoreText(11,"North")));
        Capture("ui");
    }

    /// <summary>Ни один испорченный фильтр не превращается в запрос без ограничения.</summary>
    [Fact]
    public async Task Invalid()
    {
        using var remote=new ScriptedConnection(new(),false);
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        Task<int[]> Find(string filter)=>StoreSoapSearch.FindAsync(db,new(){Id=54},"",filter,default);
        foreach(var p in new[]{"storekeeper","storekeeper=","storemanager=1=2","storetype=1,,2","storetype=1,",
            "storeactual=2","storeexcept=0","storeexcept=1,2","storekeeper=1 OR 1=1","storeresource=-1",
            "StoreManager=2&storemanager=3","storetype=2147483648","unknown=1","storekeeper=7&"})
            await Assert.ThrowsAsync<FormatException>(()=>Find(p));
        foreach(var actual in new[]{"0&storeactual=1","1&storeactual=0"})
            await Assert.ThrowsAsync<FormatException>(()=>Find("StoreActual="+actual));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>StoreSoapSearch.FindAsync(db,new(),"",null,default));
        Assert.Empty(remote.CommandLog);
    }
}
