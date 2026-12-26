using System.Data.Common;
using System.Reflection;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Controls.Components.Select;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Settings;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.DBSelect.Persons;
using Kesco.App.Web.Persons.Components;
using Kesco.App.Web.Persons.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Компонентные проверки P39: предупреждение, отмена и закрытый gate.</summary>
public sealed class PersonDeleteDialogP39Tests
{
    private const string Procedure = "master.dbo.sp_Delete_Лицо";

    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public PersonDeleteDialogP39Tests() => DapperColumnMapper.Initialize();

    /// <summary>P39-A/C: разные виды показывают предупреждение, отмена не вызывает процедуру.</summary>
    [Fact]
    public async Task DifferentTypeWarningAndCancelAvoidWrite()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        using var replacement = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        await using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("DOMAIN\\operator");
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(personsDb);
        ctx.Services.AddKeyedSingleton("DS_person", personsDb);
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        ctx.Services.AddSingleton<Func<DbManager, DbManager>>(_ => Db(replacement));
        ctx.Services.AddTransient(provider => new PersonSelectDataSource(personsDb));
        var provider = ctx.Render<MudDialogProvider>();
        var reference = await provider.InvokeAsync(() => ctx.Services.GetRequiredService<IDialogService>()
            .ShowExAsync<PersonDeleteDialog>("Удаление лица", new DialogParameters<PersonDeleteDialog>(),
                new DialogOptionsEx { DragMode = MudDialogDragMode.Simple, BackdropClick = false }));
        var dialog = provider.FindComponent<PersonDeleteDialog>();
        var session = Field(dialog, "_session");
        await session.SetSourceAsync(7);
        await dialog.FindAll(".clay-checkbox")[1].ClickAsync();
        await session.SetReplacementAsync(7);
        dialog.Render();
        Assert.True(dialog.FindAll("button").Single(x => x.TextContent.Trim() == "Удалить").HasAttribute("disabled"));
        await session.SetReplacementAsync(42);
        dialog.Render();
        Assert.Equal("Dossier.aspx?PersonMainMenu=false&id=42", dialog.Find("[data-preview=replacement] iframe").GetAttribute("src"));
        var request = provider.InvokeAsync(() => dialog.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Удалить").ClickAsync());
        provider.WaitForAssertion(() =>
            Assert.Contains("Реквизиты удаляемого лица будут удалены", provider.Markup));
        var confirmation = provider.FindComponent<ConfirmDialog>();
        await provider.InvokeAsync(() => confirmation.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Отмена").ClickAsync());
        await request;
        Assert.DoesNotContain(users.CommandLog, sql => sql == Procedure);
        await provider.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
    }

    /// <summary>P39-B: обычная конфигурация показывает блокировку записи.</summary>
    [Fact]
    public async Task OrdinaryRegistrationDisablesExecution()
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        using var replacement = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        await using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("DOMAIN\\operator");
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(personsDb);
        ctx.Services.AddKeyedSingleton("DS_person", personsDb);
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        ctx.Services.AddTransient(provider => new PersonSelectDataSource(personsDb));
        var provider = ctx.Render<MudDialogProvider>();
        await provider.InvokeAsync(() => ctx.Services.GetRequiredService<IDialogService>()
            .ShowExAsync<PersonDeleteDialog>("Удаление лица", new DialogParameters<PersonDeleteDialog>(),
                new DialogOptionsEx { DragMode = MudDialogDragMode.Simple, BackdropClick = false }));
        var page = provider.FindComponent<PersonDeleteDialog>();
        var session = Field(page, "_session");
        await session.SetSourceAsync(7);
        session.SetMode(PersonDeleteMode.WithoutReplacement);
        page.Render();
        Assert.Contains("Выполнение удаления отключено", page.Markup);
        Assert.True(page.FindAll("button").Single(button => button.TextContent.Trim() == "Удалить").HasAttribute("disabled"));
        Assert.DoesNotContain(users.CommandLog, sql => sql == Procedure);
    }

