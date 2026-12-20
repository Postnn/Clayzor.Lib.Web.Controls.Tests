using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P23: полные/частичные совпадения, права и явные исходы диалога.</summary>
public sealed class PersonDuplicatePolicyTests
{
    /// <summary>Полное среди частичных закрыто обычному пользователю; администратор и отсутствие записи различаются.</summary>
    [Fact]
    public void FullMatchRequiresAdministratorAndWriteGrant()
    {
        var issues = new[] { Issue(8, 1, true), Issue(9, 0, true) };
        var regular = new Employee { Id = 4 };
        Assert.False(PersonDuplicatePolicy.CanContinue(issues, true, regular, 0));
        Assert.False(PersonDuplicatePolicy.CanContinue(issues, false, Admin(), 0));
        Assert.True(PersonDuplicatePolicy.CanContinue(issues, true, Admin(), 0));
        Assert.True(PersonDuplicatePolicy.CanContinue([Issue(8, 1, true)], true, regular, 0));
    }

    /// <summary>Granted=false скрывает значение/поле/подпись и запрещает переход.</summary>
    [Fact]
    public void DeniedMatchDoesNotRevealValues()
    {
        var group = Assert.Single(PersonDuplicatePolicy.Group([Issue(8, 0, false)]));
        Assert.False(group.CanOpen);
        Assert.Equal("Недоступно", group.Nickname);
        Assert.Equal("", group.Issues[0].Field);
        Assert.Null(group.Issues[0].Value);
    }

    /// <summary>ID=0 подтверждается только для того же снимка; исправление ИНН отзывает старое согласие.</summary>
    [Fact]
    public void ConsentIsBoundToCurrentFields()
    {
        var before = PersonDuplicatePolicy.Snapshot(["123"]);
        var after = PersonDuplicatePolicy.Snapshot(["456"]);
        Assert.Equal(PersonDuplicateOutcome.Confirmed,
            PersonDuplicatePolicy.Confirm(0, before, before, true)!.Outcome);
        Assert.Null(PersonDuplicatePolicy.Confirm(0, before, after, true));
        Assert.Null(PersonDuplicatePolicy.Confirm(0, before, before, false));
        Assert.Equal(PersonDuplicateOutcome.Existing,
            PersonDuplicatePolicy.SelectExisting(8, before, before)!.Outcome);
        Assert.Null(PersonDuplicatePolicy.SelectExisting(0, before, before));
    }

    /// <summary>Реальный IDialogService различает правку, существующее лицо и подтверждение без повторной записи.</summary>
    [Fact]
    public async Task DialogReturnsExplicitOutcomes()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton(new DbManager("Server=fixture", null, () => new ScriptedConnection(new(), false)));
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        var provider = ctx.Render<MudDialogProvider>();
        var fields = new[] { "123" };
        var snapshot = PersonDuplicatePolicy.Snapshot(fields);
        var parameters = new DialogParameters<PersonDuplicatesDialog>();
        parameters.Add(x => x.Issues, new[] { Issue(8, 1, true) });
        parameters.Add(x => x.CurrentUser, new Employee { Id = 4 });
        parameters.Add(x => x.TargetPersonId, 0);
        parameters.Add(x => x.WriteGranted, true);
        parameters.Add(x => x.EditorFields, fields);
        parameters.Add(x => x.DataSnapshot, snapshot);
        var confirm = await provider.InvokeAsync(() => ctx.Services.GetRequiredService<IDialogService>()
            .ShowAsync<PersonDuplicatesDialog>("Совпадения", parameters));
        provider.WaitForElement("#person-duplicates");
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Подтвердить текущий набор")).ClickAsync();
        var confirmed = await confirm.Result;
        Assert.Equal(PersonDuplicateOutcome.Confirmed, Assert.IsType<PersonDuplicateDecision>(confirmed.Data).Outcome);

        var existing = await provider.InvokeAsync(() => ctx.Services.GetRequiredService<IDialogService>()
            .ShowAsync<PersonDuplicatesDialog>("Совпадения", parameters));
        provider.WaitForElement("#person-duplicates");
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Это существующее лицо")).ClickAsync();
        var selected = await existing.Result;
        Assert.Equal(PersonDuplicateOutcome.Existing, Assert.IsType<PersonDuplicateDecision>(selected.Data).Outcome);
        Assert.Equal(8, ((PersonDuplicateDecision)selected.Data).PersonId);

        var edit = await provider.InvokeAsync(() => ctx.Services.GetRequiredService<IDialogService>()
            .ShowAsync<PersonDuplicatesDialog>("Совпадения", parameters));
        await provider.FindAll("button").Single(button => button.TextContent.Contains("Вернуться к правке")).ClickAsync();
        Assert.True((await edit.Result).Canceled);
    }

    private static Employee Admin()
    {
        var employee = new Employee { Id = 4 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)Роли.Администратор_Лиц, PersonId = 0 }]);
        return employee;
    }

    private static PersonSaveIssue Issue(int id, int r, bool granted) => new()
    {
        PersonId = id, R = r, Granted = granted, Nickname = "Найденное", Field = "ИНН", Value = "123"
    };
}
