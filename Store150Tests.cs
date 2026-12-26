using System.Data.Common;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.DBSelect.Stores;
using Kesco.App.Web.Stores.Services;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Xunit.Abstractions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Регрессии на одном экземпляре действующей формы после #146.</summary>
public sealed class Store150Tests(ITestOutputHelper output)
{
    private sealed class Profile
    {
        internal readonly Dictionary<(int,int,string),string> Values = [];
        internal readonly List<string> Writes = [];
        internal readonly List<string> Reads = [];
        internal int Actor = 54;
        internal bool Pause;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _checks;

        internal Store146Screen Open(int client,ScriptedConnection? persons=null) =>
            new("clid="+client,new ScriptedConnection(new(),false){ Respond=Respond },persons??Directory(_=>8));

        private ScriptEntry Respond(DbCommand cmd)
        {
            var args=cmd.Parameters;
            if (args.Contains("WindowsPrincipal"))
            {
                if (Pause && ++_checks==3)
                    return new ScriptEntry { Started=Started, Release=Resume, ReaderFactory=()=>
                        new ScriptedDataReader(Actor==0?[]:[Script.Row(("КодСотрудника",Actor))]) };
                return Actor==0 ? Script.Rows() : Store146Screen.Employee(Actor);
            }
            if (!args.Contains("Clid")) return Script.Rows();
            var client=(int)args["Clid"].Value!;
            if (cmd.CommandText.Contains("INSERT"))
            {
                var name=(string)args["Name"].Value!;
                var value=(string)args["Value"].Value!;
                Writes.Add($"{Actor}/{client}/{name}={value}");
                if (value.Length==0) Values.Remove((Actor,client,name));
                else Values[(Actor,client,name)]=value;
                return Script.NonQuery();
            }
            Reads.Add($"{Actor}/{client}");
            return Script.Rows(args.Cast<DbParameter>().Where(x=>x.ParameterName.StartsWith("Keys")).Select(x=>
            {
                var name=(string)x.Value!;
                var common=Values.GetValueOrDefault((Actor,0,name));
                return Script.Row(("Name",name),("Value",Values.GetValueOrDefault((Actor,client,name))??common),("Inherited",common));
            }).ToArray());
        }
    }

    private static ScriptedConnection Directory(Func<int,int> total)
    {
        var calls=0;
        return new(new(),false){Respond=cmd=>
        {
            var count=total(++calls);
            var first=Convert.ToInt32(cmd.Parameters["Start"].Value);
            var end=Convert.ToInt32(cmd.Parameters["Finish"].Value);
            return Script.Rows(Enumerable.Range(first,Math.Max(0,Math.Min(count,end)-first+1))
                .Select(id=>Script.Row(("Id",id),("Name",$"Строка-{id}!"),("Total",count))).ToArray());
        }};
    }

    /// <summary>Отказ второй записи снимает владельца и запрещает даже ранее отправленную команду.</summary>
    [Theory, InlineData(87,true),InlineData(0,true),InlineData(87,false),InlineData(0,false)]
    public async Task Owner(int actor,bool navigate)
    {
        var p=new Profile{Pause=true};
        p.Values[(54,11,"StoreSrchChecked")]="Manager";
        p.Values[(54,11,"StoreSrchManager")]="321";
        p.Values[(54,12,"StoreSrchChecked")]="Text";
        p.Values[(87,12,"StoreSrchChecked")]="Text";
        p.Values[(54,12,"StoreSrchText")]="ORIGINAL";
        p.Values[(87,12,"StoreSrchText")]="FOREIGN";
        await using var view=p.Open(11);
        var context=view.Services.GetRequiredService<StoreUserContext>();
        var click=Store146Screen.SavedQuery(view.Page);
        view.Input("FIRST");
        var first=view.BeginFind();
        try
        {
            await p.Started.Task.WaitAsync(TimeSpan.FromSeconds(6));
            Assert.Equal(54,context.CurrentUser!.Id);
            Assert.Contains(321,view.Persons.ParameterLog.Single().Values);
            p.Actor=actor;
            if(navigate)
            {
                view.Nav.NavigateTo("http://localhost/Search?clid=12");
                view.Page.Render();
                Assert.Empty(view.Page.FindAll(Store146Screen.Form));
            }
        }
        finally { p.Resume.TrySetResult(); await first.WaitAsync(TimeSpan.FromSeconds(6)); }
        output.WriteLine($"actor={context.CurrentUser?.Id}, reads={string.Join(",",p.Reads)}, writes={string.Join(",",p.Writes)}");
        Assert.Null(context.CurrentUser);
        Assert.Empty(view.Page.FindAll(Store146Screen.Form));
        Assert.Empty(view.Page.FindAll("#stores-search [data-store-id]"));
        Assert.DoesNotContain("FOREIGN",view.Page.Markup);
        Assert.Contains("сотрудник",view.Page.Markup,StringComparison.OrdinalIgnoreCase);
        await view.Page.InvokeAsync(()=>click.InvokeAsync());
        Assert.Single(view.Persons.CommandLog);
        Assert.Equal(["54/11"],p.Reads);
        Assert.Equal(["54/11/StoreSrchText=FIRST"],p.Writes);
        p.Actor=54;
        view.Nav.NavigateTo("http://localhost/Search?clid=12");
        view.Page.Render();
        Assert.Equal("ORIGINAL",view.Text);
        view.Find();
        Assert.Equal("%ORIGINAL%",view.Persons.ParameterLog.Last()["Pattern"]);
        Assert.Equal(2,view.Persons.CommandLog.Count);
        Assert.Single(p.Writes);
    }

