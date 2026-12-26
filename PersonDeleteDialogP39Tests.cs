using System.Data.Common;
using System.Reflection;
using Bunit;
using Clayzor.Lib.DALC;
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
        await session.SetReplacementAsync(42);
        session.SetMode(PersonDeleteMode.WithReplacement);
        dialog.Render();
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
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        ctx.Services.AddSingleton<Func<DbManager, DbManager>>(_ => Db(replacement));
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
    [Fact]
    public async Task InitialPersonAndPrincipalReachProcedure()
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
        ctx.Services.AddKeyedSingleton("DS_user", usersDb);
        ctx.Services.AddSingleton<Func<DbManager, DbManager>>(_ => Db(replacement));
        ctx.Services.AddTransient(provider => new PersonSelectDataSource(personsDb));
        var provider = ctx.Render<MudDialogProvider>();
        await provider.InvokeAsync(() => ctx.Services.GetRequiredService<IDialogService>()
            .ShowExAsync<PersonDeleteDialog>("Удаление лица",
                new DialogParameters<PersonDeleteDialog> { { item => item.PersonId, 7 } },
                new DialogOptionsEx { DragMode = MudDialogDragMode.Simple, BackdropClick = false }));
        var dialog = provider.FindComponent<PersonDeleteDialog>();
        var session = Field(dialog, "_session");
        Assert.Equal(7, session.SourcePreview?.PersonId);
        session.SetMode(PersonDeleteMode.WithoutReplacement);
        dialog.Render();
        var request = provider.InvokeAsync(() => dialog.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Удалить").ClickAsync());
        var confirmation = provider.WaitForComponent<ConfirmDialog>();
        await provider.InvokeAsync(() => confirmation.FindAll("button")
            .Single(button => button.TextContent.Trim() == "Удалить").ClickAsync());
        await request;
        Assert.Single(users.CommandLog, sql => sql == Procedure);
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
