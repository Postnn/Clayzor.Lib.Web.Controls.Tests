using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.ServiceModel.Channels;
using System.Text;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SoapCore;

namespace Clayzor.Lib.Web.Controls.Tests;

internal sealed record StoreExchange(string RequestType,string Action,string Input,int Status,string ResponseType,string Output);

/// <summary>Единственное место регистрации SOAP Stores. Слушатель loopback без рабочих настроек и SQL.</summary>
internal sealed class StoreSoapHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ScriptedConnection _users;
    internal readonly ScriptedConnection Persons;
    internal readonly ConcurrentQueue<StoreExchange> Exchanges=new();
    internal readonly HttpClient Client=new(new HttpClientHandler{UseProxy=false}) { Timeout=TimeSpan.FromSeconds(15) };
    internal int IdentityReads=>_users.ParameterLog.Count(p=>p.ContainsKey("WindowsPrincipal"));
    internal const string Path="/virtual/srv.asmx";

    internal sealed class Calendar : TimeProvider
    {
        internal int Reads;
        public override TimeZoneInfo LocalTimeZone=>TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow()
        {
            Interlocked.Increment(ref Reads);
            return new DateTimeOffset(2026,12,25,12,0,0,TimeSpan.Zero);
        }
    }
    internal readonly Calendar Clock=new();

    internal StoreSoapHost(Func<System.Data.Common.DbCommand,ScriptEntry>? search=null)
    {
        DapperColumnMapper.Initialize();
        var builder=WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k=>k.Listen(IPAddress.Loopback,0));
        var http=new HttpContextAccessor();
        string Mode()=>http.HttpContext!.Request.Headers["X-Fixture"].ToString();
        _users=new(new(),false){Respond=cmd=>
        {
            if(Mode()=="users-error")return Script.Error(SqlExceptionFactory.Create(547,"internal user fixture"));
            if(!cmd.Parameters.Contains("WindowsPrincipal"))return Script.Rows();
            return Mode()=="denied"?Script.Rows():Store146Screen.Employee(54);
        }};
        Persons=new(new(),false){Respond=cmd=>
        {
            if(Mode()=="sql-error")return Script.Error(SqlExceptionFactory.Create(547,"internal person fixture"));
            if(cmd.Parameters.Contains("SearchText"))
            {
                if(search!=null) return search(cmd);
                return StoreSoapContractTests.SearchRows(cmd,0,out _,out _);
            }
            var id=(int)cmd.Parameters["Id"].Value!;
            if(id==999)return Script.Rows();
            string? name=id switch{43=>"",44=>"N",45=>new string('Ж',105),46=>null,_=>"Склад <А> & Б"};
            string? iban=id switch{44 or 45=>"",_=>"I"};
            string? keeper=id switch{43=>"",44=>null,45=>new string('Я',104),_=>"Банк & Ко"};
            static object Db(object? x)=>x??DBNull.Value;
            static string? Short(string? s)=>s?.Length>100?s[..100]:s;
            var caption=name==null?null:iban+(iban.Length>0 && name.Length>0?"/":"")+name;
            return Script.Rows(Script.Row(("StoreKeeper",7),("StoreManager",Db(id==43?null:9)),("StoreType",2),
                ("StoreResource",Db(id==43?null:183)),("Caption",Db(Short(caption))),("KeeperCaption",Db(Short(keeper))),
                ("VisibleKeeper",Db(id==44?null:7)),("KeeperName",Db(keeper)),("StoreName",Db(name))));
        }};
        builder.Services.AddSingleton<IHttpContextAccessor>(http);
        builder.Services.AddKeyedScoped("DS_user",(_,_)=>new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>_users));
        builder.Services.AddScoped(_=>new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>Persons));
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddSoapCore();
        builder.Services.AddSingleton<SoapCore.Extensibility.IFaultExceptionTransformer,StoreSoapFaults>();
        builder.Services.AddScoped<IStoreSoapService,StoreSoapService>();
        _app=builder.Build();
        _app.UsePathBase("/virtual");
        _app.UseRouting();
        _app.Use(async (context,next)=>
        {
            if(Mode()!="anonymous")
                context.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name,"fixture")],"synthetic"));
            if(context.Request.Method!="POST"){await next();return;}
            context.Request.EnableBuffering();
            using var reader=new StreamReader(context.Request.Body,Encoding.UTF8,leaveOpen:true);
            var input=await reader.ReadToEndAsync();
            context.Request.Body.Position=0;
            var target=context.Response.Body;
            await using var memory=new MemoryStream();
            context.Response.Body=memory;
            try
            {
                await next();
                Exchanges.Enqueue(new(context.Request.ContentType??"",context.Request.Headers["SOAPAction"].ToString(),
                    input,context.Response.StatusCode,context.Response.ContentType??"",Encoding.UTF8.GetString(memory.ToArray())));
                memory.Position=0;
                await memory.CopyToAsync(target);
            }
            finally{context.Response.Body=target;}
        });
        ((IEndpointRouteBuilder)_app).UseSoapEndpoint<IStoreSoapService>(options=>
        {
            options.Path="/srv.asmx";
            options.UseLegacyWsdlNaming=true;
            options.SoapSerializer=SoapSerializer.XmlSerializer;
            options.EncoderOptions=[
                new SoapEncoderOptions{BindingName="srvSoap",PortName="srvSoap",MessageVersion=MessageVersion.Soap11},
                new SoapEncoderOptions{BindingName="srvSoap12",PortName="srvSoap12",
                    MessageVersion=MessageVersion.CreateVersion(System.ServiceModel.EnvelopeVersion.Soap12,AddressingVersion.None)}];
            options.HttpPostEnabled=options.HttpsPostEnabled=false;
        });
    }

    internal async Task Start()
    {
        await _app.StartAsync();
        Client.BaseAddress=new Uri(_app.Urls.Single());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
        await _users.DisposeAsync();
        await Persons.DisposeAsync();
    }
}
