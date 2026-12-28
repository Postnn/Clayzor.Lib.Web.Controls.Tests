using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.Stores.Components.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Общий отступ полей и подпись автора при чтении карточки и смене записи.</summary>
public sealed class StoreFieldConventionsTests
{
    private static readonly DateTime Stamp = new(2026,12,28,12,0,0,DateTimeKind.Utc);
    private static ScriptEntry Name(int id,string name) => Script.Rows(Script.Row(("Id",id),("Name",name)));

    /// <summary>Автор из DS_user получает имя, а не идентификатор текущего оператора.</summary>
    [Fact]
    public async Task StoreFooterAndFields()
    {
        await using var b=new BunitContext();
        var nav=new FakeNavigationManager();
        nav.NavigateTo("http://localhost/Store?id=1225");
        using var users=new ScriptedConnection(new(),false){ Respond=cmd=>
            cmd.Parameters.Contains("WindowsPrincipal")?Store146Screen.Employee(54):
            cmd.Parameters.Contains("Ids1")?Name(4,"Автор из справочника"):Script.Rows() };
        using var db=new ScriptedConnection(new(),false){Respond=cmd=>
        {
            if(cmd.CommandText.Contains("DATEADD") && cmd.Parameters.Contains("Id"))
                return Script.Rows(Script.Row(("Id",1225),("Type",2),("Name","Test"),("Editor",4),("Stamp",Stamp)));
            return StoreUiBrowserTests.Reply(cmd);
        }};
        StoreActionTests.Setup(b,nav,db,configure:s=>s.AddKeyedSingleton("DS_user",
            new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>users)));
        var page=b.Render<StoreEditor>();
        page.WaitForAssertion(()=>Assert.Equal("Автор из справочника",page.Find(".clay-changed-user").TextContent));
        foreach(var id in new[]{"store-name","store-iban","store-branch","store-note"})
            Assert.NotNull(page.Find("#"+id).Closest(".clay-form-field"));
        page.Find("#store-name").Input("Правка");
        Assert.Equal(4,Assert.Single(users.ParameterLog.Where(p=>p.ContainsKey("Ids1")))["Ids1"]);
        Assert.DoesNotContain(db.ParameterLog,p=>p.ContainsKey("Ids1"));
    }

    /// <summary>Поздний ответ с тем же ID не заменяет переданное имя. Недоступное имя оставляет код.</summary>
    [Fact]
    public async Task AuthorChanges()
    {
        await using var ctx=new BunitContext();
        ctx.JSInterop.Mode=JSRuntimeMode.Loose;
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var db=new ScriptedConnection(new([new ScriptEntry{Started=started,Release=release,
            Rows=Name(4,"Устаревшее").Rows,IgnoreCancellation=true},Script.Rows(),Name(4,"Актуальное")]),false);
        ctx.Services.AddKeyedSingleton("DS_user",new DbManager("Server=fixture",new FakeSqlErrorHandler(),()=>db));
        var page=ctx.Render<ClayChanged>(p=>p.Add(x=>x.ChangedById,4).Add(x=>x.ChangedAt,Stamp)
            .Add(x=>x.ChangedByName,"Задано"));
        Assert.Empty(db.CommandLog);
        page.Render(p=>p.Add(x=>x.ChangedByName,""));
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            page.Render(p=>p.Add(x=>x.ChangedByName,"Из формы"));
        }
        finally { release.TrySetResult(); }
        page.WaitForAssertion(()=>Assert.Equal("Из формы",page.Find(".clay-changed-user").TextContent));
        page.Render(p=>p.Add(x=>x.ChangedById,5).Add(x=>x.ChangedByName,""));
        page.WaitForAssertion(()=>Assert.Equal("#5",page.Find(".clay-changed-user").TextContent));
        page.Render(p=>p.Add(x=>x.ChangedById,4));
        page.WaitForAssertion(()=>Assert.Equal("Актуальное",page.Find(".clay-changed-user").TextContent));
    }
}
