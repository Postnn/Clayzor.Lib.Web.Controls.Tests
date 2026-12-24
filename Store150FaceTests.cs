using System.Data;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.DBSelect.Stores;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверка подписи только фактически полученного лица и параметров процедуры.</summary>
public sealed class Store150FaceTests(ITestOutputHelper trace)
{
    /// <summary>У доступного лица с пустой кличкой отображается код.</summary>
    [Theory, InlineData(true,0),InlineData(true,1),InlineData(true,2),InlineData(false,0),InlineData(false,1),InlineData(false,2)]
    public async Task EmptyNickname(bool bank,int path)
    {
        DapperColumnMapper.Initialize();
        using var remote=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>
            {
                if(cmd.Parameters.Contains("Id") && (int)cmd.Parameters["Id"].Value! != 71) return Script.Rows();
                if (cmd.CommandType==CommandType.StoredProcedure)
                    Assert.Equal(bank?"044525777":"North",cmd.Parameters["Search"].Value);
                else Assert.Equal(bank,cmd.CommandText.Contains("БИК <>"));
                return Script.Rows(Script.Row(("КодЛица",71),("Кличка","")));
            }
        };
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        var scope=new StoreScope(bank?StoreCatalog.Bank:StoreCatalog.Keeper,[],[]);
        using var source=new StoreSelectDataSource(scope,db,null,new(){Id=54});
        var item=path switch
        {
            0=>Assert.Single((await source.SearchAsync(new(){SearchText=bank?"044525777":"North",Limit=5})).Items),
            1=>Assert.Single((await source.ExpandPageAsync("")).Items),
            _=>Assert.IsType<StoreOption>(await source.GetByIdAsync(71))
        };
        Assert.Equal(71,item.Id);
        Assert.Equal("#71",item.DisplayName);
        Assert.Equal("#71",item.FullName);
        Assert.Null(await source.GetByIdAsync(912));
        source.Change(scope with {Selected=[71]});
        var before=remote.CommandLog.Count;
        Assert.Null(await source.GetByIdAsync(71));
        Assert.Equal(before,remote.CommandLog.Count);
        Assert.Equal(new string('_',21),new StoreOption{Id=94}.FullName);
    }

    /// <summary>Различает маски и наблюдаемое значение HowSearch. Сама процедура не исполняется.</summary>
    [Theory, InlineData(true),InlineData(false)]
    public async Task Mask(bool bank)
    {
        DapperColumnMapper.Initialize();
        var rows=new[]{(71,"North","044525777"),(72,"TrueNorth","990445999")};
        using var remote=new ScriptedConnection(new(),false){ Respond=cmd=>
        {
            Assert.Equal(CommandType.StoredProcedure,cmd.CommandType);
            Assert.Equal(SQLQueries.SP_Лица_Поиск,cmd.CommandText);
            var p=cmd.Parameters;
            Assert.Equal(1,p["PersonHowSearch"].Value);
            Assert.Equal(bank?3:1,p["PersonWhereSearch"].Value);
            Assert.Equal(bank?4:0,p["PersonType"].Value);
            Assert.Equal(1001,p["PersonSelectTop"].Value);
            var term=(string)p["Search"].Value!;
            var prefix=rows.Where(x=>x.Item2.StartsWith(term)||bank&&x.Item3.StartsWith(term)).Select(x=>x.Item1);
            var inside=rows.Where(x=>x.Item2.Contains(term)||bank&&x.Item3.Contains(term)).ToArray();
            trace.WriteLine($"{cmd.CommandText} {term} where={p["PersonWhereSearch"].Value} type={p["PersonType"].Value} how=1 top=1001 prefix={string.Join(",",prefix)} contains={string.Join(",",inside.Select(x=>x.Item1))}");
            Assert.Equal(term=="North"||bank ? new[]{71} : [],prefix.ToArray());
            return Script.Rows(inside.Select(x=>Script.Row(("КодЛица",x.Item1),("Кличка",x.Item2))).ToArray());
        }};
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        using var source=new StoreSelectDataSource(new(bank?StoreCatalog.Bank:StoreCatalog.Keeper,[],Enumerable.Range(100,500).ToArray()),db,null,new(){Id=54});
        foreach(var term in new[]{"North","0445"})
        {
            var result=await source.ExpandPageAsync(term);
            Assert.Equal(bank||term=="North"?new[]{"North","TrueNorth"}:[],result.Items.Select(x=>x.DisplayName));
        }
    }
}
