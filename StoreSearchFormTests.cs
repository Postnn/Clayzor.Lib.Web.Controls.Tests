using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Stores;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using System.Reflection;
using Search = Kesco.App.Web.Stores.Components.Pages.Search;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет выдачу Stores через события отрендеренной формы и настоящего грида.</summary>
public sealed class StoreSearchFormTests
{
    private static ScriptEntry Rows(int total, int start = 1, int size = 50) =>
        Script.Rows(Enumerable.Range(start, Math.Clamp(total - start + 1, 0, size))
            .Select(i => Script.Row(("Id", i), ("Name", $"Склад-{i}!"), ("Total", total))).ToArray());

    private sealed class Screen : BunitContext
    {
        internal readonly IRenderedComponent<Search> Page;
        internal readonly ScriptedConnection Db;
        internal readonly ClayErrorService Errors = new();
        internal Screen(params ScriptEntry[] entries) : this("StoreExcept=91&StoreType=2", entries) { }

        internal Screen(string query, params ScriptEntry[] entries)
        {
            DapperColumnMapper.Initialize();
            JSInterop.Mode = JSRuntimeMode.Loose;
            Services.AddMudServices();
            Services.AddMudExtensions();
            Services.AddSingleton(Errors);
            Services.AddSingleton<ISqlErrorHandler>(Errors);
            Services.AddSingleton(new ClayAppSettings());
            Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
            Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            Db = new ScriptedConnection(new(entries), false);
            var users = new ScriptedConnection(new([Script.Rows(Script.Row(("КодСотрудника", 3),
                ("Сотрудник", "Тестов Оператор"))), Script.Rows()]), false);
            Services.AddSingleton(new DbManager("Server=fixture", Errors, () => Db));
            Services.AddKeyedSingleton("DS_user", new DbManager("Server=users", Errors, () => users));
            Services.AddScoped<StoreUserContext>();
            Services.AddSingleton(new ClayFormWindowService(JSInterop.JSRuntime));
            Services.AddScoped<ClaySelectAdvancedSearchService>();
            var nav = new FakeNavigationManager();
            nav.NavigateTo("http://localhost/Search?" + query);
            Services.AddSingleton<NavigationManager>(nav);
            Renderer.SetRendererInfo(new RendererInfo("Server", true));
            Page = Render<Search>();
            Page.WaitForElement(".clay-search-input input");
        }

        internal void FindStores() => Page.Find(".clay-search-entry button").Click();
        internal void Next()
        {
            var buttons = Page.FindAll(".clay-grid-paginator button");
            Assert.True(buttons.Count >= 4, "Есть следующая страница, но ClayGrid скрыл навигацию.");
            buttons[^2].Click();
        }

        internal Task Resize(int size)
        {
            var field = Page.FindComponent<MudNumericField<int>>();
            return field.InvokeAsync(() => field.Instance.ValueChanged.InvokeAsync(size));
        }

        internal void Check(int number, int size, int total)
        {
            var grid = Page.FindComponent<ClayGrid<StoreDirectoryRow>>().Instance;
            int State(string name) => (int)grid.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(grid)!;
            Assert.Equal(size, State("_pageSize"));
            Assert.Equal(number, State("_pageNumber"));
            Assert.Equal(total, grid.TotalCount);
            var first = (number - 1) * size + 1;
            var count = Math.Clamp(total - first + 1, 0, size);
            var rows = Page.FindAll("#stores-search tbody tr").Where(r => r.TextContent.Contains("Склад-")).ToArray();
            Assert.Equal(count, rows.Length);
            for (int i = 0; i < count; i++) Assert.Contains($"Склад-{first+i}!", rows[i].TextContent);
            Assert.Equal((long)first, Db.ParameterLog.Last()["Start"]);
            Assert.Equal((long)number * size, Db.ParameterLog.Last()["Finish"]);
        }
    }