    /// <summary>P39-B: исходное лицо и Windows principal доходят от досье до одной процедуры.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitialPersonAndPrincipalReachProcedure(bool switchDuringConfirmation)
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        using var replacement = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        await using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("DOMAIN\\operator");
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(personsDb);
        ctx.Services.AddKeyedSingleton("DS_person", personsDb);
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        ctx.Services.AddSingleton<Func<DbManager, DbManager>>(_ => Db(replacement));
        ctx.Services.AddTransient(provider => new PersonSelectDataSource(personsDb));
        var provider = ctx.Render<MudDialogProvider>();
        var reference = await provider.InvokeAsync(() => ctx.Services.GetRequiredService<IDialogService>()
            .ShowExAsync<PersonDeleteDialog>("Удаление лица",
                new DialogParameters<PersonDeleteDialog> { { item => item.PersonId, 7 } },
                new DialogOptionsEx { DragMode = MudDialogDragMode.Simple, BackdropClick = false }));
        var dialog = provider.FindComponent<PersonDeleteDialog>();
        var session = Field(dialog, "_session");
        Assert.Equal(7, session.SourcePreview?.PersonId);
        Assert.Equal("Dossier.aspx?PersonMainMenu=false&id=7", dialog.Find("[data-preview=source] iframe").GetAttribute("src"));
        await dialog.FindAll(".clay-checkbox")[1].ClickAsync();
        Assert.NotNull(dialog.Find("[data-preview=replacement]"));
        await dialog.FindAll(".clay-checkbox")[0].ClickAsync();
        Assert.Empty(dialog.FindAll("[data-preview=replacement]"));
        Assert.Equal("true", dialog.FindAll(".clay-checkbox")[0].GetAttribute("aria-checked"));
        Assert.Equal("false", dialog.FindAll(".clay-checkbox")[1].GetAttribute("aria-checked"));
        var request = provider.InvokeAsync(() => dialog.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Удалить").ClickAsync());
        var confirmation = provider.WaitForComponent<ConfirmDialog>();
        Assert.DoesNotContain(Procedure, users.CommandLog);
        if (switchDuringConfirmation)
        {
            await dialog.FindAll(".clay-checkbox")[1].ClickAsync();
            await dialog.FindAll(".clay-checkbox")[0].ClickAsync();
        }
        await provider.InvokeAsync(() => confirmation.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Удалить").ClickAsync());
        await request;
        if (switchDuringConfirmation)
        {
            Assert.DoesNotContain(Procedure, users.CommandLog);
            Assert.False(reference.Result.IsCompleted);
            return;
        }
        Assert.Single(users.CommandLog, sql => sql == Procedure);
        Assert.Equal(new[] { 0 }, Assert.IsType<int[]>((await reference.Result)!.Data));
    }

    /// <summary>Досье закрывается без внешнего возврата либо переходит к замене.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(42)]
    [InlineData(-1)]
    public async Task DossierHandlesDeletion(int replacementId)
    {
        using var persons = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var users = new ScriptedConnection(new(), false) { Respond = UserResponse };
        using var replacement = new ScriptedConnection(new(), false) { Respond = PersonResponse };
        using var personsDb = Db(persons);
        using var usersDb = Db(users);
        PersonDeleteWriteGate.RegisterIsolated(usersDb);
        await using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("DOMAIN\\operator");
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(true);
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(personsDb);
        ctx.Services.AddKeyedSingleton("DS_person", personsDb);
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        ctx.Services.AddSingleton<Func<DbManager, DbManager>>(_ => Db(replacement));
        ctx.Services.AddTransient(_ => new PersonSelectDataSource(personsDb));
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        var nav = ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("Dossier?id=7&callbackkey=owner");
        var provider = ctx.Render<MudDialogProvider>();
        var popovers = ctx.Render<MudPopoverProvider>();
        var page = ctx.Render<PersonDossierSections>(args => args
            .Add(x => x.PersonId, 7).Add(x => x.PersonType, 1)
            .Add(x => x.CurrentUser, new Employee { Id = 4 }).Add(x => x.ShowMainMenu, true));
        var menu = page.WaitForComponent<MudMenu>();
        await menu.InvokeAsync(() => menu.Instance.OpenMenuAsync(new EventArgs(), false));
        var item = popovers.FindAll(".mud-menu-item").Single(x => x.TextContent.Trim() == "Удалить");
        var open = item.ClickAsync();
        var dialog = provider.WaitForComponent<PersonDeleteDialog>();
        await dialog.FindAll(".clay-checkbox")[replacementId <= 0 ? 0 : 1].ClickAsync();
        if (replacementId > 0)
            await dialog.InvokeAsync(() => dialog.FindComponents<ClaySelect<PersonLookup, int?>>()[1]
                .Instance.ValueChanged.InvokeAsync(replacementId));
        var request = dialog.FindAll("button").Single(x => x.TextContent.Trim() == "Удалить").ClickAsync();
        var confirmation = provider.WaitForComponent<ConfirmDialog>();
        if (replacementId < 0)
        {
            page.Render(args => args.Add(x => x.PersonId, 8));
            if (provider.FindComponents<ConfirmDialog>().Count > 0)
                await confirmation.FindAll("button").Single(x => x.TextContent.Trim() == "Удалить").ClickAsync();
            await Task.WhenAll(open, request).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.DoesNotContain(Procedure, users.CommandLog);
            Assert.Empty(provider.FindComponents<PersonDeleteDialog>());
            Assert.Empty(provider.FindComponents<ConfirmDialog>());
            Assert.DoesNotContain(ctx.JSInterop.Invocations, x => x.Identifier == "clayDialogResult.finish");
            return;
        }
        await confirmation.FindAll("button").Single(x => x.TextContent.Trim() == "Удалить").ClickAsync();
        await Task.WhenAll(open, request).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(users.CommandLog, sql => sql == Procedure);
        var calls = ctx.JSInterop.Invocations.Where(x => x.Identifier == "clayDialogResult.finish");
        if (replacementId == 0)
        {
            Assert.Null(Assert.Single(calls).Arguments[0]);
            Assert.EndsWith("Dossier?id=7&callbackkey=owner", nav.Uri);
        }
        else
        {
            Assert.Empty(calls);
            Assert.EndsWith("Dossier?id=42", nav.Uri);
        }
    }

    private static PersonDeleteSession Field(IRenderedComponent<PersonDeleteDialog> page, string name) =>
        (PersonDeleteSession)page.Instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(page.Instance)!;

    private static ScriptEntry PersonResponse(DbCommand command)
    {
        if (command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot)
        {
            var personId = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
            return Script.Rows(Script.Row(("PersonId", personId), ("AccessLevel", personId == 7 ? 3 : 2),
                ("Verified", false), ("PersonType", personId == 7 ? 1 : 2), ("BusinessProjectId", null)));
        }
        if (command.CommandText == SQLQueries.SELECT_PersonInfo)
        {
            var personId = Convert.ToInt32(command.Parameters.Cast<DbParameter>().Single(parameter => parameter.ParameterName == "PersonId").Value);
            return Script.Rows(Script.Row(("Id", personId), ("Name", personId == 7 ? "Источник" : "Замена"), ("CardType", personId == 7 ? 1 : 2)));
        }
        return Script.Rows();
    }

    private static ScriptEntry UserResponse(DbCommand command) => command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
        ? Script.Rows(Script.Row(("КодСотрудника", 4), ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)))
        : Script.Rows();

    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);

}