    private static async Task Resize(Store146Screen view,int size)
    {
        var field=view.Page.FindComponent<MudNumericField<int>>();
        await field.InvokeAsync(()=>field.Instance.ValueChanged.InvokeAsync(size));
    }

    /// <summary>Локальная очистка последней галочки не препятствует сохранению размера.</summary>
    [Fact]
    public async Task LocalSize()
    {
        var p=new Profile();
        p.Values[(54,0,"StoreSrchChecked")]="Text";
        p.Values[(54,0,"StoreSrchText")]="COMMON";
        p.Values[(54,11,"StoreSrchText")]="LOCAL";
        p.Values[(87,0,"StoreSrchText")]="OTHER";
        p.Values[(87,0,"StoreSrchChecked")]="Text";
        await using(var page=p.Open(11,Directory(_=>51)))
        {
            page.Input("");
            await page.BeginFind();
            Assert.Empty(p.Writes);
            await Resize(page,5);
            Assert.Equal(["54/11/StoreSrchResults=5"],p.Writes);
            Assert.Contains("только в этом окне",page.Page.Markup);
            page.Find();
            Assert.Single(p.Writes);
            Assert.Equal("",page.Text);
        }
        foreach(var (actor,client,text,size) in new[]{(54,11,"LOCAL",5L),(54,12,"COMMON",50L),(54,11,"LOCAL",5L),(87,11,"OTHER",50L)})
        {
            p.Actor=actor;
            await using var next=p.Open(client);
            Assert.Equal(text,next.Text);
            next.Find();
            Assert.Equal(size,next.Persons.ParameterLog.Single()["Finish"]);
        }
        Assert.Single(p.Writes);
    }

    /// <summary>Ввод и удаление меняют активность, даже если итоговая строка снова пустая.</summary>
    [Theory,InlineData(23,false),InlineData(24,false),InlineData(23,true),InlineData(24,true)]
    public async Task EmptyMode(int mode,bool keepX)
    {
        var p=new Profile();
        p.Values[(54,11,"StoreSrchChecked")]="Text";
        p.Values[(54,11,"StoreSrchTextMode")]=mode.ToString();
        await using(var page=p.Open(11))
        {
            page.Find();
            var sql=page.Persons.CommandLog.Single();
            Assert.Contains("Склад = @",sql);
            Assert.Equal(mode==24,sql.Contains("NOT (Склад ="));
            Assert.Empty(p.Writes);
            page.Input("X");
            await page.BeginFind();
            if (!keepX)
            {
                page.Input("");
                await page.BeginFind();
            }
            Assert.Equal(keepX,page.Persons.CommandLog.Last().Contains(" LIKE "));
            Assert.DoesNotContain("Склад = @",page.Persons.CommandLog.Last());
            Assert.DoesNotContain(page.Page.FindAll("details"),x=>x.TextContent.Contains(mode.ToString()));
            Assert.Equal(keepX,p.Values.GetValueOrDefault((54,11,"StoreSrchChecked"))=="Text");
            if(keepX) Assert.Equal("%X%", page.Persons.ParameterLog.Last()["Pattern"]);
        }
        await using var reopened=p.Open(11);
        reopened.Find();
        Assert.Equal(keepX?"X":"",reopened.Text);
        Assert.Equal(keepX,reopened.Persons.CommandLog.Single().Contains(" LIKE "));
        Assert.DoesNotContain("Склад = @",reopened.Persons.CommandLog.Single());
    }

    /// <summary>На форме виден тот день, который отправлен в команду.</summary>
    [Fact]
    public async Task AppliedDay()
    {
        await using var view=new Store146Screen("StoreSrchValidMode=0",new(new([Store146Screen.Employee(54),Script.Rows(),Script.Rows()]),false),Directory(_=>1));
        view.Find();
        var day=Assert.IsType<DateTime>(view.Persons.ParameterLog.Single()["Day"]);
        Assert.Contains(day.ToString("dd.MM.yyyy"),view.Page.Markup);
    }

    /// <summary>Последняя страница вычисляется из нового COUNT, включая пустой каталог.</summary>
    [Theory,InlineData(101,100),InlineData(151,57),InlineData(51,50),InlineData(151,0)]
    public async Task Shrink(int initial,int remaining)
    {
        await using var view=new Store146Screen("StoreExcept=202",new(new([Store146Screen.Employee(54),Script.Rows()]),false),
            Directory(i=>i==1?initial:remaining));
        view.Find();
        var grid=view.Page.FindComponent<ClayGrid<object>>();
        await grid.InvokeAsync(()=>grid.Instance.OnColumnDrop("Iban","Name",true));
        view.Page.FindAll(".clay-grid-paginator button").Last().Click();
        var last=Math.Max(1,(remaining+49)/50);
        Assert.Equal(last,grid.Instance.PageNumber);
        Assert.Equal(remaining,grid.Instance.TotalCount);
        Assert.Equal(Enumerable.Range((last-1)*50+1,remaining-(last-1)*50),grid.Instance.Items.Cast<Clayzor.Lib.Entities.Entity>().Select(x=>x.Id));
        Assert.InRange(view.Persons.CommandLog.Count,3,4);
        Assert.All(view.Persons.ParameterLog,x=>Assert.Equal(202,x["Excluded1"]));
        Assert.Equal(["Тип склада", "Место хранения", "Отделение/Филиал", "IBAN", "Название", "Ресурс/Валюта", "Хранитель", "Распорядитель", "Подразделение распорядителя", "Примечание", "Начало действия", "Конец действия", "Код договора", "Код склада"],view.Page.FindAll("#stores-search thead [data-col-sql]").Select(x=>x.TextContent.Trim()));
        Assert.True(view.Page.Markup.Split("Всего:").Length<=2);
    }
}
