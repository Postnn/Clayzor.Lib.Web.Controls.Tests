using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки статического ClayGrid в режиме табличной секции.</summary>
public sealed class ClayGridSectionTests
{
    /// <summary>Все малые многостраничные выдачи, равенство и граничные одностраничные наборы.</summary>
    public static IEnumerable<object[]> G1Cases()
    {
        foreach (var showTotal in new[] { false, true })
        {
            for (var total = 1; total <= 9; total++)
                for (var size = 1; size <= total; size++)
                    yield return [total, size, true, showTotal, size < total];
            foreach (var total in new[] { 0, 1, 8, 9, 10, 11, 50, 51 })
                yield return [total, 50, true, showTotal, total >= 10];
            yield return [9, 999, true, showTotal, false];
            yield return [51, 5, false, showTotal, false];
            yield return [8, 5, false, showTotal, false];
            yield return [0, 50, false, showTotal, false];
        }
    }

    /// <summary>Вложенная секция выводит панель, отдельное количество или ни одного из них.</summary>
    [Theory]
    [MemberData(nameof(G1Cases))]
    public async Task G1Section(int total, int size, bool enabled, bool showTotal, bool pager)
    {
        await using var ctx = CreateContext();
        var options = Options();
        Assert.False(options.ShowTotalWhenPagerHidden);
        options.PageSize = size;
        options.ShowPagination = enabled;
        options.ShowTotalWhenPagerHidden = showTotal;
        var cut = ctx.Render<ClayGrid<string>>(p => p.Add(c => c.Options, options)
            .Add(c => c.ColumnDefs, ColumnDefs()).Add(c => c.Columns, Columns())
            .Add(c => c.Items, Enumerable.Range(1, Math.Min(size, total)).Select(i => i.ToString()))
            .Add(c => c.TotalCount, total));
        var text = cut.Find(".clay-grid").TextContent;
        var count = pager || (enabled && showTotal) ? 1 : 0;
        Assert.Equal(count, text.Split("Всего:").Length - 1);
        if (count == 1) Assert.Contains($"Всего: {total} записей", text);
        Assert.Equal(pager ? 1 : 0, cut.FindAll(".clay-grid-paginator.flex-wrap").Count);
        if (pager)
        {
            var input = cut.FindComponent<MudNumericField<int>>().Instance;
            Assert.Equal((1, 999), (input.Min, input.Max));
            Assert.Equal(size.ToString(), cut.Find(".clay-grid-paginator input").GetAttribute("value"));
            Assert.Single(cut.FindAll(".clay-grid-paginator button[title='Обновить']"));
        }
        else
        {
            Assert.Empty(cut.FindAll(".clay-grid-paginator, .clay-grid > .d-flex, .clay-grid input, .clay-grid button"));
            if (count == 1) Assert.Contains($"Всего: {total} записей", cut.Find(".clay-grid > .mud-typography").TextContent);
        }
    }

    /// <summary>Проверяет разметку секции при сворачивании и раскрытии группы в двух режимах плотности.</summary>
    [Theory]
    [InlineData("compact", false)]
    [InlineData("compact", true)]
    [InlineData("comfortable", false)]
    [InlineData("comfortable", true)]
    public async Task G1GroupSection(string density, bool expanded)
    {
        await using var ctx = CreateContext();
        var group = new GridGroupNode { Aggregate = new GridGroupAgg { FullKey = "A", ItemCount = 7 } };
        var count = ClayGroupingEngine.ComputeEffectiveRows(group, expanded ? ["A"] : []);
        Assert.Equal(expanded ? 8 : 1, count);
        var options = Options();
        options.PageSize = 5;
        options.ShowPagination = true;
        options.ShowTotalWhenPagerHidden = true;
        RenderFragment section = builder =>
        {
            builder.OpenElement(0, "section");
            builder.AddAttribute(1, "data-density", density);
            builder.OpenComponent<ClayGrid<string>>(2);
            builder.AddAttribute(3, nameof(ClayGrid<string>.Options), options);
            builder.AddAttribute(4, nameof(ClayGrid<string>.TotalCount), count);
            builder.AddAttribute(5, nameof(ClayGrid<string>.Items), new[] { "Группа A" });
            builder.AddAttribute(6, nameof(ClayGrid<string>.ColumnDefs), ColumnDefs());
            builder.AddAttribute(7, nameof(ClayGrid<string>.Columns), Columns());
            builder.CloseComponent();
            builder.CloseElement();
        };
        var cut = ctx.Render(section);
        var region = cut.Find($"section[data-density='{density}']");
        Assert.Contains($"Всего: {count} записей", region.TextContent);
        Assert.Equal(expanded ? 1 : 0, region.QuerySelectorAll(".clay-grid-paginator.flex-wrap").Length);
        if (expanded) Assert.Contains("Стр. 1 из 2", region.TextContent);
        else Assert.Empty(region.QuerySelectorAll(".clay-grid-paginator, button, input"));
    }

