using System.Data.Common;
using System.Reflection;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.DynamicGrid;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Settings;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>
/// CGFR1.1 bUnit lifecycle tests (CGFR1.1 §8–§15).
/// Реальный Blazor render через <c>_ctx.Render&lt;T&gt;()</c> + <c>cut.Render(p =&gt; ...)</c>.
/// Фейковый DB через <c>ScriptedConnection</c> + internal seam <c>DbManager</c>.
/// Все сервисы регистрируются ДО первого render.
/// </summary>
public class ClayGridReinitTests : IDisposable
{
    private readonly TestContext _ctx = new();
    private readonly FakeNavigationManager _nav;
    private readonly ClayErrorService _errorService = new();
    private readonly ClayGridDynamicSettings _settings = new()
    {
        ConnectionStringName = "DefaultConnection",
        SettingsTable = "ClayGridSettings",
        ColumnsTable = "ClayGridColumns",
        UserParamsTable = "ClayGridUserParams",
        UserSharedParamsTable = "ClayGridUserSharedParams",
        UserParamsShared = "ClayGridUserParamsShared",
        GridIdQueryParam = "id",
        ClientIdQueryParam = "CLID",
    };
    private static readonly ClayGridSchemaMap Schema = new();

    // Один ScriptedConnection на тест — обе очереди (A + B) кладутся в него подряд.
    // DbManager кеширует DbConnection → переиспользование одного экземпляра корректно.
    private ScriptedConnection? _currentConn;
    private Queue<ScriptEntry> _globalQueue = new();

