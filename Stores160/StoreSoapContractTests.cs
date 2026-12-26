using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Clayzor.Lib.Entities.Stores;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки на HTTP, без подмены сериализатора или вызова методов напрямую.</summary>
public sealed partial class StoreSoapContractTests(ITestOutputHelper trace)
{
    private static readonly XNamespace Contract="http://tempuri.org/";
    private static readonly string[] Methods=["Search","GetCaption","GetCaption_Keeper","GetCaption_Keeper1","GetInfo"];
    private static readonly string[] Outputs=["storeKeeper","storeManager","storeType","storeResource"];
    private const string Soap11="http://schemas.xmlsoap.org/soap/envelope/";
    private const string Soap12="http://www.w3.org/2003/05/soap-envelope";

    private async Task<XElement> Post(StoreSoapHost host,bool twelve,string operation,int id=42,
        string mode="ok",string text="two",string filter="",string path=StoreSoapHost.Path,bool expectFault=false)
    {
        XNamespace env=twelve?Soap12:Soap11;
        var body=new XElement(Contract+operation,new XElement(Contract+"id",id));
        if(operation=="Search")body.Add(new XElement(Contract+"searchText",text),new XElement(Contract+"searchParams",filter));
        var envelope=new XElement(env+"Envelope",new XAttribute(XNamespace.Xmlns+"s",env.NamespaceName),new XElement(env+"Body",body));
        var mime=twelve?"application/soap+xml":"text/xml";
        var action=Contract.NamespaceName+operation;
        using var request=new HttpRequestMessage(HttpMethod.Post,path){Content=new StringContent(envelope.ToString(),Encoding.UTF8,mime)};
        if(twelve)request.Content.Headers.ContentType!.Parameters.Add(new("action","\""+action+"\""));
        else request.Headers.Add("SOAPAction","\""+action+"\"");
        request.Headers.Add("X-Fixture",mode);
        using var response=await host.Client.SendAsync(request);
        var xml=await response.Content.ReadAsStringAsync();
        trace.WriteLine("WIRE "+JsonSerializer.Serialize(host.Exchanges.Last()));
        Assert.Equal(mime,response.Content.Headers.ContentType?.MediaType);
        var root=XDocument.Parse(xml).Root!;
        Assert.Equal(env+"Envelope",root.Name);
        var result=Assert.Single(root.Element(env+"Body")!.Elements());
        var fault=mode!="ok" || expectFault;
        Assert.Equal(fault?HttpStatusCode.InternalServerError:HttpStatusCode.OK,response.StatusCode);
        Assert.Equal(fault?env+"Fault":Contract+(operation+"Response"),result.Name);
        if(fault)
        {
            foreach(var secret in new[]{"fixture","System.","SqlException","DS_person","Склад <А>","Банк","Server="})
                Assert.DoesNotContain(secret,xml);
            Assert.DoesNotContain(operation+"Result",xml);
            var code = twelve ? result.Element(env+"Code")!.Element(env+"Value")! : result.Element("faultcode")!;
            var parts = code.Value.Split(':');
            var server = mode is "sql-error" or "users-error";
            Assert.Equal(env, parts.Length == 2 ? code.GetNamespaceOfPrefix(parts[0]) : code.GetDefaultNamespace());
            Assert.Equal(twelve ? (server ? "Receiver" : "Sender") : (server ? "Server" : "Client"), parts[^1]);
        }
        else
        {
            var names=operation=="GetInfo"?Outputs:[operation+"Result"];
            Assert.Equal(names.Select(x=>Contract+x),result.Elements().Select(x=>x.Name));
        }
        return result;
    }

    /// <summary>Два пути, типы, порядок, длины и символы XML.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task Wire(bool twelve)
    {
        await using var host=new StoreSoapHost();
        await host.Start();
        foreach(var path in new[]{"/srv.asmx",StoreSoapHost.Path})
        {
            foreach(var (text,count) in new[]{("none","0"),("one","1"),("two","2")})
                Assert.Equal(count,(await Post(host,twelve,"Search",777,text:text,path:path)).Value);
            Assert.Equal("I/Склад <А> & Б",(await Post(host,twelve,Methods[1],path:path)).Value);
            Assert.Equal("Склад <А> & Б/I",new StoreCard{Name="Склад <А> & Б",Iban="I"}.Caption);
            Assert.Equal("Банк & Ко",(await Post(host,twelve,Methods[2],path:path)).Value);
            Assert.Equal("Банк & Ко--Склад <А> & Б",(await Post(host,twelve,Methods[3],path:path)).Value);
            Assert.Equal(["7","9","2","183"],(await Post(host,twelve,Methods[4],path:path)).Elements().Select(x=>x.Value));
        }
        Assert.Equal("I",(await Post(host,twelve,Methods[1],43)).Value);
        Assert.Equal("N",(await Post(host,twelve,Methods[1],44)).Value);
        Assert.Equal("#46",(await Post(host,twelve,Methods[1],46)).Value);
        Assert.Equal("",(await Post(host,twelve,Methods[2],43)).Value);
        Assert.Equal("--",(await Post(host,twelve,Methods[3],43)).Value);
        Assert.Equal("#44",(await Post(host,twelve,Methods[3],44)).Value);
        Assert.Equal(new string('Ж',100),(await Post(host,twelve,Methods[1],45)).Value);
        Assert.Equal(new string('Я',100),(await Post(host,twelve,Methods[2],45)).Value);
        Assert.Equal(211,(await Post(host,twelve,Methods[3],45)).Value.Length);
        foreach(var method in Methods[1..4])Assert.Equal("#999",(await Post(host,twelve,method,999)).Value);
        Assert.Equal(["7","","2",""],(await Post(host,twelve,Methods[4],43)).Elements().Select(x=>x.Value));
        Assert.Equal(["","","",""],(await Post(host,twelve,Methods[4],999)).Elements().Select(x=>x.Value));
        var read=host.Persons.CommandLog.FindIndex(sql=>sql.Contains("VisibleKeeper"));
        Assert.True(read>=0);
        trace.WriteLine("S20SQL "+JsonSerializer.Serialize(new{sql=host.Persons.CommandLog[read],args=host.Persons.ParameterLog[read]}));
        Assert.Equal(host.Exchanges.Count,host.IdentityReads);
        Assert.Equal(host.IdentityReads,host.Persons.CommandLog.Count);
    }

