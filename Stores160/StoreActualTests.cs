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

    internal static ScriptEntry SearchRows(DbCommand cmd,int expired,out object command,out int[] ids)
    {
        var args=cmd.Parameters.Cast<DbParameter>().ToDictionary(p=>p.ParameterName,p=>p.Value is DBNull?null:p.Value);
        var type=cmd.Parameters.Contains("D")?cmd.Parameters["D"].DbType.ToString():null;
        command=new{sql=cmd.CommandText,args,expired,type};
        ids=ExecuteModel(command);
        return Script.Rows(ids.Select(id=>Script.Row(("Id",id))).ToArray());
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
            if(cmd.Parameters.Contains("D"))
            {
                day=(DateTime)cmd.Parameters["D"].Value!;
                type=cmd.Parameters["D"].DbType;
            }
            return SearchRows(cmd,expired,out command,out ids);
        }
        await using var host=new StoreSoapHost(Search);
        await host.Start();
        var runDay=new DateTime(2026,12,25);
        var errors=new List<string>();
        async Task Case(string filter,int[] expected,int inactive=0,string text="Dock",bool fault=false)
        {
            expired=inactive;
            command=null;
            day=null;
            type=null;
            ids=null;
            var count=host.Persons.CommandLog.Count;
            var reads=host.Clock.Reads;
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
                    string value=actual.Split('=')[1];
                    var shorthand=value is "1" or "0";
                    Assert.Equal(shorthand?runDay:DateTime.ParseExact(value,"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture),day);
                    if(shorthand) Assert.Equal(1,host.Clock.Reads-reads);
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
                    expected,ids,command,expired,clockReads=host.Clock.Reads-reads,request=exchange.Input,response=exchange.Output,status=exchange.Status}));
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
        async Task Partition(string text,string other,int inactive,int[] active,int[] inactiveIds)
        {
            var results=new List<int[]>();
            foreach(var value in new[]{"","20261225","1","0"})
            {
                var filter=string.Join("&",new[]{other,value==""?"":"storeactual="+value}.Where(x=>x!=""));
                var expected=value switch{""=>active.Concat(inactiveIds).Order().ToArray(),"0"=>inactiveIds,_=>active};
                await Case(filter,expected,inactive,text);
                if(ids!=null) results.Add(ids);
            }
            if(results.Count!=4) {errors.Add("Неполная выдача "+text);return;}
            Assert.Equal(results[1],results[2]);
            Assert.Empty(results[2].Intersect(results[3]));
            Assert.Equal(results[0],results[2].Concat(results[3]).Order());
        }
        await Partition("Dock","",0,[101,102],[]);
        await Partition("Dock","",10,[101],[102]);
        await Partition("Dock","",7,[],[101,102]);
        await Partition("Dock","StoreKeeper=7&StoreManager=10&StoreResource=5&StoreType=2",10,[],[102]);
        await Partition("Boundary","StoreResource=4&StoreType=1&StoreExcept=114",0,[108],[109,110,111]);
        await Partition("Solo","",0,[107],[]);
        await Case("StoreActual=1&storeactual=1&storeactual=20261225",[101,102]);
        await Case("STOREACTUAL=0&storeactual=0",[],0,"Dock");
        foreach(var input in new[]{"2","true","0&storeactual=1","1&storeactual=0","1&storeactual=20261226","","20260229","20261301","2026122","2026-12-25","20261225 ",
            "20261225&STOREACTUAL=20261226","20261225&storeactual=0","20261225&storeactual="})
            await Case("storeactual="+input,[],fault:true);
        Assert.Empty(errors);
    }
}
