using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Resources;
using Kesco.App.Web.Resources.Components.Pages;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public partial class ResourcePageTests
{
    /// <summary>Обновление не показывает устаревшие поля при удалении выбранной строки.</summary>
    [Fact]
    public async Task RefreshRestoresSelectedCardAndDropsMissing()
    {
        await using var ctx = new BunitContext();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var db = Prepare(ctx, [Script.Rows(Row(184, "доллар")),
            new() { Rows = [Row(184, "доллар США")], Started = started, Release = release }, Script.Rows()], "search=долл");
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new MouseEventArgs()));
        page.WaitForElement(".resource-data textarea");
        Task Refresh() => page.InvokeAsync(() => page.Find("button[aria-label='Обновить дерево']").ClickAsync(new MouseEventArgs()));
        var opening = Refresh();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            page.WaitForElement("[aria-label='Загрузка ресурса']");
        }
        finally { release.TrySetResult(); }
        await opening;
        page.WaitForAssertion(() => Assert.Equal("доллар США", page.FindComponent<ResourceCard>().Instance.Row.Name));
        await Refresh();
        page.WaitForElement(".clay-tree-empty");
        Assert.Empty(page.FindComponents<ResourceCard>());
        Assert.Equal(3, db.CommandLog.Count);
    }

    /// <summary>Проверка имени и результата диалога до любой записи.</summary>
    [Theory]
    [InlineData("Продолжить редактирование")]
    [InlineData("Ресурса нет в списке")]
    [InlineData("Это оно")]
    [InlineData("Это оно", true)]
    public async Task DuplicateDecision(string command, bool disappeared = false)
    {
        await using var ctx = new BunitContext();
        var original = Row(220, "профили");
        original["Editable"] = true;
        original["Scale"] = 0;
        var matches = Script.Rows(Script.Row(("Id", 2), ("Name", "Тип"), ("Distance", 0)),
            Script.Row(("Id", 3), ("Name", "Тип 2"), ("Distance", 2)));
        var db = Prepare(ctx, [Script.Rows(original), matches,
            disappeared ? Script.Rows() : command == "Это оно" ? Script.Rows(Row(2, "Тип")) : Script.Rows(Row(220, "Тип"))], "");
        using var remote = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        ctx.Services.AddKeyedSingleton("DS_person", new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote));
        var provider = ctx.Render<MudDialogProvider>();
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input("Тип");
        var opening = page.InvokeAsync(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Применить").ClickAsync(new MouseEventArgs()));
        provider.WaitForElement("#resource-duplicates");
        Assert.Contains("Точное", provider.Markup);
        Assert.Contains("Похожее", provider.Markup);
        Assert.Equal(2, db.CommandLog.Count);
        Assert.Equal(220, db.ParameterLog.Last()["Exclude"]);
        await provider.FindAll("button").First(b => b.TextContent.Trim() == command).ClickAsync(new MouseEventArgs());
        await opening.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(command == "Ресурса нет в списке" ? 1 : 0, db.CommandLog.Count(s => s.Contains("UPDATE dbo.vwРесурсы")));
        if (command == "Продолжить редактирование") Assert.True(page.FindComponent<ResourceCard>().Instance.Modified);
        if (command == "Это оно")
        {
            Assert.Equal(2, db.ParameterLog.Last()["Choice"]);
            var address = ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri;
            if (disappeared)
            {
                Assert.Contains("изменился или недоступен", page.Markup);
                Assert.DoesNotContain("resID=2", address);
                Assert.True(page.FindComponent<ResourceCard>().Instance.Modified);
            }
            else Assert.Contains("resID=2", address);
        }
    }

    /// <summary>Отличает явный ноль от наследования, фиксирует только выбранную запись.</summary>
    [Fact]
    public void PersonalAndBatchScalesAreIndependent()
    {
        var a = new ResourceUsage { Id = 101, PersonId = 17, Scale = 0, Name = "Лицо" };
        var b = new ResourceUsage { Id = 102, PersonId = 21, Scale = null, Name = "Лицо" };
        var state = new ResourceScales(220);
        state.Load([a,b], [17]);
        Assert.Equal(0, state.Effective(3));
        var independent = new ResourceScales(220);
        independent.Load([a,b], [17]);
        state.Edit(a, "2", true);
        state.Edit(a, "2");
        state.Edit(b, "8");
        var single = state.Changes(220, 101);
        Assert.Single(System.Xml.Linq.XElement.Parse(single!).Elements());
        state.Accept(single);
        Assert.Equal(2, state.Effective(4));
        Assert.False(independent.Modified);
        Assert.Equal(0, independent.Effective(4));
        Assert.True(state.Modified);
        Assert.DoesNotContain("101", state.Changes(220));
        state.Reset();
        Assert.Equal(2, state.Effective(4));
        state.Load([a,b], [21]);
        Assert.Equal(3, state.Effective(3));
        Assert.Equal(4, state.Effective(4));
        foreach (var people in new int[][] { [17,21], [21,17], [], [44] })
        {
            state.Load([a,b], people);
            Assert.Null(state.Context);
            Assert.Throws<FormatException>(() => state.Edit(a, "2", true));
        }
        state.Load([a, a with { Id = 103 }], [17]);
        Assert.Null(state.Context);
        state.Load([a,b], [17]);
        state.Edit(a, "2", true);
        state.Edit(a, "3");
        Assert.Throws<FormatException>(() => state.Changes(220));
        Assert.Throws<FormatException>(() => state.Changes(7));
    }

    /// <summary>Пакет второй страницы не включает старую 9 и не принимается при конфликте.</summary>
    [Fact]
    public async Task ScaleBatchConflictPreservesWork()
    {
        var rows = Enumerable.Range(1,11).Select(i => new ResourceUsage { Id = i, PersonId = i+10, Name = "Лицо", Scale = 9 }).ToArray();
        var state = new ResourceScales(220);
        state.Load(rows, null);
        state.Edit(rows[10], "");
        Assert.Throws<FormatException>(() => state.Changes(220));
        state.Edit(rows[10], "9");
        Assert.False(state.Modified);
        state.Edit(rows[10], "0");
        var batch = state.Changes(220);
        var change = Assert.Single(System.Xml.Linq.XElement.Parse(batch!).Elements());
        Assert.Equal("11", change.Attribute("id")!.Value);
        Assert.Equal("0", change.Attribute("scale")!.Value);
        using var connection = new ScriptedConnection(new([Script.Rows(), Script.Rows(Script.Row(("value", 1)))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var row = new ResourceNode { Id = 220, Editable = true };
        await Assert.ThrowsAsync<FormatException>(() => row.SaveLinksAsync(db, 4, null, batch));
        Assert.True(state.Modified);
        await row.SaveLinksAsync(db, 4, null, batch);
        state.Accept(batch);
        Assert.Null(state.Changes(220));
        Assert.All(connection.CommandLog, s => Assert.DoesNotContain("SET РесурсРус", s));
    }

    /// <summary>Прямые и унаследованные права не пересекаются при больших идентификаторах.</summary>
    [Fact]
    public async Task RightsOnlyDoNotUpdateCard()
    {
        ResourceRight[] snapshot = [new() { ResourceId = 7, EmployeeId = 4, Admin = true },
            new() { ResourceId = 7, EmployeeId = 10001 }, new() { ResourceId = 8, EmployeeId = 1 }];
        var rights = new ResourceRights(8, 4, snapshot, [new(4,"Админ",true,true),new(10001,"Предок",false,true),new(1,"Свой",false,false)]);
        rights.Set(10001,"Предок",true);
        Assert.False(rights.Modified);
        rights.Set(1, "Свой", true);
        Assert.True(rights.Rows().Single(x => x.EmployeeId == 1).Admin);
        Assert.False(rights.Rows().Single(x => x.EmployeeId == 10001).Admin);
        using var connection = new ScriptedConnection(new([Script.Rows(Script.Row(("value", 1)))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        await new ResourceNode { Id = 8, Editable = true }.SaveLinksAsync(db,4,rights.Changes(),null);
        var sql = Assert.Single(connection.CommandLog);
        Assert.Contains("EXCEPT SELECT * FROM @before",sql);
        Assert.DoesNotContain("SET РесурсРус",sql);
        Assert.Equal(8,connection.ParameterLog.Single()["Source"]);
    }
    /// <summary>На второй странице подтверждается только исправленная строка, при отмене записи нет.</summary>
    [Fact]
    public async Task EditSecondPageAndCancel()
    {
        await using var ctx = new BunitContext();
        var db = Prepare(ctx, [Script.Rows(Script.Row(("value", 1)))], "");
        var state = new ResourceScales(220);
        state.Load(Enumerable.Range(1,11).Select(i => new ResourceUsage { Id = i, PersonId = 100+i, Name = "Лицо", Scale = 3 }).ToArray(), null);
        var page = ctx.Render<ResourcePeople>(x => x.Add(c => c.Row, new ResourceNode { Id = 220, Editable = true, Scale = 3 })
            .Add(c => c.Employee, new Employee { Id = 4 }).Add(c => c.State, state));
        const string edit = "button[aria-label='Изменить точность']";
        var otherState = new ResourceScales(220);
        otherState.Load(state.Rows!.ToArray(), null);
        var other = ctx.Render<ResourcePeople>(x => x.Add(c => c.Row, new ResourceNode { Id = 220, Editable = true, Scale = 3 })
            .Add(c => c.Employee, new Employee { Id = 4 }).Add(c => c.State, otherState));
        other.WaitForAssertion(() => Assert.Equal(10, other.FindAll(edit).Count));
        page.WaitForAssertion(() => Assert.Equal(10, page.FindAll(edit).Count));
        var next = page.FindComponents<MudIconButton>().Single(x => x.Instance.Icon == Icons.Material.Filled.NavigateNext);
        await page.InvokeAsync(() => next.Instance.OnClick.InvokeAsync(new MouseEventArgs()));
        page.WaitForAssertion(() => Assert.Single(page.FindAll(edit)));
        page.Find(edit).Click();
        page.Find("td input").Input("2");
        Assert.True(state.Editing(11));
        page.Find("button[aria-label='Отмена']").Click();
        Assert.False(state.Modified);
        Assert.Empty(db.CommandLog);
        page.Find(edit).Click();
        page.Find("td input").Input("8");
        await page.Find("button[aria-label='Применить']").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => Assert.False(state.Modified));
        Assert.Equal(8, state.Rows!.Last().Scale);
        Assert.Equal(10, other.FindAll(edit).Count);
        Assert.Equal(3, otherState.Rows!.Last().Scale);
        Assert.False(otherState.Modified);
        var data = Assert.IsType<string>(Assert.Single(db.ParameterLog)["Scales"]);
        var change = Assert.Single(System.Xml.Linq.XElement.Parse(data).Elements());
        Assert.Equal("11", change.Attribute("id")!.Value);
        Assert.Equal("111", change.Attribute("person")!.Value);
    }

    /// <summary>Закрытый во время уведомления редактор не начинает запись точности.</summary>
    [Fact]
    public async Task ClosedPeopleEditorCannotSubmit()
    {
        await using var ctx = new BunitContext();
        var db = Prepare(ctx, [Script.Rows(Script.Row(("value", 1)))], "");
        var state = new ResourceScales(220);
        var link = new ResourceUsage { Id = 101, PersonId = 17, Name = "Лицо", Scale = 3 };
        state.Load([link], null);
        state.Edit(link, "2");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = ctx.Render<ResourcePeople>(x => x.Add(c => c.Row, new ResourceNode { Id = 220, Editable = true })
            .Add(c => c.Employee, new Employee { Id = 4 }).Add(c => c.State, state)
            .Add(c => c.Changed, async () => { entered.TrySetResult(); await resume.Task; }));
        var pending = page.InvokeAsync(() => page.Instance.ApplyAsync(null));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        try { await ctx.DisposeComponentsAsync(); }
        finally { resume.TrySetResult(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(db.CommandLog);
        Assert.True(state.Modified);
    }

    /// <summary>Повторный ввод того же текста инвалидирует старое решение о дублях.</summary>
    [Fact]
    public async Task StaleDuplicateDecisionDoesNotWrite()
    {
        await using var ctx = new BunitContext();
        var original = Row(220, "профили");
        original["Editable"] = true;
        original["Scale"] = 0;
        var db = Prepare(ctx, [Script.Rows(original), Script.Rows(Script.Row(("Id", 2), ("Name", "Тип"), ("Distance", 0)))], "");
        var provider = ctx.Render<MudDialogProvider>();
        var page = RenderSearch(ctx);
        page.WaitForElement("[data-clay-tree-caption]");
        await page.InvokeAsync(() => page.Find("[data-clay-tree-caption]").ClickAsync(new MouseEventArgs()));
        page.WaitForElement(".resource-data textarea").Input("Тип");
        var opening = page.InvokeAsync(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Применить").ClickAsync(new MouseEventArgs()));
        provider.WaitForElement("#resource-duplicates");
        page.Find(".resource-data textarea").Input("Типы");
        page.Find(".resource-data textarea").Input("Тип");
        await provider.FindAll("button").Single(b => b.TextContent.Trim() == "Ресурса нет в списке").ClickAsync(new MouseEventArgs());
        await opening.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, db.CommandLog.Count);
        Assert.True(page.FindComponent<ResourceCard>().Instance.Modified);
    }

    /// <summary>Исключение собственной записи, фильтр расстояния, границы имени и ключа.</summary>
    [Fact]
    public async Task DuplicateLimits()
    {
        using var remote = new ScriptedConnection(new([Script.Rows(
            Script.Row(("Id", 7), ("Distance", 0)), Script.Row(("Id", 8), ("Distance", 2)),
            Script.Row(("Id", 9), ("Distance", 3)))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var input = ResourceNode.ValidateCard(new string('Я', 250), new string('A', 250), "0");
        var result = await ResourceSearch.DuplicatesAsync(db, new ResourceQuery(new(), new(false,false,[]), "", false), 7, input.Name, input.Latin, default);
        Assert.Equal(8, Assert.Single(result).Id);
        Assert.Contains("ABS(LEN(n.Caption)-LEN(@key))<3", remote.CommandLog.Single());
        Assert.Contains("@key varchar(500)", remote.CommandLog.Single());
        Assert.Throws<FormatException>(() => ResourceNode.ValidateCard(new string('Я', 251), "", "0"));
    }

    /// <summary>Прямое право можно назначить и отменить без изменения прав предков и самого оператора.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeparateRightsHonorSourceAndIdentity(bool reverse)
    {
        const int id = int.MaxValue;
        ResourceRight[] original = [new() { EmployeeId = 4, ResourceId = 7, Admin = true },
            new() { EmployeeId = 10, ResourceId = 7 }, new() { EmployeeId = 10, ResourceId = id, Admin = true }];
        if (reverse) Array.Reverse(original);
        var rights = new ResourceRights(id, 4, original, [new(4,"Админ",true,true),new(10,"Прямое",true,false)],
            [new(10,"Предок",false,false,"Автор")]);
        rights.Set(4, "Админ", false);
        rights.Set(22, "Новый", false);
        rights.Set(22, "Новый", true);
        Assert.True(rights.Rows().Single(x => x.EmployeeId == 22).Admin);
        rights.Set(22, "Новый", false);
        Assert.False(rights.Rows().Single(x => x.EmployeeId == 22).Admin);
        rights.Set(22, "Новый", null);
        Assert.False(rights.Modified);
        rights.Set(10, "Прямое", null);
        var inherited = rights.Rows().Single(x => x.EmployeeId == 10);
        Assert.True(inherited.Inherited);
        Assert.False(inherited.Admin);
        Assert.Equal("Автор", inherited.Editor);
        Assert.Contains(id.ToString(), rights.Changes());
    }

    /// <summary>Отказ в отдельной транзакции не применяет локальный снимок и не пишет реквизиты ресурса.</summary>
    [Fact]
    public async Task StaleRightsAndScaleBatchFailClosed()
    {
        using var remote = new ScriptedConnection(new([Script.Rows(), Script.Rows()]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        var row = new ResourceNode { Id = 7, Editable = true };
        var rights = new ResourceRights(7, 4, [new() { ResourceId = 1, EmployeeId = 4, Admin = true }],
            [new(4, "Администратор", true, true)]);
        rights.Set(12, "Новый", false);
        await Assert.ThrowsAsync<FormatException>(() => row.SaveLinksAsync(db,4,rights.Changes(),null));
        Assert.True(rights.Modified);
        var state = new ResourceScales(7);
        ResourceUsage[] links = [new() { Id = 1, PersonId = 2, Scale = 8 }, new() { Id = 2, PersonId = 5, Scale = 1 }];
        state.Load(links, [2]);
        state.Edit(links[0], "0", true);
        state.Edit(links[1], "9");
        Assert.Throws<FormatException>(() => state.Changes(7));
        state.Edit(links[1], "8");
        await Assert.ThrowsAsync<FormatException>(() => row.SaveLinksAsync(db,4,null,state.Changes(7)));
        Assert.True(state.Modified);
        Assert.Equal(8, state.Effective(3));
        Assert.Equal(2, remote.CommandLog.Count);
        Assert.All(remote.CommandLog, query =>
        {
            Assert.Contains("ROLLBACK TRANSACTION", query);
            Assert.Contains("@@ROWCOUNT<>@expected", query);
            Assert.DoesNotContain("SET РесурсРус", query);
        });
    }
    /// <summary>Прямая запись остаётся видимой, даже когда процедура вернула только предков.</summary>
    [Fact]
    public async Task RightsMissingFromProcedureAreNotLost()
    {
        using var remote = new ScriptedConnection(new([Script.Rows(
            Script.Row(("EmployeeId", 4), ("ResourceId", 2), ("Admin", true), ("EditorId", 4)),
            Script.Row(("EmployeeId", 6335), ("ResourceId", 207), ("Admin", false), ("EditorId", 4)))]), false);
        using var directory = new ScriptedConnection(new([Script.Rows(Script.Row(("Id", 6335), ("Name", "Получатель")),
            Script.Row(("Id", 4), ("Name", "Редактор")))]), false);
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote);
        using var users = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => directory);
        var rights = await ResourceRights.ReadAsync(db, 207, 4, [new(4, "Редактор", true, true)], users: users);
        var row = Assert.Single(rights.Rows(), x => x.EmployeeId == 6335);
        Assert.Equal("Получатель", row.Name);
        Assert.Equal("Редактор", row.Editor);
        Assert.False(row.Inherited);
        Assert.False(row.Admin);
        Assert.False(rights.Modified);
        Assert.Single(directory.CommandLog);
    }

    /// <summary>Прямая связь замещает только свою категорию. Выбор без назначения не меняет БД.</summary>
    [Fact]
    public async Task MixedCategoriesProtectInheritedTypes()
    {
        await using var ctx = new BunitContext();
        Prepare(ctx, [], "");
        var rows = Script.Rows(
            Script.Row(("Id", 1), ("CategoryId", 7), ("Name", "Собственный"), ("Category", "А"), ("Direct", true), ("Inherited", false)),
            Script.Row(("Id", 2), ("CategoryId", 7), ("Name", "Замещённый"), ("Category", "А"), ("Direct", false), ("Inherited", true)),
            Script.Row(("Id", 3), ("CategoryId", 8), ("Name", "Родительский"), ("Category", "Б"), ("Direct", false), ("Inherited", true)),
            Script.Row(("Id", 4), ("CategoryId", 7), ("Name", "Доступный"), ("Category", "А"), ("Direct", false), ("Inherited", false)),
            Script.Row(("Id", 5), ("CategoryId", 8), ("Name", "Чужой"), ("Category", "Б"), ("Direct", false), ("Inherited", false)));
        using var remote = new ScriptedConnection(new([rows]), false);
        ctx.Services.AddSingleton(new ResourceDetails(new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote)));
        var page = ctx.Render<ResourceTypes>(x => x.Add(c => c.Row, new ResourceNode { Id = 220, Editable = true }));
        var grid = page.WaitForElement("#resource-types").TextContent;
        Assert.Contains("Собственный", grid);
        Assert.Contains("Родительский", grid);
        Assert.DoesNotContain("Замещённый", grid);
        var remove = Assert.Single(page.FindAll("button[aria-label='Удалить тип']"));
        Assert.Contains("Собственный", remove.Closest("tr")!.TextContent);
        await page.Find(".clay-select-button").ClickAsync(new MouseEventArgs());
        var item = Assert.Single(page.FindAll(".clay-select-option"));
        Assert.Contains("Доступный", item.TextContent);
        await item.ClickAsync(new MouseEventArgs());
        Assert.Single(remote.CommandLog);
    }

    /// <summary>Явный выбор типа из штатного списка записывается один раз и отражается в гриде.</summary>
    [Fact]
    public async Task TypeChoicePersistsAndReloads()
    {
        await using var ctx = new BunitContext();
        Prepare(ctx, [], "");
        static ScriptEntry Types(bool assigned) => Script.Rows(Script.Row(("Id", 9), ("CategoryId", 2),
            ("Name", "Тара"), ("Category", "Ресторан"), ("Direct", assigned), ("Inherited", false)));
        using var remote = new ScriptedConnection(new([Types(false), Script.Rows(Script.Row(("value", 1))), Types(true)]), false);
        ctx.Services.AddSingleton(new ResourceDetails(new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => remote)));
        var page = ctx.Render<ResourceTypes>(x => x.Add(c => c.Row, new ResourceNode { Id = 220, Editable = true }));
        await page.Find(".clay-select-button").ClickAsync(new MouseEventArgs());
        Assert.Contains("Ресторан", page.WaitForElement(".clay-select-option").TextContent);
        await page.Find(".clay-select-option").ClickAsync(new MouseEventArgs());
        Assert.Single(remote.CommandLog);
        await page.FindAll("button").Single(x => x.TextContent.Trim() == "Назначить").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => Assert.Contains("Тара", page.Find("#resource-types").TextContent));
        Assert.Single(page.FindAll("button[aria-label='Удалить тип']"));
        Assert.Equal(3, remote.CommandLog.Count);
        Assert.Equal(9, remote.ParameterLog[1]["TypeId"]);
        Assert.Equal(220, remote.ParameterLog[1]["Id"]);
    }
}
