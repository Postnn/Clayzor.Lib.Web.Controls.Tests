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
        internal readonly ScriptedConnection Db, Users;
        internal readonly ClayErrorService Errors = new();
        internal Screen(params ScriptEntry[] entries) : this("StoreExcept=91&StoreType=2", entries) { }

        internal Screen(string query, params ScriptEntry[] entries) : this(query,null,entries) { }

        internal Screen(string query, Queue<ScriptEntry>? userScript, ScriptEntry[] entries, Func<System.Data.Common.DbCommand,ScriptEntry>? respond=null)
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
            Db = new ScriptedConnection(new(entries), false){ Respond=respond };
            var users = Users = new ScriptedConnection(userScript ?? new([Script.Rows(Script.Row(("КодСотрудника", 3),
                ("Сотрудник", "Тестов Оператор"))), Script.Rows(), Script.Rows(), Actor(), Script.NonQuery(), Actor(), Script.NonQuery(),
                Actor(), Script.NonQuery(), Actor(), Script.NonQuery()]), false);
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
            Page.WaitForElement(".clay-grid-search input");
        }

        internal void FindStores() => Page.Find(".store-grid-form").Submit();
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
            var grid = Page.FindComponent<ClayGrid<object>>().Instance;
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
        await view.Page.Find(".store-grid-form").SubmitAsync();
        await view.Resize(size);
        view.Check(1,size,11);
        await view.Page.Find(".store-grid-form").SubmitAsync();
        view.Check(1,size,9);
        if (size < 9)
        {
            var buttons = view.Page.FindAll(".clay-grid-paginator button");
            Assert.True(buttons.Count >= 4, "Есть следующая страница, но ClayGrid скрыл навигацию.");
            await buttons[^2].ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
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

    /// <summary>Порядок отрисованных заголовков сохраняется при смене размера и страницы.</summary>
    [Fact]
    public async Task ReorderedHeadersSurviveResize()
    {
        await using var view = new Screen(Rows(51), Rows(51,1,20), Rows(51,21,20));
        view.FindStores();
        string[] Headers() => view.Page.FindAll("#stores-search thead [data-col-sql][draggable=true]")
            .Select(h => h.TextContent.Trim()).ToArray();
        Assert.Equal(["Тип склада", "Место хранения", "Отделение/Филиал", "Название", "IBAN", "Ресурс/Валюта", "Хранитель", "Распорядитель", "Подразделение распорядителя", "Примечание", "Начало действия", "Конец действия", "Код договора", "Код склада"], Headers());
        var grid = view.Page.FindComponent<ClayGrid<object>>();
        await grid.InvokeAsync(() => grid.Instance.OnColumnDrop("Iban", "Name", true));
        string[] reordered = ["Тип склада", "Место хранения", "Отделение/Филиал", "IBAN", "Название", "Ресурс/Валюта", "Хранитель", "Распорядитель", "Подразделение распорядителя", "Примечание", "Начало действия", "Конец действия", "Код договора", "Код склада"];
        Assert.Equal(reordered, Headers());
        await view.Resize(20);
        view.Check(1,20,51);
        Assert.Equal(reordered, Headers());
        view.Next();
        view.Check(2,20,51);
        Assert.Equal(reordered, Headers());
    }

    private sealed class DelayedReader(bool fail) : ScriptedDataReader(Rows(73,1,20).Rows!)
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Delivered;

        /// <summary>Имитирует провайдер, продолжающий чтение после запроса отмены.</summary>
        public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            using var registration = cancellationToken.Register(() => Cancelled.TrySetResult());
            Started.TrySetResult();
            await Release.Task;
            if (fail) throw SqlExceptionFactory.Create(547, "stale fixture");
            if (!Read()) return false;
            Delivered++;
            return true;
        }

        /// <inheritdoc />
        public override Task<bool> NextResultAsync(CancellationToken cancellationToken) => Task.FromResult(false);
    }

    /// <summary>Старое чтение удерживает семафор до ответа или ошибки, следующее ещё не завершено.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ObsoleteReaderIgnoresCancellation(bool fail)
    {
        var stale = new DelayedReader(fail);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var view = new Screen(Rows(51), new ScriptEntry { ReaderFactory = () => stale },
            new ScriptEntry { Rows = Rows(33,1,10).Rows, Started = started, Release = release });
        view.FindStores();
        var timeout = TimeSpan.FromSeconds(5);
        var older = view.Resize(20);
        Task current = Task.CompletedTask;
        try
        {
            await stale.Started.Task.WaitAsync(timeout);
            current = view.Resize(10);
            await stale.Cancelled.Task.WaitAsync(timeout);
            Assert.False(started.Task.IsCompleted);
            Assert.Equal(2, view.Db.CommandLog.Count);
            stale.Release.TrySetResult();
            await older.WaitAsync(timeout);
            await started.Task.WaitAsync(timeout);
            Assert.Equal(fail ? 0 : 20, stale.Delivered);
            Assert.Equal(fail, view.Errors.HasError);
            var grid = view.Page.FindComponent<ClayGrid<object>>().Instance;
            Assert.True(grid.Loading);
            Assert.NotEmpty(view.Page.FindAll("[aria-label='Загрузка складов']"));
            Assert.Equal(51, grid.TotalCount);
            Assert.Equal(Enumerable.Range(1, 50), grid.Items.Cast<Clayzor.Lib.Entities.Entity>().Select(row => row.Id));
            Assert.Contains("Склад-50!", view.Page.Find("#stores-search tbody").TextContent);
            Assert.Equal(10, view.Page.FindComponent<MudNumericField<int>>().Instance.Value);
            Assert.Contains("Всего: 51", view.Page.Find(".clay-grid-paginator").TextContent);
        }
        finally
        {
            stale.Release.TrySetResult();
            release.TrySetResult();
            await Task.WhenAll(older, current).WaitAsync(timeout);
        }
        view.Check(1,10,33);
        Assert.Contains("Всего: 33", view.Page.Find(".clay-grid-paginator").TextContent);
        Assert.False(view.Page.FindComponent<ClayGrid<object>>().Instance.Loading);
        Assert.Empty(view.Page.FindAll("[aria-label='Загрузка складов']"));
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
        var input = view.Page.Find(".clay-grid-search input");
        Assert.Equal("Москва", input.GetAttribute("value"));
        Assert.Equal("Поиск...",input.GetAttribute("placeholder"));
    }

    /// <summary>После ошибки чтения повторный запрос сохраняет ограничения и текст.</summary>
    [Fact]
    public async Task RetryWithScope()
    {
        await using var view = new Screen(Rows(11), Script.Error(SqlExceptionFactory.Create(547,"fixture")), Rows(5));
        await Store146Screen.Type(view.Page,"А");
        view.FindStores();
        Assert.True(view.Errors.HasError);
        Assert.Empty(view.Page.FindAll("#stores-search [data-store-id]"));
        view.FindStores();
        view.Check(1,50,5);
        Assert.All(view.Db.ParameterLog, args =>
        {
            Assert.Equal("%А%", args["Pattern"]);
            Assert.Equal(91, args["Excluded1"]);
            Assert.Equal(2, args["Types1"]);
        });
    }

    /// <summary>Ограничения из адреса проходят через кнопку поиска до DS_person и таблицы.</summary>
    [Fact]
    public async Task ModernConditions()
    {
        await using var view = new Screen("StoreSrchManager=7&StoreSrchResults=5&StoreSrchIban=ABC",Rows(8,1,5),Rows(8,6,5));
        view.FindStores();
        view.Check(1,5,8);
        view.Next();
        view.Check(2,5,8);
        Assert.All(view.Db.ParameterLog,args =>
        {
            Assert.Contains(7,args.Values);
            Assert.Contains("%ABC%",args.Values);
        });
        Assert.All(view.Db.CommandLog,sql => Assert.Contains("КодРаспорядителя IN",sql));
    }

    /// <summary>Обычный каталог сохраняет принятый текст один раз и отличает очистку от пропуска.</summary>
    [Fact]
    public async Task PersonalChanges()
    {
        await using var view = new Screen("clid=11",Rows(1),Rows(1),Rows(1));
        Assert.DoesNotContain(view.Users.CommandLog,x=>x.Contains("INSERT"));
        await Store146Screen.Type(view.Page,"тест");
        view.FindStores();
        await Store146Screen.Type(view.Page,"");
        Assert.Equal(4,view.Users.CommandLog.Count(x=>x.Contains("INSERT")));
        var changes = view.Users.ParameterLog.Where(x=>Equals(x.GetValueOrDefault("Name"),"StoreSrchText")).ToArray();
        Assert.Equal(2,changes.Length);
        Assert.Equal(new[]{"Text",""},view.Users.ParameterLog.Where(x=>Equals(x.GetValueOrDefault("Name"),"StoreSrchChecked")).Select(x=>x["Value"]));
        Assert.Equal("тест",changes[0]["Value"]);
        Assert.Equal("",changes[1]["Value"]);
        Assert.All(changes,x=>Assert.Equal(11,x["Clid"]));
    }

    /// <summary>Совпадение текста после А → Б → А не делает предыдущую страницу актуальной.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public async Task TextRoundTrip(bool fail)
    {
        var old = new DelayedReader(fail);
        int requests=0;
        await using var view = new Screen("Search=A&StoreManager=7",null,[],cmd=>
        {
            // Отменённый Б может не дойти до соединения, пока его занимает первый А.
            var number=Interlocked.Increment(ref requests);
            if (number==1) return Rows(51);
            if (number==2) return new ScriptEntry { ReaderFactory=()=>old };
            return cmd.Parameters["Pattern"].Value switch
            {
                "%B%" => Rows(2), "%A%" => Rows(3), "%C%" => Rows(4),
                _ => throw new InvalidOperationException()
            };
        });
        view.FindStores();
        var pending = view.Resize(20);
        Task latest=Task.CompletedTask, middle=Task.CompletedTask;
        try
        {
            await old.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            middle=Store146Screen.Type(view.Page,"B");
            await old.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            view.Page.WaitForAssertion(()=>Assert.Empty(view.Page.FindAll("#stores-search [data-store-id]")));
            latest=Store146Screen.Type(view.Page,"A");
        }
        finally
        {
            old.Release.TrySetResult();
            await Task.WhenAll(pending,middle,latest).WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal("%A%",view.Db.ParameterLog.Last()["Pattern"]);
        view.Check(1,20,3);
        await Store146Screen.Type(view.Page,"C");
        view.Check(1,20,4);
        Assert.Equal("%C%",view.Db.ParameterLog.Last()["Pattern"]);
        Assert.All(view.Db.ParameterLog, args => Assert.Contains(7,args.Values));
        Assert.DoesNotContain(view.Users.CommandLog,x=>x.Contains("INSERT"));
    }

    /// <summary>Унаследованная последняя галочка не удаляется молча.</summary>
    [Fact]
    public async Task InheritedLastFlag()
    {
        Queue<ScriptEntry> users=new([Actor(),Script.Rows(),Script.Rows(
            Script.Row(("Name","StoreSrchText"),("Value","PERSONAL"),("Inherited","COMMON")),
            Script.Row(("Name","StoreSrchChecked"),("Value","Text"),("Inherited","Text")))]);
        await using var view=new Screen("clid=11",users,[Rows(2)]);
        await Store146Screen.Type(view.Page,"");
        Assert.Contains("только в этом окне",view.Page.Markup);
        Assert.DoesNotContain(view.Users.CommandLog,x=>x.Contains("INSERT"));
        Assert.DoesNotContain(" LIKE ",view.Db.CommandLog.Single());
    }

    /// <summary>Повреждённая сортировка не заявлена как применённая, настройка не перезаписывается.</summary>
    [Fact]
    public async Task RejectedOrder145()
    {
        Queue<ScriptEntry> users=new([Actor(),Script.Rows(),Script.Rows(Script.Row(("Name","StoreSrchSort"),("Value","invalid DESC")))]);
        await using var view=new Screen("clid=11",users,[Rows(2)]);
        view.FindStores();
        Assert.DoesNotContain("invalid DESC",view.Page.Markup);
        Assert.Contains("ORDER BY Склад, КодСклада",view.Db.CommandLog.Single());
        Assert.DoesNotContain(view.Users.CommandLog,x=>x.Contains("INSERT"));
    }

    private static ScriptEntry Actor(int id=3) => Script.Rows(Script.Row(("КодСотрудника",id),("Сотрудник","Тест")));

    /// <summary>Остаток общего текста после удаления личного ключа не должен сужать выдачу.</summary>
    [Fact]
    public async Task ProfileOff145()
    {
        Queue<ScriptEntry> users=new([Actor(),Script.Rows(),Script.Rows(
            Script.Row(("Name","StoreSrchText"),("Value","COMMON")),
            Script.Row(("Name","StoreSrchChecked"),("Value","Manager")),
            Script.Row(("Name","StoreSrchManager"),("Value","7")))]);
        await using var view=new Screen("clid=11",users,[Rows(2)]);
        view.FindStores();
        Assert.DoesNotContain(" LIKE ",Assert.Single(view.Db.CommandLog));
        Assert.Contains("КодРаспорядителя IN",view.Db.CommandLog[0]);
        Assert.Equal("",view.Page.Find("input").GetAttribute("value"));
        view.Check(1,50,2);
    }

    /// <summary>Триггер удаляет пустое значение. Новая форма видит унаследованное значение без флага Text.</summary>
    [Fact]
    public async Task ReopenAfterDelete()
    {
        var table = new Dictionary<(int User,int Client,string Name),string>();
        foreach (var u in new[]{3,4})
        {
            table[(u,0,"StoreSrchText")]=u==3 ? "COMMON" : "OTHER";
            table[(u,0,"StoreSrchChecked")]="Manager,Text";
            table[(u,0,"StoreSrchManager")]="7";
        }
        table[(3,11,"StoreSrchText")]="PERSONAL";
        table.Remove((4,0,"StoreSrchText"));
        Screen Open(int user,int client)
        {
            var defaults = new Dictionary<string,string> { ["StoreSrchText"]="DEFAULT", ["StoreSrchChecked"]="Text" };
            var effective = new Dictionary<string,string>(defaults);
            foreach (var pair in table.Where(x=>x.Key.User==user && x.Key.Client==0))
                effective[pair.Key.Name]=pair.Value;
            var inherited = new Dictionary<string,string>(effective);
            foreach (var pair in table.Where(x=>x.Key.User==user && x.Key.Client==client))
                effective[pair.Key.Name]=pair.Value;
            var rows=effective.Select(x=>Script.Row(("Name",x.Key),("Value",x.Value),
                ("Inherited",inherited.GetValueOrDefault(x.Key)))).ToArray();
            Queue<ScriptEntry> users=new([Actor(user),Script.Rows(),Script.Rows(rows)]);
            for (var i=0;i<6;i++)
            {
                users.Enqueue(Actor(user));
                users.Enqueue(new ScriptEntry { SetNonQueryOutputs = args =>
                {
                    var key=(user,(int)args["Clid"].Value!,(string)args["Name"].Value!);
                    var value=(string)args["Value"].Value!;
                    if (value=="") table.Remove(key);
                    else table[key]=value;
                }});
            }
            return new Screen($"clid={client}",users,[Rows(2),Rows(1)]);
        }
        await using (var view=Open(3,11))
        {
            var field=view.Page.Find(".clay-grid-search input");
            Assert.Equal("PERSONAL",field.GetAttribute("value"));
            await Store146Screen.Type(view.Page,"");
            Assert.DoesNotContain(" LIKE ",view.Db.CommandLog.Single());
            Assert.False(table.ContainsKey((3,11,"StoreSrchText")));
            Assert.Equal("Manager",table[(3,11,"StoreSrchChecked")]);
        }
        foreach(var (user,client,expected) in new[]{(3,11,""),(3,12,"COMMON"),(4,11,"DEFAULT"),(3,11,"")})
        {
            await using var view=Open(user,client);
            Assert.Equal(expected,view.Page.Find(".clay-grid-search input").GetAttribute("value"));
            view.FindStores();
            Assert.Equal(expected!="",view.Db.CommandLog.Single().Contains(" LIKE "));
            Assert.Contains("КодРаспорядителя IN",view.Db.CommandLog.Single());
            Assert.DoesNotContain(view.Users.CommandLog,x=>x.Contains("INSERT"));
        }
        await using (var view=Open(3,11))
        {
            await Store146Screen.Type(view.Page,"B");
        }
        await using var restored=Open(3,11);
        Assert.Equal("B",restored.Page.Find(".clay-grid-search input").GetAttribute("value"));
        Assert.Equal("Manager,Text",table[(3,11,"StoreSrchChecked")]);
    }

    /// <summary>Повторный ввод в том же окне во время первого INSERT не теряет владельца записи.</summary>
    [Theory, InlineData(false,false), InlineData(true,false), InlineData(false,true)]
    public async Task PendingWrite145(bool fail,bool navigate)
    {
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue<ScriptEntry> users=new([Actor(),Script.Rows(),Script.Rows(Script.Row(("Name","StoreSrchChecked"),("Value","Text"))),
            Actor(),new ScriptEntry{ Started=started, Release=release, Exception=fail?SqlExceptionFactory.Create(547,"fixture"):null }]);
        if (navigate) users.Enqueue(Script.Rows(Script.Row(("Name","StoreSrchChecked"),("Value","Text"))));
        for (int i=0;i<3;i++){ users.Enqueue(Actor()); users.Enqueue(Script.NonQuery()); }
        await using var view=new Screen("clid=11",users,[Rows(1),Rows(2),Rows(3)]);
        var first=Store146Screen.Type(view.Page,"A");
        var next=Task.CompletedTask;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (navigate)
            {
                ((FakeNavigationManager)view.Services.GetRequiredService<NavigationManager>()).NavigateTo("http://localhost/Search?clid=12");
                view.Page.Render();
                Assert.Empty(view.Page.FindAll(".store-grid-form"));
            }
            else
            {
                next=Store146Screen.Type(view.Page,"B");
                view.Page.WaitForAssertion(()=>Assert.Equal(2,view.Db.CommandLog.Count));
            }
            Assert.Single(view.Users.CommandLog,x=>x.Contains("INSERT"));
        }
        finally { release.TrySetResult(); await Task.WhenAll(first,next).WaitAsync(TimeSpan.FromSeconds(5)); }
        view.Page.WaitForElement(".clay-grid-search input");
        if (!navigate) view.Check(1,50,2);
        await Store146Screen.Type(view.Page,"C");
        Assert.Equal("%C%",view.Db.ParameterLog.Last()["Pattern"]);
        var writes=view.Users.ParameterLog.Where(x=>x.ContainsKey("Name")).ToArray();
        Assert.Equal(fail ? 1 : navigate ? 2 : 3,writes.Length);
        Assert.Equal(11,writes[0]["Clid"]);
        Assert.Equal(navigate ? 12 : 11,writes.Last()["Clid"]);
        Assert.Equal(fail ? "A" : "C",writes.Last()["Value"]);
    }
}
