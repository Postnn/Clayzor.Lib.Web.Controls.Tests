using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Kesco.App.Web.Persons.Services;
using Kesco.App.Web.Users.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P36: состояния сотрудника, прямые ссылки и очистка прежней карточки.</summary>
public sealed class EmployeeDetailsP36Tests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public EmployeeDetailsP36Tests() => DapperColumnMapper.Initialize();

    /// <summary>Общий сотрудник без PersonID получает базовое состояние без расширенных полей и ссылки.</summary>
    [Fact]
    public async Task CommonEmployeeHasNoExtendedPersonBlock()
    {
        await using var ctx = new BunitContext();
        Configure(ctx);
        var page = ctx.Render<DeferredEmployeeDetails>(parameters => parameters
            .Add(item => item.Initial, new Employee { Id = 4, Name = "Общий", EmploymentStatus = 0 }));
        await page.InvokeAsync(() => Task.Delay(150));
        Assert.Contains("Общий сотрудник", page.Markup);
        Assert.DoesNotContain("Dossier.aspx", page.Markup);
        Assert.DoesNotContain("Расширенные поля сотрудника", page.Markup);
    }

    /// <summary>Смена ID сразу скрывает прежние сведения; новая связанная пара получает прямой вход в досье.</summary>
    [Fact]
    public async Task ChangeEmployeeClearsOldDataAndUsesDirectDossierLink()
    {
        await using var ctx = new BunitContext();
        Configure(ctx);
        var page = ctx.Render<DeferredEmployeeDetails>(parameters => parameters
            .Add(item => item.Initial, new Employee { Id = 4, Name = "Прежний", EmploymentStatus = 0, PersonId = 7 }));
        await page.InvokeAsync(() => Task.Delay(150));
        Assert.Contains("Прежний", page.Markup);
        var pending = new TaskCompletionSource<Employee?>(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Instance.Next = pending.Task;
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://localhost/user?id=5");
        page.Render();
        Assert.DoesNotContain("Прежний", page.Markup);
        pending.SetResult(new Employee { Id = 5, Name = "Новый", EmploymentStatus = 0, PersonId = 8 });
        await page.InvokeAsync(() => Task.Delay(150));
        Assert.Contains("Новый", page.Markup);
        Assert.Contains("Dossier.aspx?id=8", page.Markup);
        Assert.DoesNotContain("user.aspx", page.Markup);
    }

    /// <summary>Состояние 3 не показывает организацию или расширенный переход даже при заполненных кодах.</summary>
    [Fact]
    public async Task StatusThreeShowsOnlyBasicFields()
    {
        await using var ctx = new BunitContext();
        Configure(ctx);
        var page = ctx.Render<DeferredEmployeeDetails>(parameters => parameters
            .Add(item => item.Initial, new Employee
            {
                Id = 4, Name = "Состояние 3", EmploymentStatus = 3, PersonId = 7,
                OrganizationId = 1, OrganizationName = "Скрытая организация"
            }));
        page.WaitForAssertion(() => Assert.Contains("Состояние: 3", page.Markup));
        Assert.DoesNotContain("Скрытая организация", page.Markup);
        Assert.DoesNotContain("Dossier.aspx", page.Markup);
    }

    /// <summary>PE-026: исторический user.aspx нормализуется в карточку user без возвратной петли.</summary>
    [Theory]
    [InlineData("/user", "/user?id=42")]
    [InlineData("/user.aspx", "/user?id=42")]
    [InlineData("https://users.example.test/user.aspx?tab=1", "https://users.example.test/user?tab=1&id=42")]
    public void UserFormLinkCannotReturnThroughLegacyRedirect(string configured, string expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_user_form"] = configured }).Build();
        Assert.Equal(expected, PersonUsersLink.EmployeeUrl(config, 42));
        Assert.Null(PersonUsersLink.EmployeeUrl(new ConfigurationBuilder().Build(), 42));
    }

    private static void Configure(BunitContext ctx)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        var navigation = new FakeNavigationManager();
        ctx.Services.AddSingleton<NavigationManager>(navigation);
        navigation.NavigateTo("http://localhost/user?id=4");
        ctx.Services.AddSingleton(new DbManager("Server=fixture", null,
            () => new ScriptedConnection(new([Script.Rows(), Script.Rows()]), false)));
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_person_form"] = "Dossier.aspx" }).Build());
    }

    private sealed class DeferredEmployeeDetails : EmployeeDetails
    {
        [Parameter] public Employee? Initial { get; set; }
        public Task<Employee?>? Next { get; set; }
        protected override Task<Employee?> GetEmployeeAsync(int id) => Next ?? Task.FromResult(Initial);
    }
}
