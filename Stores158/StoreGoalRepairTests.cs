using System.Data.Common;
using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Пять блокеров GOAL 01 на границах получателя, редактора, черновика и записи.</summary>
public sealed class StoreGoalRepairTests(ITestOutputHelper trace)
{
    private const string Send="claySelectAdvancedSearch.returnValue";
    private const string Register="clayDraftStore.register";
    private const string ReturnQuery="&return=1&returnFormat=items&returnOrigin=http://localhost&requestId=";
    private static StoreCard Dock=>StoreWriteTests.Card;

    private sealed class Access : IStoreWriteAccess
    {
        public Task<int> ValidateCardAsync(DbTransaction transaction,Employee actor,StoreCard card,CancellationToken token)
        {
            if(actor.Id!=54 || card.Keeper!=8 || card.Manager!=7 || card.Resource is not (1 or 4))
                throw new UnauthorizedAccessException();
            return Task.FromResult(card.Type is 1 or 8?4:1);
        }
        public Task RequireCompleteReportAsync(DbTransaction transaction,Employee actor,int report,CancellationToken token)
            =>throw new UnauthorizedAccessException();
    }

    private sealed class Model(StoreCard row)
    {
        internal StoreCard Row=row;
        internal readonly HashSet<int> Membership=[99];
        internal readonly List<(int Report,bool Add)> Dml=[];
        internal readonly List<StoreCard> Calls=[];
        internal int Root=>Row.Type is 1 or 8?4:1;

        internal ScriptedConnection Open()=>new(new(),false){AllowTransactions=true,Respond=Execute};
        private ScriptEntry Execute(DbCommand cmd)
        {
            var args=cmd.Parameters;
            int? Code(string name)=>args[name].Value as int?;
            string? Text(string name)=>args[name].Value as string;
            var sql=cmd.CommandText;
            if(sql==SQLQueries.StoreReferencesAllowed)
                return Script.Rows(Script.Row(("Root",Code("Type") is 1 or 8?4:1)));
            if(sql==SQLQueries.StoreCardRead)
            {
                var c=Row;
                return Script.Rows(Script.Row(("Id",c.Id),("Type",c.Type!),("Name",c.Name!),("Iban",c.Iban??""),
                    ("Manager",7),("Keeper",8),("Resource",c.Resource!),("Storage",c.Storage??(object)DBNull.Value),
                    ("Branch",c.Branch??""),("Note",c.Note??"")));
            }
            if(sql==SQLQueries.StoreReportList)
                return Script.Rows(Script.Row(("Id",1),("Name","Report One"),("Included",Membership.Contains(1))));
            if(sql==SQLQueries.StoreWrite)
            {
                Assert.NotNull(cmd.Transaction);
                var wire=new StoreCard{Id=Code("КодСклада")??0,Name=Text("Склад"),Iban=Text("IBAN"),Branch=Text("Филиал"),
                    Type=Code("КодТипаСклада"),Storage=Code("КодМестаХранения"),Keeper=Code("КодХранителя"),
                    Manager=Code("КодРаспорядителя"),Resource=Code("КодРесурса"),Note=Text("Примечание")};
                Calls.Add(wire);
                Row=wire with{Id=42};
                return StoreWriteTests.Result(42);
            }
            if(sql==SQLQueries.StoreReportAppend || sql==SQLQueries.StoreReportRemove)
            {
                Assert.NotNull(cmd.Transaction);
                var id=Code("Report")!.Value;
                var add=sql==SQLQueries.StoreReportAppend;
                Dml.Add((id,add));
                if(add) Membership.Add(id);else Membership.Remove(id);
                return Script.NonQuery();
            }
            if(sql.Contains("КорневойРесурс"))
                return Script.Rows(Script.Row(("Id",Row.Type!),("Root",Root),("Name","Тип")));
            return Script.Rows();
        }
    }

    private static FakeNavigationManager Setup(BunitContext b,Model model,string query,string? state=null,bool drafts=false)
    {
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?"+query);
        StoreActionTests.Setup(b,nav,model.Open(),drafts:drafts,access:new Access());
        if(drafts)
        {
            b.JSInterop.Setup<ClayDraftRestore>(Register,_=>true).SetResult(new("draft",state!=null,1,state));
            b.JSInterop.Setup<ClayDraftStorageHealth>("clayDraftStore.getHealth",_=>true).SetResult(new(true,0,null,1,1));
            b.JSInterop.Setup<long>("clayDraftStore.saveTyped",_=>true).SetResult(2);
        }
        return nav;
    }

