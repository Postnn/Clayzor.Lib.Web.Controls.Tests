using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Xunit.Abstractions;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Команды для независимой проверки области доступа в verify_scope.py.</summary>
public sealed class StoreScopeCommands(ITestOutputHelper trace)
{
    /// <summary>Только синтетические параметры.</summary>
    [Fact]
    public async Task Capture()
    {
        using var remote=new ScriptedConnection(new([Script.Rows(),Script.Rows(Script.Row(("Id",7))),
            Script.Rows(),Script.Rows()]),false);
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        await StoreWrite.ReportsAsync(db,StoreWriteTests.Card,default);
        await StoreRequisites.ReadAsync(db,new(){Id=54},7,new(2028,2,29),default);
        Assert.Equal(4,remote.CommandLog.Count);
        for(int i=0;i<4;i++) trace.WriteLine("S158 "+JsonSerializer.Serialize(new{sql=remote.CommandLog[i],args=remote.ParameterLog[i]}));
    }
}