    /// <summary>Загрузчик секции получает фактический размер, даже если исходные настройки не менялись.</summary>
    [Fact]
    public async Task G1LoaderUsesCurrentSizeForLocalPages()
    {
        await using var ctx = CreateContext();
        var options = Options();
        options.ShowPagination = true;
        var loader = new LocalLoader();
        var cut = ctx.Render<ClayGrid<string>>(p => p
            .Add(c => c.Options, options).Add(c => c.TotalCount, 11)
            .Add(c => c.DataLoader, loader).Add(c => c.Items, loader.Rows)
            .Add(c => c.ColumnDefs, ColumnDefs()).Add(c => c.Columns, Columns()));
        var size = cut.FindComponent<MudNumericField<int>>();
        await size.InvokeAsync(() => size.Instance.ValueChanged.InvokeAsync(5));
        Assert.Equal(50, options.PageSize);
        Assert.Equal(5, loader.Size);
        loader.Total = 8;
        void Check(int number, params string[] expected)
        {
            Assert.Equal(number, loader.Page);
            cut.Render(p => p.Add(c => c.TotalCount, 8).Add(c => c.Items, loader.Rows)
                .Add(c => c.PageNumber, loader.Page));
            Assert.Equal(expected, cut.FindAll("tbody tr").Select(r => r.TextContent.Trim()));
            Assert.Single(cut.FindAll(".clay-grid-paginator"));
            Assert.Contains($"Стр. {number} из 2", cut.Find(".clay-grid-paginator").TextContent);
        }
        Check(1, "1", "2", "3", "4", "5");
        cut.FindAll(".clay-grid-paginator button")[^2].Click();
        Check(2, "6", "7", "8");
        cut.FindAll(".clay-grid-paginator button")[^3].Click();
        Check(1, "1", "2", "3", "4", "5");
    }

    private sealed class LocalLoader : IClayGridDataLoader
    {
        internal int Page = 1, Size = 50, Total = 11;
        internal IEnumerable<string> Rows => Enumerable.Range(1, Total)
            .Skip((Page - 1) * Size).Take(Size).Select(i => i.ToString());
        Task IClayGridDataLoader.OnQueryChangedAsync(ClayDataQuery query)
        {
            Page = query.PageNumber;
            Size = query.PageSize;
            return Task.CompletedTask;
        }
        bool IClayGridDataLoader.IsLevelFullyExpanded(int depth) => false;
        Task IClayGridDataLoader.ToggleLevelExpandedAsync(int depth) => throw new NotSupportedException();
        Task IClayGridDataLoader.ExcelExportAsync(ExcelExportRequest request) => throw new NotSupportedException();
        Task<string> IClayGridDataLoader.BuildPrintHtmlAsync(IReadOnlyList<ClayColumnMeta> c, string t, string? f, string? g) => throw new NotSupportedException();
        Task<string> IClayGridDataLoader.BuildPrintHtmlForCurrentPageAsync(IReadOnlyList<ClayColumnMeta> c, string t, string? f, string? g) => throw new NotSupportedException();
        Task<string> IClayGridDataLoader.BuildPrintHtmlForSelectedAsync(IReadOnlyList<ClayColumnMeta> c, string t, IReadOnlyList<int> ids, string? f, string? g) => throw new NotSupportedException();
        Task<Dictionary<string, HashSet<int>>> IClayGridDataLoader.LoadGroupChildIdsAsync(IReadOnlyList<string> keys, ClayDataQuery q) => throw new NotSupportedException();
        Task<DistinctValuesResult> IClayGridDataLoader.LoadDistinctValuesAsync(string name, ClayDataQuery q, int limit) => throw new NotSupportedException();
    }

