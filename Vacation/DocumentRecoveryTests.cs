using System.Collections.Immutable;
using Bunit;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Vacation;
using Clayzor.Lib.Web.Controls.Components.Documents;
using Kesco.App.Web.Docs.Vacation.Components.Pages;
using Kesco.App.Web.Docs.Vacation.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests.Vacation;

/// <summary>R2. Состояние восстанавливает новая модель действующего редактора, а не новый документ в браузере.</summary>
public sealed class DocumentRecoveryTests
{
    internal static BunitContext Host(VacationFixture fake,int id=31) => DocumentTestHost.Create($"/Holiday.aspx?id={id}",services=>
    {
        services.AddSingleton<IDocumentActor>(fake);
        services.AddSingleton<IVacationDirectory>(fake);
        services.AddSingleton<IDocumentStore<VacationBody>>(fake.Store);
        services.AddSingleton(fake.Editors);
        services.AddScoped<VacationNavigation>();
    });

    /// <summary>ЭФ-01. После потери подтверждения нельзя ещё раз получить номер и вставить то же заявление.</summary>
    [Fact]
    public async Task UnknownCreateSurvivesFreshModel()
    {
        var f=new VacationFixture();
        var source=new VacationScreen(await f.NewAsync(),f,f.Store);
        source.Editor.Description("Сохранить мой ввод");
        f.Store.Uncertain=true;
        var result=await source.Session.ExecuteAsync(DocumentIntent.Apply,new Answers());
        Assert.Equal(DocumentOutcome.Unknown,result.Outcome);
        f.Store.Uncertain=false;
        var next=new VacationScreen(await f.Editors.OpenAsync(0,false,default),f,f.Store);
        await next.RestoreAsync(source.Draft,default);
        Assert.Equal("Сохранить мой ввод",next.View.Header.Description);
        var reads=f.Store.Reads;
        foreach (var action in new[]{DocumentIntent.Apply,DocumentIntent.Sign,DocumentIntent.Ok})
            await next.Session.ExecuteAsync(action,new Answers());
        Assert.Equal((1,1,0,reads),(f.Store.CoreWrites,f.Store.NumberCalls,f.Store.SignWrites,f.Store.Reads));
        Assert.True(next.View.Unknown && next.View.Blocked);
        Assert.False((await f.Editors.OpenAsync(0,false,default)).Session.Blocked);
    }

