using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Контракт подбора лиц Stores. Процедура замещена изолированной таблицей.</summary>
public sealed class Store150BankTests
{
    /// <summary>Поиск по тексту передаёт маски V4. Проверка ID от текста не зависит.</summary>
    [Theory,InlineData(true),InlineData(false)]
    public async Task Requisites(bool bank)
    {
        DapperColumnMapper.Initialize();
        (int Id,string Name,string Bic,string Swift)[] rows=[
            (71,"North","044525777",""),(72,"East","","TESTXX77"),(73,"South","",""),(74,"West","001","ABCD")];
        using var remote=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>
            {
                var a=cmd.Parameters;
                var procedure=cmd.CommandType==CommandType.StoredProcedure;
                if(procedure)
                {
                    Assert.Equal(SQLQueries.SP_Лица_Поиск,cmd.CommandText);
                    Assert.Equal(bank?3:1,a["PersonWhereSearch"].Value);
                    Assert.Equal(bank?4:0,a["PersonType"].Value);
                }
                var byId=a.Contains("Id");
                if(byId)
                {
                    Assert.False(a.Contains("Search"));
                    Assert.Equal(bank,cmd.CommandText.Contains("БИК <>"));
                }
                var term=byId?"":(string)a[procedure?"Search":"SearchWord0"].Value!;
                var match=rows.Where(x=>(!bank||x.Bic!=""||x.Swift!="") &&
                    (byId ? x.Id==(int)a["Id"].Value! :
                    x.Name.Contains(term)||(procedure&&bank&&(x.Bic==term||x.Swift==term))));
                return Script.Rows(match.Select(x=>Script.Row(("КодЛица",x.Id),("Кличка",x.Name))).ToArray());
            }
        };
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        var scope=new StoreScope(bank?StoreCatalog.Bank:StoreCatalog.Keeper,[],[]);
        using var source=new StoreSelectDataSource(scope,db,null,new(){Id=54});
        foreach(var (term,id) in new[]{("044525777",71),("TESTXX77",72),("West",74),("South",73)})
        {
            int[] expected=(bank?id!=73:id>=73)?[id]:[];
            Assert.Equal(expected,(await source.SearchAsync(new(){SearchText=term,Limit=500})).Items.Select(x=>x.Id));
            Assert.Equal(expected,(await source.ExpandPageAsync(term)).Items.Select(x=>x.Id));
            Assert.All(remote.CommandLog.TakeLast(2),sql=>Assert.Equal(SQLQueries.SP_Лица_Поиск,sql));
        }
        Assert.Equal("North",(await source.GetByIdAsync(71))!.DisplayName);
        Assert.Equal(bank,await source.GetByIdAsync(73)==null);
        source.Change(scope with {Selected=[74]});
        Assert.Empty((await source.ExpandPageAsync("West")).Items);
        Assert.Empty((await source.SearchAsync(new(){SearchText="West",Limit=1})).Items);
        Assert.Null(await source.GetByIdAsync(74));
    }

    /// <summary>Исключения до ограничения результата, включая контрольную строку.</summary>
    [Fact]
    public async Task ExcludeBeforeTake()
    {
        DapperColumnMapper.Initialize();
        using var remote=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            var top=(int)cmd.Parameters[cmd.Parameters.Contains("PersonSelectTop")?"PersonSelectTop":"LimitPlusOne"].Value!;
            return Script.Rows(Enumerable.Range(1,top).Select(i=>Script.Row(("КодЛица",i),("Кличка","North"+i))).ToArray());
        }};
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        using var source=new StoreSelectDataSource(new(StoreCatalog.Bank,[],[1,2,3]),db,null,new(){Id=54});
        var result=await source.SearchAsync(new(){SearchText="North",Limit=500});
        Assert.True(result.HasMore);
        Assert.Equal(Enumerable.Range(4,500),result.Items.Select(x=>x.Id));
    }
}