    /// <summary>Единственный счётчик, включая пустую выдачу и порог штатной панели.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(50)]
    [InlineData(51)]
    public async Task CountOnce(int total)
    {
        await using var view = new Screen(Rows(total));
        view.FindStores();
        view.Check(1, 50, total);
        var text = view.Page.Find(".clay-search-panel").TextContent;
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"Всего:\s*\d+"));
        Assert.Contains($"Всего: {total}", text);
    }

    /// <summary>После повторного поиска доступны обе страницы малого набора.</summary>
    [Fact]
    public async Task SmallPages()
    {
        await using var view = new Screen(Rows(51), Rows(51,1,5), Rows(8,1,5), Rows(8,6,5), Rows(8,1,5));
        view.FindStores();
        await view.Resize(5);
        view.Check(1,5,51);
        view.FindStores();
        view.Check(1,5,8);
        view.Next();
        view.Check(2,5,8);
        view.Page.FindAll(".clay-grid-paginator button")[^3].Click();
        view.Check(1,5,8);
    }

    /// <summary>Минимальный размер, промежуточные размеры и верхняя граница не подменяются.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(999)]
    public async Task SizeBoundary(int size)
    {
        await using var view = new Screen(Rows(11), Rows(11,1,size), Rows(9,1,size), Rows(9,size+1,size));
        view.FindStores();
        await view.Resize(size);
        view.Check(1,size,11);
        view.FindStores();
        view.Check(1,size,9);
        if (size < 9)
        {
            view.Next();
            view.Check(2,size,9);
        }
    }

    /// <summary>Сокращение выдачи во время перехода на последнюю страницу.</summary>
    [Fact]
    public async Task VanishedPage()
    {
        await using var view = new Screen(Rows(51), Rows(50,51), Rows(50));
        view.FindStores();
        view.Page.FindAll(".clay-grid-paginator button").Last().Click();
        Assert.Equal(51L, view.Db.ParameterLog[1]["Start"]);
        view.Check(1,50,50);
        Assert.Equal(3, view.Db.CommandLog.Count);
    }

    /// <summary>Задержанный ответ для 20 строк не меняет принятую выдачу для 10.</summary>
    [Fact]
    public async Task LatestSizeWins()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var view = new Screen(Rows(51), new ScriptEntry { Rows = Rows(51,1,20).Rows,
            Started = started, Release = release }, Rows(51,1,10), Rows(51,11,10));
        view.FindStores();
        view.Check(1,50,51);
        var older = view.Resize(20);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await view.Resize(10).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); await older; }
        Assert.Equal(10, view.Page.FindComponent<MudNumericField<int>>().Instance.Value);
        view.Check(1,10,51);
        view.Next();
        view.Check(2,10,51);
    }

    /// <summary>Длинные списки сворачиваются с сохранением всех значений.</summary>
    [Fact]
    public async Task CompactLimits()
    {
        var ids = Enumerable.Range(1,500).ToArray();
        await using var view = new Screen($"StoreExcept={string.Join(",",ids)}&StoreType={string.Join(",",ids)}");
        var lists = view.Page.FindAll("details");
        Assert.Equal(2, lists.Count);
        foreach (var list in lists)
        {
            Assert.False(list.HasAttribute("open"));
            Assert.Contains("500", list.QuerySelector("summary")!.TextContent);
            Assert.Contains(string.Join(", ", ids), list.TextContent);
        }
    }

    /// <summary>Подсказка остаётся при заполненном поле.</summary>
    [Fact]
    public async Task FilledHint()
    {
        await using var view = new Screen("Search=Москва");
        var input = view.Page.Find(".clay-search-input input");
        Assert.Equal("Москва", input.GetAttribute("value"));
        Assert.Equal("Склад, IBAN, филиал, примечание или код", input.Closest("[title]")?.GetAttribute("title"));
    }

    /// <summary>После ошибки чтения повторный запрос сохраняет ограничения и текст.</summary>
    [Fact]
    public async Task RetryWithScope()
    {
        await using var view = new Screen(Rows(11), Script.Error(SqlExceptionFactory.Create(547,"fixture")), Rows(5));
        view.Page.Find(".clay-search-input input").Input("А");
        view.FindStores();
        view.FindStores();
        Assert.True(view.Errors.HasError);
        Assert.Empty(view.Page.FindAll("#stores-search"));
        view.FindStores();
        view.Check(1,50,5);
        Assert.All(view.Db.ParameterLog, args =>
        {
            Assert.Equal("%А%", args["Pattern"]);
            Assert.Equal(91, args["Excluded1"]);
            Assert.Equal(2, args["Types1"]);
        });
    }
}