    /// <summary>ЭФ-02. Утрата чтения после открытия скрывает весь прежний документ, в том числе с вводом.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevokedAfterOpen(bool dirty)
    {
        var f=new VacationFixture();
        await using var b=Host(f);
        var page=b.Render<Holiday>();
        await page.WaitForElementAsync("[data-document-ready=yes] h1",TimeSpan.FromSeconds(5));
        if(dirty) await page.Find("textarea").InputAsync("Не передавать другому сотруднику");
        f.Store.HiddenId=31;
        await page.FindAll(".clay-form-toolbar button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(()=>Assert.Empty(page.FindAll(".clay-document, h1, .clay-document-history, textarea, .clay-document-signatures")));
        Assert.DoesNotContain("Т-31",page.Markup);
        Assert.DoesNotContain("Не передавать",page.Markup);
        Assert.Equal(0,f.Store.CoreWrites);
    }

    private sealed class Decisions : IDocumentQuestions
    {
        internal readonly List<string> Texts=[];
        internal int? Signer=101;
        internal bool Confirm=true;
        internal int RefuseAt=int.MaxValue;
        /// <inheritdoc/>
        public Task<bool> ConfirmAsync(string title,string text,CancellationToken ct)
        {
            Texts.Add(title+" "+text);
            return Task.FromResult(Confirm && Texts.Count!=RefuseAt);
        }
        /// <inheritdoc/>
        public Task<int?> ChooseRepresentativeAsync(ImmutableArray<SigningPerson> candidates,CancellationToken ct)=>
            Task.FromResult(Signer);
        /// <inheritdoc/>
        public Task<int?> ChooseSimilarAsync(ImmutableArray<SimilarCard> candidates,CancellationToken ct)=>Task.FromResult<int?>(32);
    }

    /// <summary>ЭФ-03. Два разных описания сравниваются до решения, отмена сохраняет черновик.</summary>
    [Fact]
    public async Task SimilarComparesBothDescriptions()
    {
        var f=new VacationFixture();
        f.Store.Seed(32,description:"Архив-Б");
        f.Store.DuplicateTarget=32;
        var model=await f.NewAsync();
        model.Description("Ввод-А");
        var q=new Decisions { Confirm=false };
        var result=await model.Session.ExecuteAsync(DocumentIntent.Apply,q);
        Assert.Equal(DocumentOutcome.Cancelled,result.Outcome);
        Assert.Equal("Ввод-А",model.Session.Input.Header.Description);
        Assert.Equal(0,f.Store.CoreWrites);
        Assert.Contains(q.Texts,s=>s.Contains("Ввод-А") && s.Contains("Архив-Б"));
    }

    /// <summary>ЭФ-07. Обе отмены после записи показывают её результат и оставляют только команду подписи.</summary>
    [Theory]
    [InlineData(DocumentIntent.Sign)]
    [InlineData(DocumentIntent.Finish)]
    public async Task SavedThenCancelled(DocumentIntent intent)
    {
        var f=new VacationFixture();
        var editor=await f.Editors.OpenAsync(31,false,default);
        editor.Description("Изменённый текст");
        var result=await editor.Session.ExecuteAsync(intent,new Decisions { Signer=intent==DocumentIntent.Sign?null:101,RefuseAt=2 });
        Assert.Equal(DocumentOutcome.Partial,result.Outcome);
        Assert.True(result.CoreSaved);
        Assert.False(result.SignatureSaved);
        Assert.Equal((1,0),(f.Store.CoreWrites,f.Store.SignWrites));
        Assert.Contains("№31",result.Message);
        Assert.Contains("Подпись не добавлена",result.Message);
        Assert.True((await editor.Session.ExecuteAsync(intent,new Answers())).Succeeded);
        Assert.Equal((1,1),(f.Store.CoreWrites,f.Store.SignWrites));
    }

    /// <summary>ЭФ-08. Одинаковые и пустые ФИО не должны приводить к неоднозначному согласию.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("Иванов И. И.")]
    public async Task RevokeIdentifiesBothPeople(string name)
    {
        var f=new VacationFixture();
        var item=new DocumentSignature(new(17,31,null,202,222,new DateTime(2026,1,1,22,30,0),SignatureKind.Ordinary),
            "",name,name,true);
        f.Store.Mutate(31,x=>x with { Signs=new(31,1,new Dictionary<short,SignAccess>(),[item],[item.Fact],[],false,true) });
        var editor=await f.Editors.OpenAsync(31,false,default);
        var decisions=new Decisions { Confirm=false };
        var result=await editor.Session.ExecuteAsync(DocumentIntent.Revoke,decisions,signatureId:17);
        Assert.False(result.Succeeded);
        Assert.Equal(0,f.Store.SignWrites);
        var text=Assert.Single(decisions.Texts);
        foreach (var fragment in new[]{"202","222","17","31","обычн","2026"}) Assert.Contains(fragment,text,StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Без сведений о браузере нельзя молча подставить часы сервера в печать.</summary>
    [Fact]
    public async Task UnknownClientZoneIsExplicit()
    {
        var f=new VacationFixture();
        await using var b=Host(f);
        var screen=new VacationScreen(await f.Editors.OpenAsync(31,true,default),f,f.Store);
        var page=b.Render<ClayDocumentPrint>(parameters=>parameters
            .Add(x=>x.View,screen.View).AddChildContent("Статический текст")
            .Add(x=>x.Messages,[new("Отправитель","Получатель","Текст",new DateTime(2027,1,1,22,30,7))]));
        Assert.Equal("01.01.2027 22:30:07 UTC",page.Find(".messages time").TextContent);
        Assert.Empty(page.FindAll("script,button,form,a,input,select"));
    }

    /// <summary>На странице заголовок стандартный, подписи расположены в шапке и доступны ссылками.</summary>
    [Fact]
    public async Task DocumentHeadingAndLinks()
    {
        await using var b=Host(new VacationFixture(),0);
        var page=b.Render<Holiday>();
        await page.WaitForElementAsync("[data-document-ready=yes] h1",TimeSpan.FromSeconds(5));
        Assert.Single(page.FindAll("h1.clay-page-title"));
        Assert.Equal(2,page.FindAll(".clay-document-heading .clay-document-signatures a").Count);
        Assert.Empty(page.FindAll(".clay-document-signatures button"));
        Assert.DoesNotContain("1100px",page.Find(".clay-document-form").GetAttribute("style")??"");
    }
}