    /// <summary>Секция скрывает toolbar и выводит текст, класс строки и добавление в сервисной шапке.</summary>
    [Fact]
    public async Task SectionGrid_UsesTextSelectorRowClassAndServiceHeaderAdd()
    {
        await using var ctx = CreateContext();
        var added = 0;
        var cut = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, ["101", "102"])
            .Add(component => component.Options, Options())
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns())
            .Add(component => component.RowClass, item => item == "102" ? "overdue" : null)
            .Add(component => component.OnAdd, () => added++));

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("tbody tr").Count));
        Assert.Equal("101", cut.Find("tbody tr").TextContent.Trim());
        Assert.Single(cut.FindAll("tr.overdue"));
        Assert.DoesNotContain("Секция", cut.Markup);
        Assert.DoesNotContain("clay-grid-search", cut.Markup);
        Assert.DoesNotContain("clay-grid-paginator", cut.Markup);
        Assert.Empty(cut.FindAll(".filter-tray"));
        Assert.Contains("width:56px", cut.Find("thead th").GetAttribute("style"));
        Assert.NotNull(cut.Find(".clay-grid-service-add"));
        cut.Find("thead th button").Click();
        Assert.Equal(1, added);
    }

    /// <summary>Статическая пагинация скрыта до десяти записей и появляется на пороге.</summary>
    [Fact]
    public async Task SectionGrid_PaginationAppearsAtTenRecords()
    {
        await using var ctx = CreateContext();
        var options = Options();
        options.ShowPagination = true;
        var cut = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, ["101"])
            .Add(component => component.TotalCount, 9)
            .Add(component => component.Options, options)
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns()));

        Assert.Empty(cut.FindAll(".clay-grid-paginator"));
        var atThreshold = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, ["101"])
            .Add(component => component.TotalCount, 10)
            .Add(component => component.Options, options)
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns()));
        Assert.Single(atThreshold.FindAll(".clay-grid-paginator"));
    }

    /// <summary>Пустая секция выводит заданный текст и сохраняет команду добавления.</summary>
    [Fact]
    public async Task SectionGrid_ShowsEmptyTextAndAddCommand()
    {
        await using var ctx = CreateContext();
        var cut = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, [])
            .Add(component => component.Options, Options())
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns())
            .Add(component => component.OnAdd, () => { }));

        cut.WaitForAssertion(() => Assert.Contains("Нет номеров", cut.Markup));
        Assert.NotNull(cut.Find("thead th button"));
    }

    /// <summary>Панель фильтрации учитывает начальную настройку и сохраняет ручное переключение.</summary>
    [Fact]
    public async Task FilterTray_UsesConfiguredInitialStateAndToggle()
    {
        await using var ctx = CreateContext();
        var options = Options();
        options.ShowToolbar = true;
        options.FilterTrayExpandedByDefault = true;
        var cut = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, ["101"])
            .Add(component => component.Options, options)
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns()));

        Assert.Single(cut.FindAll(".filter-tray"));
        cut.Find(".filter-toggle-btn").Click();
        Assert.Empty(cut.FindAll(".filter-tray"));
        cut.Find(".filter-toggle-btn").Click();
        Assert.Single(cut.FindAll(".filter-tray"));
    }

    /// <summary>Команда колонки раскрывает панель до применения фильтра или отмены.</summary>
    [Fact]
    public async Task ColumnMenuAlways_FilterOpensTrayBeforeDialogCloses()
    {
        await using var ctx = CreateContext();
        var popover = ctx.Render<MudPopoverProvider>();
        ctx.Render<MudDialogProvider>();
        var options = Options();
        options.ShowToolbar = true;
        options.ColumnMenuMode = ColumnMenuMode.Always;
        options.FilterTrayExpandedByDefault = false;
        options.EnableValueFilter = false;
        options.ShowColumnSettings = false;
        var cut = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, ["101"])
            .Add(component => component.Options, options)
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns()));
        var reference = new TaskCompletionSource<IDialogReference>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += dialog =>
        {
            reference.TrySetResult(dialog);
            return Task.CompletedTask;
        };

        Assert.Empty(cut.FindAll(".filter-tray"));
        Assert.Empty(cut.FindAll(".toolbar-columns-btn"));
        cut.Find(".clay-column-menu button").Click();
        var action = popover.FindAll(".mud-menu-item").Single(item => item.TextContent.Trim() == "Фильтровать");
        var click = action.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        var dialog = await reference.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".filter-tray")));
            Assert.Empty(cut.FindAll(".grouping-tray"));
        }
        finally
        {
            await cut.InvokeAsync(() => dialog.Close(DialogResult.Cancel()));
            await click;
        }
        Assert.Single(cut.FindAll(".filter-tray"));
    }

    /// <summary>Группировка из меню сразу показывает панель и добавляет выбранную колонку.</summary>
    [Fact]
    public async Task ColumnMenuAlways_GroupOpensTrayAndAddsColumn()
    {
        await using var ctx = CreateContext();
        var popover = ctx.Render<MudPopoverProvider>();
        var options = Options();
        options.ShowToolbar = true;
        options.ColumnMenuMode = ColumnMenuMode.Always;
        options.FilterTrayExpandedByDefault = false;
        var cut = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, ["101"])
            .Add(component => component.Options, options)
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns()));

        Assert.Empty(cut.FindAll(".grouping-tray"));
        cut.Find(".clay-column-menu button").Click();
        var action = popover.FindAll(".mud-menu-item").Single(item => item.TextContent.Trim() == "Группировать");
        await action.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() => Assert.Contains("Номер", cut.Find(".grouping-tray").TextContent));
        Assert.Equal(["Number"], cut.Instance.GroupColumns);
        Assert.Empty(cut.FindAll(".filter-tray"));
    }

    /// <summary>Container-height скрывает фильтр без резервирования места и не меняет высоту грида.</summary>
    [Fact]
    public async Task FillHeight_FilterToggleDoesNotChangeGridHeight()
    {
        await using var ctx = CreateContext();
        var options = Options();
        options.ShowToolbar = true;
        options.FilterTrayExpandedByDefault = true;
        options.FillAvailableHeight = true;
        var cut = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, ["101"])
            .Add(component => component.Options, options)
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns()));
        var gridStyle = cut.Find(".mud-data-grid").GetAttribute("style");

        cut.Find(".filter-toggle-btn").Click();
        Assert.Empty(cut.FindAll(".filter-tray"));
        Assert.Equal(gridStyle, cut.Find(".mud-data-grid").GetAttribute("style"));
        cut.Find(".filter-toggle-btn").Click();
        Assert.Single(cut.FindAll(".filter-tray"));
        Assert.Equal(gridStyle, cut.Find(".mud-data-grid").GetAttribute("style"));
    }

    /// <summary>Container-height включает отдельный класс, а hidetitle скрывает только текст заголовка.</summary>
    [Fact]
    public async Task SectionGrid_FillHeightAndHiddenTitlePreserveToolbar()
    {
        await using var ctx = CreateContext();
        var options = Options();
        options.ShowToolbar = true;
        options.ShowTitle = false;
        options.FillAvailableHeight = true;
        options.CompactLayout = true;
        var cut = ctx.Render<ClayGrid<string>>(parameters => parameters
            .Add(component => component.Items, ["101"])
            .Add(component => component.Options, options)
            .Add(component => component.ColumnDefs, ColumnDefs())
            .Add(component => component.Columns, Columns()));

        Assert.Contains("clay-grid", cut.Find(".mud-data-grid").ParentElement!.ClassList);
        Assert.Contains("clay-grid--fill-height", cut.Markup);
        Assert.Contains("clay-grid--compact-layout", cut.Markup);
        Assert.DoesNotContain("<h5", cut.Markup);
        Assert.NotNull(cut.Find(".toolbar-columns-btn"));
        Assert.NotNull(cut.Find(".toolbar-add-btn"));
        Assert.Empty(cut.FindAll(".clay-grid-service-add"));
    }

    private static BunitContext CreateContext()
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddScoped<ClayErrorService>();
        ctx.Services.AddScoped<DbManager>(_ => new DbManager("Server=test"));
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        return ctx;
    }

    private static ClayGridOptions Options() => new()
    {
        Title = "Секция",
        Id = "section-grid",
        EmptyText = "Нет номеров",
        ShowToolbar = false,
        ShowPagination = false,
        AutoHeight = true,
        AllowColumnReorder = false,
        AllowSorting = false,
        ColumnMenuMode = ColumnMenuMode.Hidden,
    };

    private static RenderFragment ColumnDefs() => builder =>
    {
        builder.OpenComponent<ClayColumnDef>(0);
        builder.AddAttribute(1, nameof(ClayColumnDef.ColumnId), 1);
        builder.AddAttribute(2, nameof(ClayColumnDef.SqlName), "Number");
        builder.AddAttribute(3, nameof(ClayColumnDef.DisplayName), "Номер");
        builder.AddAttribute(4, nameof(ClayColumnDef.Filterable), true);
        builder.AddAttribute(5, nameof(ClayColumnDef.Groupable), true);
        builder.CloseComponent();
    };

    private static RenderFragment Columns() => builder =>
    {
        builder.OpenComponent<ClayColumn<string>>(0);
        builder.AddAttribute(1, nameof(ClayColumn<string>.ColumnId), 1);
        builder.AddAttribute(2, nameof(ClayColumn<string>.TextSelector), (Func<string, string?>)(item => item));
        builder.CloseComponent();
    };
}
