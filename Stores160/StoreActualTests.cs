using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class StoreSoapContractTests
{
    private static string ModelPath([CallerFilePath] string file="")=>Path.Combine(Path.GetDirectoryName(file)!,"actual.py");

    private static int[] ExecuteModel(object command)
    {
        var info=new ProcessStartInfo("python"){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-X","utf8","-I",ModelPath()}) info.ArgumentList.Add(arg);
        using var child=Process.Start(info)!;
        child.StandardInput.WriteLine(JsonSerializer.Serialize(command));
        child.StandardInput.Close();
        if(!child.WaitForExit(10000)){child.Kill();throw new TimeoutException();}
        Assert.True(child.ExitCode==0,child.StandardError.ReadToEnd());
        return JsonSerializer.Deserialize<int[]>(child.StandardOutput.ReadToEnd())!;
    }

    /// <summary>S19-04. Один хост и день запуска, разные даты. В ответ идут только строки фактического SELECT.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task StoreActual(bool twelve)
    {
        int expired=0;
        object? command=null;
        int[]? ids=null;
        DateTime? day=null;
        DbType? type=null;
        ScriptEntry Search(DbCommand cmd)
        {
            var args=cmd.Parameters.Cast<DbParameter>().ToDictionary(p=>p.ParameterName,p=>p.Value is DBNull?null:p.Value);
            if(cmd.Parameters.Contains("D"))
            {
                day=(DateTime)cmd.Parameters["D"].Value!;
                type=cmd.Parameters["D"].DbType;
            }
            command=new{sql=cmd.CommandText,args,expired,type=type?.ToString()};
            ids=ExecuteModel(command);
            return Script.Rows(ids.Select(id=>Script.Row(("Id",id))).ToArray());
        }
        await using var host=new StoreSoapHost(Search);
        await host.Start();
        var runDay=DateTime.Today;
        var errors=new List<string>();
        async Task Case(string filter,int[] expected,int inactive=0,string text="Dock",bool fault=false)
        {
            expired=inactive;
            command=null;
            day=null;
            type=null;
            ids=null;
            var count=host.Persons.CommandLog.Count;
            try
            {
                var response=await Post(host,twelve,"Search",777,text:text,filter:filter,expectFault:fault);
                Assert.Equal(count+(fault?0:1),host.Persons.CommandLog.Count);
                if(fault){Assert.Null(command);return;}
                Assert.Equal(expected,ids);
                Assert.Equal(expected.Length.ToString(),response.Value);
                var actual=filter.Split('&').FirstOrDefault(x=>x.StartsWith("storeactual=",StringComparison.OrdinalIgnoreCase));
                if(actual==null)
                {
                    Assert.Null(day);
                    Assert.DoesNotContain("fn_ДействующиеЛица",host.Persons.CommandLog.Last());
                }
                else
                {
                    Assert.Equal(DateTime.ParseExact(actual.Split('=')[1],"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture),day);
                    Assert.Equal(DbType.Date,type);
                    Assert.DoesNotContain("GETDATE",host.Persons.CommandLog.Last(),StringComparison.OrdinalIgnoreCase);
                }
            }
            catch(Xunit.Sdk.XunitException failure)
            {
                errors.Add(filter+" / "+inactive+" "+failure.Message);
            }
            finally
            {
                var exchange=host.Exchanges.Last();
                trace.WriteLine("D5 "+JsonSerializer.Serialize(new{version=twelve?"1.2":"1.1",runDay,filter,text,fault,
                    expected,ids,command,request=exchange.Input,response=exchange.Output,status=exchange.Status}));
            }
        }
        await Case("",[101,102]);
        await Case("storeactual=20251231",[101]);
        await Case("StoreActual=20260101",[101,102]);
        await Case("storeactual=20261225",[101,102]);
        await Case("storeactual=20261226",[101]);
        await Case("storeactual=20261225",[101],10);
        await Case("storeactual=20261225",[],7);
        await Case("storeactual=20261224",[101,102],7);
        await Case("",[101,102],7);
        await Case("storeactual=20261225",[107],0,"Solo");
        await Case("storeactual=20240229",[101]);
        await Case("storeactual=20261225&StoreActual=20261225&StoreType=1,2&StoreExcept=101",[102]);
        foreach(var input in new[]{"1","0","","20260229","20261301","2026122","2026-12-25","20261225 ",
            "20261225&STOREACTUAL=20261226","20261225&storeactual=0","20261225&storeactual="})
            await Case("storeactual="+input,[],fault:true);
        Assert.Equal(runDay,DateTime.Today);
        Assert.Empty(errors);
    }
}
