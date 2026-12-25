using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Persons;
using Kesco.App.Web.Persons.Components.Pages;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P27 вложенного принятия и отмены без SQL-записи.</summary>
public sealed class RequisitesFormTests
{
    /// <summary>Вложенное принятие возвращает ту же территорию и период владельцу без обращения к БД.</summary>
    [Fact]
    public async Task EmbeddedAcceptReturnsLocalModelWithoutSql()
    {
        var users = new ScriptedConnection(new(), false);
        var persons = new ScriptedConnection(new(), false);
        await using var ctx = Context(users, persons);
        JuridicalRequisitesValue? accepted = null;
        var initial = Card();
        var page = ctx.Render<Requisites>(parameters => parameters
            .Add(item => item.Embedded, true).Add(item => item.InitialCard, initial)
            .Add(item => item.OnAccepted, value => accepted = value));
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "ОК").ClickAsync();
        Assert.NotNull(accepted);
        Assert.Equal(185, accepted.Card.КодТерритории);
        Assert.Equal(initial.От, accepted.Card.От);
        Assert.Equal(initial.До, accepted.Card.До);
        Assert.NotSame(initial, accepted.Card);
        Assert.Empty(users.CommandLog);
        Assert.Empty(persons.CommandLog);
    }

    /// <summary>Отмена вложенного редактора различима от принятия и не меняет исходную модель.</summary>
    [Fact]
    public async Task EmbeddedCancelDoesNotReturnOrMutateModel()
    {
        var users = new ScriptedConnection(new(), false);
        var persons = new ScriptedConnection(new(), false);
        await using var ctx = Context(users, persons);
        var accepted = false;
        var canceled = false;
        var initial = Card();
        var page = ctx.Render<Requisites>(parameters => parameters
            .Add(item => item.Embedded, true).Add(item => item.InitialCard, initial)
            .Add(item => item.OnAccepted, _ => accepted = true)
            .Add(item => item.OnCanceled, () => canceled = true));
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").ClickAsync();
        Assert.True(canceled);
        Assert.False(accepted);
        Assert.Equal("ООО Ромашка", initial.КраткоеНазваниеРус);
        Assert.Empty(users.CommandLog);
        Assert.Empty(persons.CommandLog);
    }

    /// <summary>PE-012: строковые поля показывают модель, принимают ввод и сохраняют его после перерисовки.</summary>
    [Fact]
    public async Task R2TextBindingUsesModelAcrossInputAndRender()
    {
        var users = new ScriptedConnection(new(), false);
        var persons = new ScriptedConnection(new(), false);
        await using var ctx = Context(users, persons);
        var page = ctx.Render<Requisites>(parameters => parameters.Add(item => item.Embedded, true)
            .Add(item => item.InitialCard, Card()));
        var field = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Краткое название");
        Assert.Equal("ООО Ромашка", field.Instance.Value);
        await field.Find("input").InputAsync("ООО Б");
        page.Render();
        field = page.FindComponents<ClayTextBox>().Single(component => component.Instance.Options?.Label == "Краткое название");
        Assert.Equal("ООО Б", field.Instance.Value);
        Assert.Empty(persons.CommandLog);
    }

    private static BunitContext Context(ScriptedConnection users, ScriptedConnection persons)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        var userDb = new DbManager("Server=users", null, () => users);
        var personDb = new DbManager("Server=persons", null, () => persons);
        ctx.Services.AddKeyedSingleton("DS_user", userDb);
        ctx.Services.AddKeyedSingleton("DS_person", personDb);
        ctx.Services.AddKeyedSingleton("incorporationForm",
            new PersonFilterLookupDataSource(personDb, PersonFilterLookupKind.IncorporationForm));
        ctx.Services.AddScoped<PersonSaveOperationSession>();
        ctx.Render<MudPopoverProvider>();
        return ctx;
    }

    private static JuridicalCardForSave Card() => new()
    {
        WhatDo = SaveAction.СоздатьЛицо, КодТерритории = 185,
        КраткоеНазваниеРус = "ООО Ромашка", КраткоеНазваниеЛат = "Romashka",
        От = new DateTime(2026, 4, 3), До = new DateTime(2026, 4, 4)
    };
}