    private static IRenderedComponent<MudTextField<string>> Note(IRenderedComponent<StoreEditor> page)
        =>page.FindComponents<MudTextField<string>>().Last();
    private static Task Apply(IRenderedComponent<StoreEditor> page)
        =>page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Применить").ClickAsync(new MouseEventArgs());
    private static Task Ok(IRenderedComponent<StoreEditor> page)
        =>page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="OK").ClickAsync(new MouseEventArgs());
    private static void Report(IRenderedComponent<StoreEditor> page)
        =>page.Find(".store-reports [role=checkbox]").Click();

    /// <summary>ST-006. Настоящий OpenItemAsync → ApplyAsync для сохранённого и нового счёта.</summary>
    [Theory,InlineData(1,true),InlineData(8,true),InlineData(1,false),InlineData(8,false)]
    public async Task Unknown(int type,bool create)
    {
        var mark=StoreRules.UnknownNumber;
        var rows=Script.Rows(Script.Row(("Id",42),("Name",mark),("Iban",mark),("TypeId",type),("Total",1)));
        await using var parent=new StoreStageScreen($"clid=75&StoreSrchType={type}&StoreSrchManager=7&StoreSrchKeeper=8&StoreSrchRsrc=4&StoreSrchNameMode=10021",
            new(new([rows,rows]),false));
        if(!create)await parent.Find();
        var pending=parent.Click(create?".clay-grid-service-add":".store-edit");
        var open=parent.JSInterop.VerifyInvoke("claySelectAdvancedSearch.open");
        var id=(string)open.Arguments[1]!;
        await using var b=new BunitContext();
        var model=new Model(Dock with{Type=type,Name=mark,Iban=mark,Storage=null});
        Setup(b,model,new Uri((string)open.Arguments[0]!).Query.TrimStart('?')+"&returnOrigin=http://localhost&returnAck=1&requestId="+id);
        var receiver=parent.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var send=b.JSInterop.Setup<bool>(Send,_=>true);
        var page=b.Render<StoreEditor>();
        Note(page).Find("textarea").Input("user change");
        var confirm=Ok(page);
        var accepted=false;
        try
        {
            var call=b.JSInterop.VerifyInvoke(Send);
            Assert.Equal(id,call.Arguments[0]);
            var payload=JsonSerializer.SerializeToElement(call.Arguments[1]);
            var answer=await parent.Page.InvokeAsync(()=>receiver.ApplyAsync(id,1,payload));
            trace.WriteLine($"{answer} {payload}");
            accepted=answer=="Accepted";
            Assert.Equal("Accepted",answer);
            Assert.Equal(1,payload.GetArrayLength());
            Assert.Equal(42,payload[0].GetProperty("value").GetInt32());
            Assert.Contains("неизвестен",payload[0].GetProperty("label").GetString());
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            await receiver.ApplyAsync(id,1,payload);
            Assert.Equal(create?1:2,parent.Persons.CommandLog.Count);
            Assert.Single(parent.Page.FindAll("[data-store-id='42']"));
        }
        finally
        {
            send.SetResult(accepted);
            await confirm;
            if(!accepted)await receiver.CancelAsync(id);
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Single(model.Calls);
        Assert.Equal(mark,model.Row.Name);
        Assert.Equal(mark,model.Row.Iban);
    }

    /// <summary>ST-007. Переносится только явное намерение с проверкой исходного участия.</summary>
    [Theory,InlineData(true,false,true),InlineData(false,false,true),InlineData(true,true,false),
        InlineData(false,true,false),InlineData(true,true,true),InlineData(false,true,true)]
    public async Task Reports(bool included,bool edit,bool concurrent)
    {
        var model=new Model(Dock with{Resource=included?4:1});
        if(included) model.Membership.Add(1);
        await using var b=new BunitContext();
        Setup(b,model,"id=42");
        var page=b.Render<StoreEditor>();
        Assert.DoesNotContain("99",page.Find(".clay-entity-form-toolbar").TextContent);
        if(edit)Report(page);
        if(concurrent)
        {
            if(included)model.Membership.Remove(1);else model.Membership.Add(1);
        }
        var picker=page.FindComponents<StoreField>().Single(x=>x.Instance.Label=="Ресурс");
        await picker.InvokeAsync(()=>picker.Instance.Changed.InvokeAsync(new StoreOption{Id=included?1:4}));
        await Apply(page);
        trace.WriteLine($"SP={model.Calls.Count} DML={string.Join(",",model.Dml)}");
        Assert.Contains(99,model.Membership);
        if(edit && concurrent)
        {
            Assert.Empty(model.Calls);
            Assert.Contains("измен",page.Markup,StringComparison.OrdinalIgnoreCase);
        }
        else Assert.Single(model.Calls);
        if(edit && !concurrent)Assert.Equal((1,!included),Assert.Single(model.Dml));
        else Assert.Empty(model.Dml);
        Assert.Equal(!included,model.Membership.Contains(1));
    }

    /// <summary>ST-008. Снимок создан первым экземпляром и передан второму без изменения JSON.</summary>
    [Theory,InlineData("card"),InlineData("membership"),InlineData("both"),InlineData("same"),InlineData("intent")]
    public async Task Draft(string scenario)
    {
        var model=new Model(Dock);
        string state;
        await using(var first=new BunitContext())
        {
            Setup(first,model,"id=42",drafts:true);
            var editor=first.Render<StoreEditor>();
            Note(editor).Find("textarea").Input("draft text");
            if(scenario=="intent")Report(editor);
            state=(string)first.JSInterop.Invocations.Last(x=>x.Identifier=="clayDraftStore.saveTyped").Arguments[1]!;
            Assert.Contains("draft text",state);
        }
        if(scenario is "card" or "both")model.Row=model.Row with{Name="New name"};
        if(scenario is "membership" or "both")model.Membership.Add(1);
        await using var b=new BunitContext();
        Setup(b,model,"id=42",state,true);
        var page=b.Render<StoreEditor>();
        Assert.Equal("draft text",Note(page).Find("textarea").TextContent);
        var apply=page.FindComponents<MudButton>().Single(x=>x.Markup.Contains("clay-form-toolbar-button") && x.Find("button").TextContent.Trim()=="Применить");
        await apply.InvokeAsync(()=>apply.Instance.OnClick.InvokeAsync(new MouseEventArgs()));
        trace.WriteLine($"SP={model.Calls.Count} DML={model.Dml.Count} name={model.Row.Name}");
        if(scenario is "same" or "intent")
        {
            Assert.Equal("draft text",Assert.Single(model.Calls).Note);
            Assert.Equal(scenario=="intent"?1:0,model.Dml.Count);
        }
        else
        {
            Assert.Empty(model.Calls);
            Assert.Empty(model.Dml);
            Assert.True(page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Применить").HasAttribute("disabled"));
            Assert.Contains("черновик",page.Markup,StringComparison.OrdinalIgnoreCase);
            Assert.Equal("draft text",Note(page).Find("textarea").TextContent);
            Assert.Equal(scenario=="membership"?"Dock":"New name",model.Row.Name);
            Assert.Equal(scenario!="card",model.Membership.Contains(1));
            Assert.DoesNotContain(b.JSInterop.Invocations,x=>x.Identifier=="clayDraftStore.discard");
        }
    }

    /// <summary>ST-009. Проверяем команду, параметры и повторно прочитанный результат.</summary>
    [Theory,InlineData("branch"),InlineData("iban"),InlineData("transition"),InlineData("new"),InlineData("forged")]
    public async Task Hidden(string mode)
    {
        var model=new Model(mode switch
        {
            "iban"=>Dock with{Type=1,Iban="OLD",Storage=null},
            "transition"=>Dock with{Type=2,Iban="OLD",Branch="West",Storage=null},
            _=>Dock with{Branch="West"}
        });
        using var remote=model.Open();
        using var db=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        var actor=new Employee{Id=54};
        var original=mode=="new"?new StoreCard():await StoreCard.ReadAsync(db,actor,42,default);
        var input=mode switch
        {
            "new"=>Dock with{Id=0,Branch="forged",Iban="forged"},
            "forged"=>original with{Branch="forged"},
            "transition"=>StoreRules.Transition(original,21,1) with{Keeper=8,Resource=4,Storage=3},
            _=>original
        };
        var result=await StoreWrite.SaveAsync(db,new Access(),actor,original,input with{Note="edited"},[],null,default);
        var wire=Assert.Single(model.Calls);
        trace.WriteLine($"Branch={wire.Branch} IBAN={wire.Iban}");
        Assert.Equal(mode is "branch" or "forged"?"West":"",wire.Branch);
        Assert.Equal(mode=="iban"?"OLD":"",wire.Iban);
        Assert.Equal(wire.Branch,result.Branch);
        Assert.Equal(wire.Iban,result.Iban);
        Assert.Equal("edited",result.Note);
        Assert.Equal(1,remote.CommittedTransactions);
    }

    /// <summary>ST-010. После отправки и до ACK проверяем DOM и уже отправленный ввод.</summary>
    [Theory,InlineData(true),InlineData(false)]
    public async Task Acknowledgement(bool accepted)
    {
        await using var b=new BunitContext();
        var model=new Model(Dock);
        Setup(b,model,"id=0&_StoreType=21&_StoreManager=7&_StoreKeeper=8&_StoreResource=4&_StoreStorage=3&_StoreName=Dock"+
            ReturnQuery+Guid.NewGuid().ToString("N"));
        var send=b.JSInterop.Setup<bool>(Send,_=>true);
        var page=b.Render<StoreEditor>();
        Note(page).Find("textarea").Input("user change");
        var confirm=Ok(page);
        bool locked;
        try
        {
            b.JSInterop.VerifyInvoke(Send);
            Assert.False(confirm.IsCompleted);
            Assert.Equal(0,Assert.Single(model.Calls).Id);
            var note=Note(page);
            locked=note.Find("textarea").Closest("fieldset[disabled]")!=null || note.Find("textarea").HasAttribute("disabled");
            await note.InvokeAsync(()=>note.Instance.ValueChanged.InvokeAsync("late"));
            trace.WriteLine($"locked={locked} dirty={page.Find(".clay-entity-form-toolbar").TextContent.Contains('*')}");
        }
        finally {send.SetResult(accepted);await confirm;}
        Assert.True(locked);
        Assert.DoesNotContain("*",page.Find(".clay-entity-form-toolbar").TextContent);
        Assert.Single(model.Calls);
        if(accepted)
        {
            Assert.True(page.FindAll(".store-card-form .clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="OK").HasAttribute("disabled"));
            return;
        }
        Assert.Contains("не подтвердил",page.Markup);
        Assert.Null(Note(page).Find("textarea").Closest("fieldset[disabled]"));
        Note(page).Find("textarea").Input("after denial");
        await Apply(page);
        Assert.Equal(new[]{0,42},model.Calls.Select(x=>x.Id));
        Assert.Equal("after denial",model.Row.Note);
    }

    /// <summary>Пропускает адрес родителя через штатный редактор и отдаёт фактический ответ принимающей форме.</summary>
    internal static async Task RoundTripFromDossier(Uri address, string id, Func<JsonElement, Task<string>> receive)
    {
        await using var b = new BunitContext();
        var model = new Model(Dock with { Id = 42, Type = 1, Name = StoreRules.UnknownNumber, Iban = StoreRules.UnknownNumber, Storage = null });
        Setup(b, model, address.Query.TrimStart('?') + "&returnOrigin=http://localhost&returnAck=1&requestId=" + id);
        var send = b.JSInterop.Setup<bool>(Send, _ => true);
        var page = b.Render<StoreEditor>();
        Note(page).Find("textarea").Input("Правка из досье");
        var confirm = Ok(page);
        var accepted = false;
        try
        {
            var call = b.JSInterop.VerifyInvoke(Send);
            Assert.Equal(id, call.Arguments[0]);
            var payload = JsonSerializer.SerializeToElement(call.Arguments[1]);
            Assert.Equal(42, payload[0].GetProperty("value").GetInt32());
            Assert.False(payload[0].TryGetProperty("sectionId", out _));
            accepted = await receive(payload) == "Accepted";
        }
        finally
        {
            send.SetResult(accepted);
            await confirm.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.True(accepted);
        Assert.Equal(42, Assert.Single(model.Calls).Id);
    }
}