    public ClayGridReinitTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.AddMudServices();
        _ctx.Services.AddMudExtensions();
        _ctx.Services.AddSingleton<ISqlErrorHandler>(_errorService);
        _ctx.Services.AddSingleton<ClayErrorService>(_errorService);
        _ctx.Services.AddSingleton(new ClayAppSettings());
        _ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        _ctx.Services.AddSingleton(Options.Create(_settings));
        _ctx.Services.AddSingleton<IJSRuntime>(new FakeJSRuntime());
        _ctx.Services.AddSingleton<Clayzor.Lib.Web.Controls.Services.ClayFormWindowService>(sp =>
            new(sp.GetRequiredService<IJSRuntime>()));
        _nav = new FakeNavigationManager();
        _ctx.Services.AddSingleton<NavigationManager>(_nav);
        var conn = new ScriptedConnection(_globalQueue);
        _currentConn = conn;
        _ctx.Services.AddSingleton<DbManager>(_ =>
            new DbManager("Server=test", _errorService, () => conn));
    }

    /// <summary>Dynamic использует штатный счётчик и соблюдает явное отключение пагинации.</summary>
    [Theory]
    [InlineData(0, 50, true, false)]
    [InlineData(0, 50, true, true)]
    [InlineData(8, 5, true, false)]
    [InlineData(8, 5, true, true)]
    [InlineData(51, 5, false, false)]
    [InlineData(51, 5, false, true)]
    [InlineData(0, 50, false, true)]
    [InlineData(8, 5, false, true)]
    public void G1Dynamic(int total, int size, bool enabled, bool showTotal)
    {
        var script = BuildInitScript(101, "Список", "SELECT * FROM A", "ColumnA", "Колонка", 1);
        script[5] = Script.Scalar(total);
        script[6] = Script.Rows(Enumerable.Range(1, Math.Min(total, size))
            .Select(i => Script.Row(("ID", i), ("ColumnA", $"Строка-{i}"))).ToArray());
        AppendScript(script);
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");
        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p => p.Add(c => c.Options,
            new ClayGridOptions { Dynamic = true, PageSize = size, ShowPagination = enabled,
                ShowTotalWhenPagerHidden = showTotal }));
        cut.WaitForAssertion(() =>
        {
            Assert.Empty(_globalQueue);
            Assert.Empty(cut.FindAll(".clay-grid-error"));
            Assert.Equal(total, cut.Instance.TotalCount);
            Assert.Equal(Math.Min(total, size), cut.Instance.Items.Count());
            Assert.Equal(enabled ? 1 : 0, cut.FindAll(".clay-grid-paginator").Count);
            Assert.Equal(enabled ? 1 : 0, cut.Find(".clay-grid").TextContent.Split("Всего:").Length - 1);
            if (!enabled) return;
            var panel = cut.Find(".clay-grid-paginator").TextContent;
            Assert.Contains($"Всего: {total} записей", panel);
            Assert.Contains(total == 0 ? "Стр. 1 из 1" : "Стр. 1 из 2", panel);
        });
        if (enabled && total == 8)
        {
            AppendScript([Script.Scalar(8), Script.Rows(Enumerable.Range(6, 3)
                .Select(i => Script.Row(("ID", i), ("ColumnA", $"Строка-{i}"))).ToArray())]);
            cut.FindAll(".clay-grid-paginator button")[^2].Click();
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Стр. 2 из 2", cut.Find(".clay-grid-paginator").TextContent);
                Assert.Equal(3, cut.FindAll("tbody tr").Count);
                Assert.Contains("Строка-8", cut.Find("tbody").TextContent);
            });
        }
    }

    public void Dispose()
    {
        try { _ctx.Dispose(); } catch { }
    }

    // ═══ DB scripting ═══════════════════════════════════════════════════════════

    private static List<ScriptEntry> BuildInitScript(int gridId, string title, string selectSql,
        string columnName, string columnHeader, int columnId, int totalCount = 0,
        string? urlKey = null, string? savedFilter = null, bool secondColumn = false, bool rowForms = false)
    {
        var s = Schema.Settings;
        var c = Schema.Columns;
        var columnRows = new List<Dictionary<string, object?>>
        {
            Script.Row((c.ColumnId, columnId), (c.GridId, gridId), (c.Column, columnName),
                (c.Header, columnHeader), (c.UrlKey, urlKey is null ? DBNull.Value : urlKey), (c.Order, 1),
                (c.Format, DBNull.Value), (c.Type, 2)),
        };
        if (secondColumn)
            columnRows.Add(Script.Row((c.ColumnId, columnId + 1), (c.GridId, gridId),
                (c.Column, "ColB"), (c.Header, "Колонка B"), (c.UrlKey, DBNull.Value), (c.Order, 2),
                (c.Format, DBNull.Value), (c.Type, 2)));
        return new List<ScriptEntry>
        {
            Script.Rows(Script.Row((s.GridId, gridId), (s.Title, title), (s.Icon, DBNull.Value),
                (s.Sql, selectSql), (s.Id, "ID"), (s.IdName, DBNull.Value),
                (s.EditForm, rowForms ? "/Equipment/Edit" : DBNull.Value),
                (s.NewForm, rowForms ? "/Equipment/New" : DBNull.Value), (s.SqlDelete, DBNull.Value))),
            Script.Rows(Script.Row(("Column1", 0))),
            Script.Rows(columnRows.ToArray()),
            savedFilter is null
                ? Script.Rows()
                : Script.Rows(Script.Row((Schema.UserParams.Name, $"flt{gridId}"),
                    (Schema.UserParams.Value, savedFilter))),
            Script.Rows(), // shared check
            Script.Rows(Script.Row(("cnt", totalCount))),
            Script.Rows(),
            Script.NonQuery(),
        };
    }

    /// <summary>Добавляет записи в глобальную очередь и возвращает shared-connection для CommandLog.</summary>
    private ScriptedConnection AppendScript(IEnumerable<ScriptEntry> entries)
    {
        foreach (var e in entries)
            _globalQueue.Enqueue(e);
        return _currentConn!;
    }

    // ═══ Reflection ═════════════════════════════════════════════════════════════

    private static T? GetFld<T>(object instance, string name)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        for (var t = instance.GetType(); t is not null; t = t.BaseType)
            if (t.GetField(name, flags)?.GetValue(instance) is T tv) return tv;
        return default;
    }

    /// <summary>Definition load count из ScriptedConnection.CommandLog.</summary>
    private static int DefCount(ScriptedConnection conn) =>
        conn.CommandLog.Count(c => c.Contains("FROM [ClayGridSettings]"));

    // ═══ Тесты ═════════════════════════════════════════════════════════════════

    /// <summary>Ошибка SQL не разрывает render/circuit и может быть повторена той же компонентой.</summary>
    [Fact]
    public void SqlError_ShowsRecoverableAlertAndRetriesSameInstance()
    {
        AppendScript([Script.Error(SqlExceptionFactory.Create(208, "Invalid object"))]);
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");

        var bar = _ctx.Render<Clayzor.Lib.Web.Controls.Components.ClayErrorBar>();
        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(parameters =>
            parameters.Add(component => component.Options, new ClayGridOptions { Dynamic = true }));

        Assert.Contains("Не удалось загрузить данные запроса Список #101.", cut.Markup);
        Assert.DoesNotContain("Invalid object", cut.Markup);
        Assert.Empty(cut.FindAll(".clay-grid-error .clay-error-details"));
        Assert.Single(bar.FindAll(".clay-error-bar"));
        Assert.Contains("Invalid object", bar.Markup);
        bar.Find(".clay-error-details").Click();
        Assert.Contains("Строка подключения", bar.Markup);
        Assert.Contains("test", bar.Markup);
        Assert.False(GetFld<bool>(cut.Instance, "_isExporting"));
        var instance = cut.Instance;

        AppendScript(BuildInitScript(101, "Grid A", "SELECT * FROM A", "ColumnA", "Колонка A", 1));
        cut.Find(".clay-grid-retry").Click();
        cut.WaitForState(() => _globalQueue.Count == 0, TimeSpan.FromSeconds(10));

        Assert.Same(instance, cut.Instance);
        Assert.NotNull(cut.Instance.GetColumnMeta("ColumnA"));
        Assert.Null(GetFld<string?>(cut.Instance, "_dynamicError"));
    }

    /// <summary>Из строки подключения маскируются только значения Password/Pwd.</summary>
    [Theory]
    [InlineData("Server=sql01;Database=Inventory;User Id=user;Password=secret")]
    [InlineData("Pwd=secret;Server=sql01;Database=Inventory")]
    [InlineData("Server=sql01;Database=Inventory;Password=secret;Broken")]
    public void ConnectionStringError_MaskOnlyPasswordValue(string connectionString)
    {
        var masked = ClayErrorService.SanitizeConnectionString(connectionString);

        Assert.DoesNotContain("secret", masked);
        Assert.Contains("***", masked);
        if (!connectionString.EndsWith(";Broken", StringComparison.Ordinal))
        {
            Assert.Contains("sql01", masked);
            Assert.Contains("Inventory", masked);
        }
    }

    /// <summary>Integrated Security не добавляет отсутствующий пароль в сообщение.</summary>
    [Fact]
    public void ConnectionStringError_DoesNotAddPasswordWhenAbsent()
    {
        var masked = ClayErrorService.SanitizeConnectionString(
            "Server=localhost;Database=Inventory;Integrated Security=true");

        Assert.DoesNotContain("Password", masked, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pwd", masked, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("localhost", masked);
        Assert.Contains("Inventory", masked);
    }

    [Fact]
    public void AtoB_SameInstance_ColumnsReplaced()
    {
        var connA = AppendScript(BuildInitScript(101, "Grid A", "SELECT * FROM A", "ColumnA", "Колонка A", 1));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");

        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p =>
            p.Add(c => c.Options, new ClayGridOptions { Dynamic = true }));
        var instance = cut.Instance;
        Assert.NotNull(instance.GetColumnMeta("ColumnA"));
        Assert.Equal(1, DefCount(connA));
        Assert.NotNull(instance.GetColumnMeta("ColumnA"));

        var connB = AppendScript(BuildInitScript(202, "Grid B", "SELECT * FROM B", "ColumnB", "Колонка B", 2));
        _nav.NavigateTo("http://localhost/?id=202&CLID=2");
        cut.Render(p => p.Add(c => c.Options, new ClayGridOptions { Dynamic = true }));

        Assert.Same(instance, cut.Instance);
        Assert.Null(instance.GetColumnMeta("ColumnA"));
        Assert.NotNull(instance.GetColumnMeta("ColumnB"));
    }

    /// <summary>После переинициализации A→B busy-overlay обязан быть снят.</summary>
    [Fact]
    public void AtoB_BusyOverlayClearedAfterLoad()
    {
        var titles = new List<string>();
        AppendScript(BuildInitScript(101, "Grid A", "SELECT * FROM A", "ColumnA", "Колонка A", 1));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");
        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(parameters =>
            parameters.Add(component => component.Options, new ClayGridOptions { Dynamic = true })
                .Add(component => component.TitleChanged,
                    EventCallback.Factory.Create<string>(this, title => titles.Add(title))));
        cut.WaitForState(() => _globalQueue.Count == 0, TimeSpan.FromSeconds(10));

        AppendScript(BuildInitScript(202, "Grid B", "SELECT * FROM B", "ColumnB", "Колонка B", 2));
        _nav.NavigateTo("http://localhost/?id=202&CLID=2");
        cut.Render(parameters => parameters.Add(component => component.Options, new ClayGridOptions { Dynamic = true }));
        cut.WaitForState(() => _globalQueue.Count == 0, TimeSpan.FromSeconds(10));

        Assert.False(GetFld<bool>(cut.Instance, "_isExporting"));
        Assert.Null(GetFld<string?>(cut.Instance, "_busyLabel"));
        Assert.Equal("Grid B", titles.LastOrDefault());
    }

    /// <summary>Два параллельных запуска одной identity не смешивают колонки и не читают definition дважды.</summary>
    [Fact]
    public async Task ConcurrentSameIdentityInit_UsesSingleDefinitionAndUniqueColumns()
    {
        AppendScript(BuildInitScript(101, "Grid A", "SELECT * FROM A", "ColumnA", "Колонка A", 1));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");
        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(parameters =>
            parameters.Add(component => component.Options, new ClayGridOptions { Dynamic = true }));
        cut.WaitForState(() => _globalQueue.Count == 0, TimeSpan.FromSeconds(10));

        var connection = AppendScript(BuildInitScript(202, "Grid B", "SELECT * FROM B", "ColumnB", "Колонка B", 2));
        var definitionsBeforeB = DefCount(connection);
        _nav.NavigateTo("http://localhost/?id=202&CLID=2");
        var method = typeof(ClayGrid<ClayDynamicRow>).GetMethod("OnParametersSetAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var first = cut.InvokeAsync(() => (Task)method.Invoke(cut.Instance, null)!);
        var second = cut.InvokeAsync(() => (Task)method.Invoke(cut.Instance, null)!);
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
        cut.WaitForState(() => _globalQueue.Count == 0, TimeSpan.FromSeconds(10));

        Assert.Equal(definitionsBeforeB + 1, DefCount(connection));
        var columns = GetFld<List<int>>(cut.Instance, "_columnOrder")!;
        Assert.Equal(columns.Count, columns.Distinct().Count());
        Assert.False(GetFld<bool>(cut.Instance, "_isExporting"));
    }

    [Fact]
    public void SameKey_PresentationChange_NoReinit()
    {
        var conn = AppendScript(BuildInitScript(101, "Original", "SELECT * FROM T", "ColA", "Колонка A", 1, totalCount: 5));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");

        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p =>
            p.Add(c => c.Options, new ClayGridOptions { Dynamic = true, DynamicGridId = 101 }));
        Assert.Equal(1, DefCount(conn));

        cut.Render(p => p.Add(c => c.Options,
            new ClayGridOptions { Dynamic = true, DynamicGridId = 101, Title = "Changed" }));
        Assert.Equal(1, DefCount(conn));
    }

    [Fact]
    public void UrlChange_QueryCache_Refreshes()
    {
        var connA = AppendScript(BuildInitScript(101, "Grid 101", "SELECT * FROM T101", "Col101", "Колонка 101", 1));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");

        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p =>
            p.Add(c => c.Options, new ClayGridOptions { Dynamic = true }));
        Assert.NotNull(cut.Instance.GetColumnMeta("Col101"));

        var connB = AppendScript(BuildInitScript(202, "Grid 202", "SELECT * FROM T202", "Col202", "Колонка 202", 2));
        _nav.NavigateTo("http://localhost/?id=202&CLID=2");
        cut.Render(p => p.Add(c => c.Options, new ClayGridOptions { Dynamic = true }));

        Assert.NotNull(cut.Instance.GetColumnMeta("Col202"));
        Assert.Null(cut.Instance.GetColumnMeta("Col101"));
    }

    [Fact]
    public void SameMutableOptions_DynamicGridIdChanged_Reinit()
    {
        var connA = AppendScript(BuildInitScript(101, "Grid 101", "SELECT * FROM T101", "ColA", "Колонка A", 1));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");

        var options = new ClayGridOptions { Dynamic = true, DynamicGridId = 101 };
        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p => p.Add(c => c.Options, options));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Instance.GetColumnMeta("ColA")));

        options.DynamicGridId = 202;
        var connB = AppendScript(BuildInitScript(202, "Grid 202", "SELECT * FROM T202", "ColB", "Колонка B", 2));
        _nav.NavigateTo("http://localhost/?id=202&CLID=2");
        cut.Render(p => p.Add(c => c.Options, options));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Instance.GetColumnMeta("ColB")));
        Assert.Null(cut.Instance.GetColumnMeta("ColA"));
    }

    /// <summary>Поздний ответ составного фильтра не применяется к другому запросу.</summary>
    [Fact]
    public async Task CompositeFilterDialog_RejectsLateChoiceForAnotherGrid()
    {
        AppendScript(BuildInitScript(101, "Grid A", "SELECT * FROM A", "ColA", "Колонка A", 1));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");
        var provider = _ctx.Render<MudBlazor.MudDialogProvider>();
        var options = new ClayGridOptions { Dynamic = true, DynamicGridId = 101 };
        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p => p.Add(c => c.Options, options));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Instance.GetColumnMeta("ColA")));
        var opened = new TaskCompletionSource<MudBlazor.IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ctx.Services.GetRequiredService<MudBlazor.IDialogService>().DialogInstanceAddedAsync += reference =>
        {
            opened.TrySetResult(reference);
            return Task.CompletedTask;
        };
        var pending = cut.InvokeAsync(() => ((IClayGrid)cut.Instance).OpenCompositeFilterDialog());
        var dialog = await opened.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var connection = AppendScript(BuildInitScript(202, "Grid B", "SELECT * FROM B", "ColB", "Колонка B", 2));
        options.DynamicGridId = 202;
        cut.Render(p => p.Add(c => c.Options, options));
        cut.WaitForState(() => _globalQueue.Count == 0);
        var before = connection.CommandLog.Count;
        await provider.InvokeAsync(() => dialog.Close(MudBlazor.DialogResult.Ok(new ClayFilterGroupNode
        {
            Nodes = { new ColumnFilter { Column = "ColA", Value = "late" } },
        })));
        await pending.WaitAsync(TimeSpan.FromSeconds(4));

        Assert.Empty(GetFld<ClayFilterGroupNode>(cut.Instance, "_filterRoot")!.Nodes);
        Assert.Equal(before, connection.CommandLog.Count);
        Assert.NotNull(cut.Instance.GetColumnMeta("ColB"));
    }

    /// <summary>CGFR1.4: A success → B reinit fails → B retry succeeds на том же instance.
    /// Доказывает через fake DB CommandLog: failed init НЕ коммитит ключ,
    /// повторный render той же identity выполняет повторную инициализацию →
    /// ровно 2 B definition attempts.</summary>
    [Fact]
    public async Task FailedReinit_RetriesSameIdentity_OnSameComponentInstance()
    {
        // ── 1. Grid 101 успешно ──
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");
        var conn = AppendScript(BuildInitScript(101, "Grid A", "SELECT * FROM A", "ColumnA", "Колонка A", 1));

        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p =>
            p.Add(c => c.Options, new ClayGridOptions { Dynamic = true }));
        var instance = cut.Instance;
        Assert.NotNull(instance.GetColumnMeta("ColumnA"));
        int defAfterA = DefCount(conn); // снапшот definition loads после A

        // Дождаться полного завершения async lifecycle A render:
        // RunBusyAsync содержит await Task.Yield() — хвост InitDynamicMode
        // (COUNT/paged/save) выполняется на thread pool ПОСЛЕ возврата Render().
        // Без ожидания хвостовые DB-вызовы A потребляют entries следующего скрипта.
        cut.WaitForState(() => _globalQueue.Count == 0,
            TimeSpan.FromSeconds(10));

        // ── 2. Grid 202: fail + retry в ОДНОЙ очереди (без Clear между рендерами) ──
        // Error: explicit render (definition load). Valid x 8: retry.
        _globalQueue.Clear();
        _globalQueue.Enqueue(Script.Error(new InvalidOperationException("boom")));
        foreach (var e in BuildInitScript(202, "Grid B", "SELECT * FROM B", "ColumnB", "Колонка B", 2))
            _globalQueue.Enqueue(e);
        _nav.NavigateTo("http://localhost/?id=202&CLID=2");

        // Первая B-попытка: definition load падает → исключение из OnParametersSetAsync.
        // bUnit Render() пробрасывает его наружу.
        Assert.Throws<InvalidOperationException>(() =>
            cut.Render(p => p.Add(c => c.Options,
                new ClayGridOptions { Dynamic = true })));

        Assert.Same(instance, cut.Instance);
        Assert.Null(instance.GetColumnMeta("ColumnA"));

        // ── 3. Retry того же Grid 202 — без try/catch, должен преуспеть ──
        cut.Render(p => p.Add(c => c.Options,
            new ClayGridOptions { Dynamic = true }));

        Assert.Same(instance, cut.Instance);
        Assert.NotNull(instance.GetColumnMeta("ColumnB"));
        Assert.Null(instance.GetColumnMeta("ColumnA"));

        // Ровно 2 B definition attempts: failed (1) + retry (1)
        Assert.Equal(2, DefCount(conn) - defAfterA);
    }

    [Fact]
    public void AfterSuccess_SameKey_NoReinit()
    {
        var conn = AppendScript(BuildInitScript(101, "Grid", "SELECT * FROM T", "ColA", "Колонка A", 1, totalCount: 3));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");

        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p =>
            p.Add(c => c.Options, new ClayGridOptions { Dynamic = true, DynamicGridId = 101 }));
        Assert.Equal(1, DefCount(conn));

        cut.Render(p => p.Add(c => c.Options,
            new ClayGridOptions { Dynamic = true, DynamicGridId = 101 }));
        Assert.Equal(1, DefCount(conn));
    }

    [Fact]
    public void DynamicToStatic_ResetsState()
    {
        var conn = AppendScript(BuildInitScript(101, "Dynamic", "SELECT * FROM T", "ColA", "Колонка A", 1));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");

        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(p =>
            p.Add(c => c.Options, new ClayGridOptions { Dynamic = true, DynamicGridId = 101 }));
        Assert.NotNull(cut.Instance.GetColumnMeta("ColA"));

        cut.Render(p => p.Add(c => c.Options, new ClayGridOptions { Dynamic = false }));

        Assert.Null(cut.Instance.GetColumnMeta("ColA"));
        Assert.Null(GetFld<ClayGridDynamicKey?>(cut.Instance, "_currentDynamicKey"));
    }

    /// <summary>Default URL-фильтр уступает только сохранённому условию той же колонки.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("ColA", false)]
    [InlineData("ColB", true)]
    public void DefaultUrlFilter_ComparesAgainstSerializedColumnFilter(string? savedColumn, bool expectDefault)
    {
        string? savedFilter = savedColumn switch
        {
            null => null,
            "" => "",
            _ => GridStateSerializer.SerializeFilter(new ClayFilterGroupNode
            {
                Nodes =
                {
                    new ColumnFilter { Column = savedColumn, Operator = ColumnFilterOperator.Equals, Value = "saved" },
                },
            }),
        };
        var connection = AppendScript(BuildInitScript(101, "Grid", "SELECT * FROM T", "ColA", "Колонка A", 1,
            urlKey: "ColA", savedFilter: savedFilter, secondColumn: true));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1&_ColA=eq~default");

        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(parameters =>
            parameters.Add(component => component.Options, new ClayGridOptions { Dynamic = true }));
        var expectedValue = expectDefault ? "default" : "saved";
        cut.WaitForState(() => connection.ParameterLog.Any(parameters =>
            parameters.Values.Any(value => value?.ToString() == expectedValue)), TimeSpan.FromSeconds(10));

        var filters = GetFld<ClayFilterGroupNode>(cut.Instance, "_filterRoot")!.Nodes.OfType<ColumnFilter>().ToList();
        Assert.Equal(expectDefault, filters.Any(filter => filter.Column == "ColA" && filter.Value?.ToString() == "default"));
        Assert.Equal(!string.IsNullOrEmpty(savedColumn),
            filters.Any(filter => filter.Column == savedColumn && filter.Value?.ToString() == "saved"));
        Assert.Equal(expectDefault, connection.ParameterLog.Any(parameters =>
            parameters.Values.Any(value => value?.ToString() == "default")));
    }

    /// <summary>При наличии сервисной колонки Add переносится в её заголовок, а drag имеет отдельный handle.</summary>
    [Fact]
    public void DynamicGrid_AddUsesServiceHeaderAndDedicatedDragHandle()
    {
        AppendScript(BuildInitScript(101, "Grid", "SELECT * FROM T", "ColA", "Колонка A", 1, rowForms: true));
        _nav.NavigateTo("http://localhost/?id=101&CLID=1");

        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(parameters =>
            parameters.Add(component => component.Options, new ClayGridOptions { Dynamic = true }));
        cut.WaitForState(() => _globalQueue.Count == 0, TimeSpan.FromSeconds(10));

        Assert.Empty(cut.FindAll(".toolbar-add-btn"));
        Assert.NotNull(cut.Find(".clay-grid-service-header button.clay-grid-service-add"));
        var dragHandle = cut.Find("[data-col-sql='ColA']");
        Assert.Contains("clay-grid-column-drag-handle", dragHandle.ClassList);
        Assert.Equal("true", dragHandle.GetAttribute("draggable"));
    }

    /// <summary>Очистка сохраняет дефолты и повторно применяет forced/default URL-фильтр.</summary>
    [Theory]
    [InlineData("ColA", "forced", true)]
    [InlineData("_ColA", "default", false)]
    public async Task ClearDynamicState_WritesDefaultsAndRestoresUrlFilter(
        string urlParameter, string expectedValue, bool isForced)
    {
        var connection = AppendScript(BuildInitScript(101, "Grid", "SELECT * FROM T", "ColA", "Колонка A", 1,
            urlKey: "ColA"));
        _nav.NavigateTo($"http://localhost/?id=101&CLID=1&{urlParameter}=eq~{expectedValue}");
        var provider = _ctx.Render<MudBlazor.MudDialogProvider>();
        var popovers = _ctx.Render<MudBlazor.MudPopoverProvider>();
        var cut = _ctx.Render<ClayGrid<ClayDynamicRow>>(parameters =>
            parameters.Add(component => component.Options, new ClayGridOptions { Dynamic = true, PageSize = 50 }));
        cut.WaitForState(() => _globalQueue.Count == 0, TimeSpan.FromSeconds(10));
        cut.Find(".toolbar-batch-btn button").Click();
        popovers.WaitForAssertion(() => Assert.Contains("Очистить параметры формы", popovers.Markup));

        SetField(cut.Instance, "_pageSize", 99);
        SetField(cut.Instance, "_searchText", "stale");
        GetFld<List<string>>(cut.Instance, "_groupColumns")!.Add("ColA");
        GetFld<Dictionary<string, string>>(cut.Instance, "_dynamicSavedParams")!["pgs101"] = "99";
        _globalQueue.Enqueue(Script.NonQuery());
        _globalQueue.Enqueue(Script.Rows(Script.Row(("cnt", 0))));
        _globalQueue.Enqueue(Script.Rows());
        var dialogAdded = new TaskCompletionSource<MudBlazor.IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ctx.Services.GetRequiredService<MudBlazor.IDialogService>().DialogInstanceAddedAsync += reference =>
        {
            dialogAdded.TrySetResult(reference);
            return Task.CompletedTask;
        };

        var pending = cut.InvokeAsync(() =>
            (Task)typeof(ClayGrid<ClayDynamicRow>).GetMethod("ClearDynamicStateAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null)!);
        var dialog = await dialogAdded.Task.WaitAsync(TimeSpan.FromSeconds(2));
        provider.WaitForAssertion(() => Assert.Contains("Вы действительно хотите очистить параметры формы?", provider.Markup));
        await cut.InvokeAsync(() => dialog.Close(MudBlazor.DialogResult.Ok(true)));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        cut.WaitForState(() => _globalQueue.Count == 0, TimeSpan.FromSeconds(10));

        Assert.Equal(50, GetFld<int>(cut.Instance, "_pageSize"));
        Assert.Null(GetFld<string?>(cut.Instance, "_searchText"));
        Assert.Empty(GetFld<List<string>>(cut.Instance, "_groupColumns")!);
        var savedParams = GetFld<Dictionary<string, string>>(cut.Instance, "_dynamicSavedParams")!;
        Assert.Equal("50", savedParams["pgs101"]);
        var forcedNames = GetFld<HashSet<string>>(cut.Instance, "_dynamicForcedParamNames")!;
        Assert.Equal(isForced, forcedNames.Contains("flt101"));
        Assert.Equal(!isForced, savedParams.ContainsKey("flt101"));
        var filterRoot = GetFld<ClayFilterGroupNode>(cut.Instance, "_filterRoot")!;
        Assert.Contains(filterRoot.Nodes.OfType<ColumnFilter>(),
            filter => filter.Column == "ColA" && filter.Value?.ToString() == expectedValue);
        Assert.Contains(connection.ParameterLog, parameters =>
            parameters.Values.Any(value => value?.ToString() == expectedValue));
        Assert.DoesNotContain(connection.ParameterLog, parameters =>
            parameters.Values.Any(value => string.Equals(value?.ToString(), "99", StringComparison.Ordinal)));
    }

    private static void SetField(object instance, string name, object? value)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        for (var type = instance.GetType(); type is not null; type = type.BaseType)
        {
            var field = type.GetField(name, flags);
            if (field is null) continue;
            field.SetValue(instance, value);
            return;
        }
        throw new MissingFieldException(instance.GetType().Name, name);
    }
}

internal sealed class FakeNavigationManager : NavigationManager
{
    public FakeNavigationManager(string? baseUri = null)
    {
        var root = baseUri ?? "http://localhost/";
        Initialize(root, root);
    }
    public void NavigateTo(string uri) { Uri = uri; NotifyLocationChanged(false); }
    public Task<bool> CanNavigateAsync(string uri) => NotifyLocationChangingAsync(uri, null, false).AsTask();
    protected override void NavigateToCore(string uri, bool forceLoad) => Uri = uri;
    protected override void NavigateToCore(string uri, NavigationOptions options)
    {
        Uri = ToAbsoluteUri(uri).ToString();
        NotifyLocationChanged(false);
    }
    protected override void SetNavigationLockState(bool value) { }
}

internal sealed class FakeJSRuntime : IJSRuntime
{
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        => new(default(TValue)!);
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken ct, object?[]? args)
        => new(default(TValue)!);
}
