using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Kesco.App.Web.Stores.Services;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Команды всех страниц для проверки связей в независимой модели verify_related.py.</summary>
public sealed class StoreR5RelatedTests(ITestOutputHelper trace)
{
    /// <summary>У подписи и подстановки один владелец, последний ключ — ID склада.</summary>
    [Theory,InlineData("МестоХранения","КодМестаХранения"),InlineData("Хранитель","КодХранителя"),
        InlineData("Распорядитель","КодРаспорядителя"),
        InlineData("ПодразделениеРаспорядителя","КодПодразделенияРаспорядителя")]
    public async Task KeyOwner(string field,string foreignKey)
    {
        using var remote=new ScriptedConnection(new(),false){ Respond=_=>Script.Rows() };
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        foreach (var direction in new[]{"ASC","DESC"})
        foreach (var size in new[]{1,2})
        {
            var url="http://localhost/Search?StoreSrchSort="+Uri.EscapeDataString(field+" "+direction)+"&StoreSrchResults="+size;
            var entry=StoreSearchEntry.Parse(new Uri(url));
            Assert.Equal(field+" "+direction,entry.Filter.Sort);
            Assert.Equal(size,entry.PageSize);
            for (var page=1; page<=12/size; page++)
            {
                await StoreDirectoryRow.ReadAsync(db,new Employee{Id=54},entry.Search,page,entry.PageSize,
                    entry.Excluded,entry.Kind,entry.Types,default,entry.Filter);
                var sql=remote.CommandLog.Last();
                var args=remote.ParameterLog.Last();
                Assert.Contains($"=s.{foreignKey}))",sql);
                Assert.Contains($"WHEN s.{foreignKey} IS NOT NULL",sql);
                Assert.Contains($"CONVERT(nvarchar(11),s.{foreignKey}) END) {direction}, КодСклада)",sql);
                Assert.Equal((long)(page-1)*size+1,args["Start"]);
                Assert.Equal((long)page*size,args["Finish"]);
                trace.WriteLine("FK5 "+JsonSerializer.Serialize(new{field,direction,size,page,sql,args}));
            }
        }
        Assert.Equal(36,remote.CommandLog.Count);
    }
}