    /// <summary>Без сотрудника или при сбое не выдаём успешный ответ без данных.</summary>
    [Theory,InlineData(false),InlineData(true)]
    public async Task Faults(bool twelve)
    {
        await using var host=new StoreSoapHost();
        await host.Start();
        foreach(var method in Methods)
        foreach(var mode in new[]{"anonymous","denied","users-error","sql-error"})
        {
            var before=host.Persons.CommandLog.Count;
            await Post(host,twelve,method,mode:mode);
            Assert.Equal(before+(mode=="sql-error"?1:0),host.Persons.CommandLog.Count);
        }
        foreach(var filter in new[]{"storetype=1,","storeactual=2","storeactual=0&storeactual=1"})
            await Post(host,twelve,"Search",filter:filter,expectFault:true);
        Assert.Equal(5,host.Persons.CommandLog.Count);
    }

    /// <summary>Оба binding и виртуальный путь в WSDL тестового экземпляра.</summary>
    [Fact]
    public async Task Description()
    {
        await using var host=new StoreSoapHost();
        await host.Start();
        var wsdl=await host.Client.GetStringAsync(StoreSoapHost.Path+"?wsdl");
        trace.WriteLine("WSDL "+wsdl.Replace(host.Client.BaseAddress!.GetLeftPart(UriPartial.Authority),"http://127.0.0.1").Replace("\r","").Replace("\n",""));
        var doc=XDocument.Parse(wsdl);
        XNamespace w="http://schemas.xmlsoap.org/wsdl/";
        Assert.Equal(Contract.NamespaceName,doc.Root!.Attribute("targetNamespace")!.Value);
        XNamespace schema="http://www.w3.org/2001/XMLSchema";
        var fields=doc.Descendants(schema+"element").Single(x=>(string?)x.Attribute("name")=="GetInfoResponse");
        Assert.Equal(Outputs,fields.Descendants(schema+"element").Select(x=>(string?)x.Attribute("name")));
        var bindings=doc.Descendants(w+"binding").ToArray();
        Assert.Equal(2,bindings.Length);
        foreach(var binding in bindings)
            Assert.Equal(Methods.Order(),binding.Elements(w+"operation").Select(x=>x.Attribute("name")!.Value).Order());
        foreach(var port in doc.Descendants(w+"port"))
            Assert.EndsWith(StoreSoapHost.Path,port.Elements().Single().Attribute("location")!.Value);
    }

    private sealed class FrameworkFactAttribute : FactAttribute
    {
        public FrameworkFactAttribute()
        {
            if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STORES160_CLIENT")))
                Skip="Требуется локальная сборка клиента legacy.ps1 и STORES160_CLIENT.";
        }
    }

    /// <summary>Воспроизведение прокси из отражённого WSDL V4 при наличии явно подготовленной оснастки.</summary>
    [FrameworkFact]
    public async Task Framework()
    {
        var client=Environment.GetEnvironmentVariable("STORES160_CLIENT");
        Assert.False(string.IsNullOrEmpty(client));
        await using var host=new StoreSoapHost();
        await host.Start();
        var info=new ProcessStartInfo(client){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        info.ArgumentList.Add(new Uri(host.Client.BaseAddress!,StoreSoapHost.Path).AbsoluteUri);
        using var process=Process.Start(info)!;
        var stdout=process.StandardOutput.ReadToEndAsync();
        var stderr=process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));
        foreach(var exchange in host.Exchanges)trace.WriteLine("CLIENT "+JsonSerializer.Serialize(exchange));
        trace.WriteLine(await stdout);
        Assert.True(process.ExitCode==0,await stderr);
        Assert.Equal(18,host.Exchanges.Count);
        Assert.Equal(18,host.IdentityReads);
    }
}
