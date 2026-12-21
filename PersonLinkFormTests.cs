using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.DBSelect.Persons;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Persons.Components.Pages;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки формы P32: вход, фильтры, фиксированная сторона и одиночная запись.</summary>
public sealed class PersonLinkFormTests
{
    /// <summary>Инициализирует русские сопоставления колонок.</summary>
    public PersonLinkFormTests() => DapperColumnMapper.Initialize();

    /// <summary>Принимаются оба входа, посторонний ключ игнорируется, конфликтующие и неверные параметры отклонены.</summary>
    [Fact]
    public void RequestAndLocalRouteAreStrict()
    {
        var parent = PersonLinkRequest.Parse(new Uri("http://localhost/Link.aspx?PersonLinkParent=7&PersonLinkType=1&t=1"));
        var child = PersonLinkRequest.Parse(new Uri("http://localhost/Link?PersonLinkChild=8&PersonLinkType=3"));
        Assert.True(parent.FixedParent);
        Assert.False(child.FixedParent);
        Assert.Equal(ТипыСвязейЛиц.Руководитель_Представитель, child.TypeId);
        Assert.Throws<FormatException>(() => PersonLinkRequest.Parse(new Uri("http://localhost/Link.aspx?id=abc")));
        Assert.Throws<FormatException>(() => PersonLinkRequest.Parse(new Uri("http://localhost/Link.aspx?id=2&PersonLinkParent=7&PersonLinkType=1")));
        Assert.Throws<FormatException>(() => PersonLinkRequest.Parse(new Uri("http://localhost/Link.aspx?PersonLinkParent=7&PersonLinkType=5")));
        var local = PersonDossierLinks.Resolve("@link_form", "PersonLinkParent=@id&PersonLinkType=1", 10, 7, 1,
            new ConfigurationBuilder().Build(), new Uri("http://localhost/Persons/"));
        Assert.Equal("http://localhost/Persons/Link.aspx?PersonLinkParent=7&PersonLinkType=1", local.Address);
        foreach (var sql in new[] { SQLQueries.SELECT_PersonLinkById, SQLQueries.SELECT_PersonLinkWriteCurrent })
        {
            Assert.Contains("\nFROM ", sql);
            Assert.Contains("\nJOIN ", sql);
            Assert.Contains("\nWHERE ", sql);
        }
    }

    /// <summary>Свободные стороны используют ParentType/ChildType; повтор Save возвращает существующий ID без второй вставки.</summary>
    [Fact]
    public async Task FormFiltersSidesAndDoesNotInsertTwice()
    {
        var users = new ScriptedConnection(new([Employee(), Script.Rows(), Employee(), Employee()]), false);
        var persons = new ScriptedConnection(new([
            Types(), Side(7, 1),
            Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(), Write(), Script.Rows(Script.Row(("Id", 55))),
            Type(1, 1, 2), Sides(7, 1, 8, 2), Script.Rows(Script.Row(("Id", 55)))
        ]), false) { AllowTransactions = true };
        await using var ctx = Render(out var page, users, persons);
        page.WaitForAssertion(() => Assert.Contains("Место работы", page.Markup));
        Assert.True(Field<ClaySelectOptions>(page, "_parentOptions").ReadOnly);
        Assert.False(Field<ClaySelectOptions>(page, "_childOptions").ReadOnly);

        var childSource = Field<PersonSimpleSelectDataSource>(page, "_childSource");
        Assert.Equal([2], SourceFilter(childSource).PersonTypes);
        var parentSource = Field<PersonSimpleSelectDataSource>(page, "_parentSource");
        Assert.Equal([1], SourceFilter(parentSource).PersonTypes);

        Set(page, "_childId", 8);
        Set(page, "_childItem", new PersonLookup { Id = 8, Name = "Работник" });
        await Invoke(page, "SaveAsync");
        await Invoke(page, "SaveAsync");
        Assert.Single(persons.CommandLog.Where(sql => sql == SQLQueries.SP_PersonLinkWrite));
        Assert.Equal(2, ctx.JSInterop.Invocations["clayDialogResult.finish"].Count());
        var result = ctx.JSInterop.Invocations["clayDialogResult.finish"].Last().Arguments[^1]?.ToString();
        Assert.Equal("55\u001FЛицо 7 / Работник", result);
    }

    private static BunitContext Render(out IRenderedComponent<Link> page, ScriptedConnection users, ScriptedConnection persons)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.Setup<bool>("clayDialogResult.finish", _ => true).SetResult(true);
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton(new ClayAppSettings());
        var errors = new ClayErrorService();
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/Link.aspx?PersonLinkParent=7&PersonLinkType=1&return=1");
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=persons", errors, () => persons));
        ctx.Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", errors, () => users));
        ctx.Services.AddScoped<ClaySelectAdvancedSearchService>();
        page = ctx.Render<Link>();
        return ctx;
    }

    private static async Task Invoke(IRenderedComponent<Link> page, string name)
    {
        var method = page.Instance.GetType().GetMethod(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await page.InvokeAsync(() => (Task)method.Invoke(page.Instance, null)!);
    }

    private static T Field<T>(IRenderedComponent<Link> page, string name) =>
        (T)page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(page.Instance)!;

    private static PersonSimpleSearchFilter SourceFilter(PersonSimpleSelectDataSource source) =>
        (PersonSimpleSearchFilter)typeof(PersonSimpleSelectDataSource)
            .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Single(field => field.FieldType == typeof(PersonSimpleSearchFilter)).GetValue(source)!;

    private static void Set(IRenderedComponent<Link> page, string name, object? value) =>
        page.Instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(page.Instance, value);

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static ScriptEntry Side(int id, int type) => Script.Rows(Script.Row(("PersonId", id), ("Name", $"Лицо {id}"), ("PersonType", type)));
    private static ScriptEntry Sides(int parent, int parentType, int child, int childType) =>
        Script.Rows(Side(parent, parentType).Rows[0], Side(child, childType).Rows[0]);
    private static ScriptEntry Type(int id, int parent, int child) => Script.Rows(Script.Row(("Id", id),
        ("ParentType", parent), ("ChildType", child), ("ParentName", "Место работы"), ("ChildName", "Работник")));
    private static ScriptEntry Types() => Script.Rows(Type(1, 1, 2).Rows[0], Type(2, 1, 1).Rows[0],
        Type(3, 2, 2).Rows[0], Type(4, 2, 1).Rows[0]);
    private static ScriptEntry Write() => new() { AffectedRows = 1 };
}
