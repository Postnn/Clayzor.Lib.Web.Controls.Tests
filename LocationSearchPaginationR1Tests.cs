using Bunit;
using Clayzor.Lib.Entities.Locations;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class LocationSearchPaginationTests
{
    private sealed partial class Screen
    {
        internal Func<int, ScriptEntry, ScriptEntry>? Card, OnCount;
        internal Gate? ChoiceGate, DistinctGate;
        internal bool Choose = true, Related, SeparateKeys;
        internal readonly List<int> Choices = [];
        internal readonly Dictionary<int, string> CountSignatures = [];
        internal int Changing = -1, CustomSection = -1;
        internal readonly Queue<(int Count, int Rows)> Changes = [];
        internal Row[]? SourceRows;

        internal void Change(int section, params (int Count, int Rows)[] responses)
        {
            Changing = section;
            foreach (var response in responses) Changes.Enqueue(response);
        }

        private Row[] OrderedRows(Read read)
        {
            IOrderedEnumerable<Row>? sorted = null;
            foreach (var term in read.Order.Split(", "))
            {
                string column = term.Split(' ')[0];
                bool desc = term.EndsWith(" DESC");
                object? Value(Row row) => row[column];
                sorted = sorted == null
                    ? desc ? SourceRows!.OrderByDescending(Value) : SourceRows!.OrderBy(Value)
                    : desc ? sorted.ThenByDescending(Value) : sorted.ThenBy(Value);
            }
            return sorted!.Skip((int)read.Start - 1).Take((int)(read.End - read.Start + 1)).ToArray();
        }

        internal Task Click(string selector) => Page.InvokeAsync(() => Page.Find(selector).ClickAsync(new MouseEventArgs()));
        internal Task Sort(int section, string name) => Click(Selector(section) + $" [data-col-sql='{name}']");
        internal Task Refresh() => Click(".clay-search-toolbar button[aria-label='Обновить дерево']");
        internal void Selected(int node)
        {
            Page.WaitForElement($"[data-clay-tree-node='{node}'][aria-selected='true']");
            Assert.Contains($"#{node} ", Page.Find(".locations-search-heading").TextContent);
        }
    }

    private const string Add = "#location-sockets .clay-grid-service-add";
    private const string Input = "#inline-socket-name input";
    private const string Save = "#location-sockets button[aria-label='Сохранить']";
    private const string Equip = "#location-equipment";
    private const string RetryButton = "button[aria-label='Повторить загрузку']";

    private async Task SaveSocket(Screen view, string text)
    {
        view.Page.WaitForElement(Input).Input(text);
        await view.Click(Save);
        output.WriteLine($"INSERT {string.Join(",", view.Inserts)}");
    }

    /// <summary>Проверяет настоящий адрес INSERT при выборе B и отложенном добавлении с A.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task R1SocketOwner(bool card)
    {
        await using var view = new Screen(true, 2, 0, 0, 0, 0);
        var gate = new Gate(true);
        if (card) view.Card = (_, r) => gate.Hold(r);
        else view.DelayPrinter = (_, r) => gate.Hold(r);
        var queued = view.Page.FindComponent<ClayGrid<LocationSocketRow>>().Instance.OnAdd;
        var change = view.Select(2);
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
            if (view.Page.FindAll(Add + ":not([disabled])").Count > 0) await view.Click(Add);
            output.WriteLine($"A → B pending draft={view.Page.FindAll(Input).Count}");
        }
        finally
        {
            gate.Released.TrySetResult();
            await change.WaitAsync(Timeout);
        }
        view.Selected(2);
        if (view.Page.FindAll(Input).Count > 0) await SaveSocket(view, "A-B-WRONG");
        Assert.Empty(view.Inserts);
        await view.Page.InvokeAsync(() => queued.InvokeAsync());
        Assert.Empty(view.Page.FindAll(Input));
        await view.Click(Add);
        await SaveSocket(view, "B-ONLY");
        Assert.Equal((2, "B-ONLY"), Assert.Single(view.Inserts));
        Assert.Empty(view.Unknown);
    }

    /// <summary>Запоздалые команды не принадлежат новому экземпляру того же узла.</summary>
    [Fact]
    public async Task R1QueuedAfterRoundTrip()
    {
        await using var view = new Screen(true, 2, 0, 0, 0, 0);
        var queued = view.Page.FindComponent<ClayGrid<LocationSocketRow>>().Instance.OnAdd;
        var edit = view.Page.FindComponents<ClayButton>().First(b => b.Instance.Text == "Изменить").Instance.OnClick;
        await view.Select(2);
        await view.Select(1);
        view.Selected(1);
        await view.Page.InvokeAsync(() => edit.InvokeAsync());
        await view.Page.InvokeAsync(() => queued.InvokeAsync());
        Assert.Empty(view.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.Empty(view.Page.FindAll(Input));
        Assert.Empty(view.Inserts);
    }

    /// <summary>Контекст удаления повторно проверяется после диалога, в том числе при A → B → A.</summary>
    [Fact]
    public async Task R1DeleteAfterSelection()
    {
        await using var view = new Screen(true, 2, 0, 0, 0, 0);
        var action = view.Click("#location-sockets button[aria-label='Удалить']");
        view.Dialog.WaitForElement(".clay-confirm-message");
        await view.Select(2);
        await view.Select(1);
        await view.Dialog.FindAll("button").Single(b => b.TextContent.Trim() == "Удалить").ClickAsync(new MouseEventArgs());
        await action.WaitAsync(Timeout);
        Assert.Empty(view.Deletes);
    }

    /// <summary>События размера и сортировки прежней панели при загрузке карточки нового узла.</summary>
    [Theory]
    [InlineData("size")]
    [InlineData("sort")]
    [InlineData("page")]
    public async Task R1Transition(string action)
    {
        await using var view = new Screen(false, 0, 0, 0, 101, 0);
        var old = view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.OnQueryChanged;
        var gate = new Gate(true);
        view.DelayPrinter = (_, r) => gate.Hold(r);
        var change = view.Select(2);
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
            if (view.Page.FindAll(Equip).Count != 0)
            {
                if (action == "size") await view.Size(3, 10);
                if (action == "sort") await view.Sort(3, "NetworkName");
                if (action == "page") await view.Go(3, ^2);
            }
        }
        finally
        {
            gate.Released.TrySetResult();
            await change.WaitAsync(Timeout);
        }
        view.Selected(2);
        var size = int.Parse(view.Page.Find(Equip + " .clay-grid-paginator input").GetAttribute("value")!);
        Assert.Contains(size, new[] { 10, 50 });
        Assert.Equal(view.Last(3).Order.StartsWith("NetworkName ASC"), view.Page.FindAll(Equip + " .chip-sort-badge").Count > 0);
        Check(view, 3, 2, 1, size, 101);
        await view.Go(3, ^2);
        Check(view, 3, 2, 2, size, 101);
        await view.Go(3, ^3);
        Check(view, 3, 2, 1, size, 101);
        var previous = view.Reads.Count;
        await view.Page.InvokeAsync(() => old.InvokeAsync(new ClayDataQuery { PageNumber = 2, PageSize = 9 }));
        Assert.Equal(previous, view.Reads.Count);
    }

    /// <summary>Принудительный промежуточный рендер не совмещает старые строки с новым заголовком.</summary>
    [Fact]
    public async Task R1PartialRender()
    {
        await using var view = new Screen(true, 2, 11, 12, 13, 14);
        var gate = new Gate(true);
        view.Intercept = (r, a) => r.Node == 3 && r.Section == 0 ? gate.Hold(a) : a;
        var change = view.Select(3);
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            await view.Page.InvokeAsync(() => view.Page.Render());
            var details = view.Page.Find(".locations-search-details");
            Assert.DoesNotContain("N1-", details.TextContent);
            Assert.Empty(details.QuerySelectorAll("a[href], [data-socket-edit], .clay-grid-paginator"));
            Assert.NotEmpty(view.Page.FindAll("[data-clay-tree-node='1']"));
        }
        finally
        {
            gate.Released.TrySetResult();
            await change.WaitAsync(Timeout);
        }
        view.Selected(3);
        for (int i = 0; i < 5; i++) Check(view, i, 3, 1, Sizes[i], 8);
    }

    /// <summary>После отказа или отсутствия карточки работает повторный выбор и обновление дерева.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task R1CardRetry(bool error, bool refresh)
    {
        await using var view = new Screen(true, 1, 0, 1, 1, 0);
        view.Card = (_, _) => error ? Script.Error(SqlExceptionFactory.Create(547, "card")) : Script.Rows();
        await view.Select(2);
        Assert.Empty(view.Page.FindAll("#location-sockets"));
        view.Card = null;
        if (refresh) await view.Refresh(); else await view.Select(2);
        view.Selected(2);
        Assert.Equal(new[] { 1, 2, 2 }, view.Locations);
        Check(view, 0, 2, 1, 100, 1);
        Check(view, 3, 2, 1, 50, 1);
    }

    /// <summary>Независимые ответы COUNT и ROW_NUMBER на третьей странице.</summary>
    [Theory]
    [InlineData(11, 11, 11, 11, 3, 11, 1)]
    [InlineData(10, 10, 10, 10, 2, 10, 2)]
    [InlineData(11, 10, 10, 10, 2, 10, 2)]
    [InlineData(10, 10, 5, 5, 1, 5, 2)]
    [InlineData(10, 10, 0, 0, 1, 0, 2)]
    [InlineData(0, 0, 0, 0, 1, 0, 1)]
    [InlineData(17, 12, 12, 12, 3, 12, 2)]
    public async Task R1Counts(int count, int rows, int fresh, int nextRows, int number, int total, int reads)
    {
        await using var view = new Screen(false, 0, 0, 0, 11, 0);
        await view.Size(3, 5);
        var before = view.Reads.Count;
        int counts = view.CountsRead.Count;
        view.Change(3, (count, rows), (fresh, nextRows));
        await view.Go(3, ^1);
        var issued = view.Reads.Skip(before).ToArray();
        output.WriteLine(string.Join("; ", issued.Select((r, i) => $"COUNT={view.CountsRead[counts + i].Total} rows={r.Total} {r.Start}..{r.End} {r.Filter}")));
        Assert.Equal(reads, view.CountsRead.Count - counts);
        Assert.Equal(reads, issued.Length);
        Assert.Equal(11, issued[0].Start);
        Assert.All(issued, r => Assert.Contains("IsIt", r.Filter));
        Assert.Equal(number, view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.PageNumber);
        if (total > 0) Check(view, 3, 1, number, 5, total);
        else
        {
            Assert.Equal(0, view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.TotalCount);
            Assert.Empty(view.Page.FindAll(Equip + " tbody a"));
        }
        Assert.Empty(view.Unknown);
    }

    /// <summary>Повторное расхождение или ошибка при восстановлении требуют явного повтора.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task R1ConflictRetry(int section, bool error)
    {
        await using var view = new Screen(false, 0, 11, 0, 11, 0);
        await view.Size(section, 5);
        var before = view.Reads.Count;
        view.Change(section, (10, 10), (10, 4));
        view.Intercept = (r, a) => error && r.Start == 6 ? Script.Error(SqlExceptionFactory.Create(547, "recovery")) : a;
        await view.Go(section, ^1);
        Assert.Equal(2, view.Reads.Count - before);
        Assert.Empty(view.Page.FindAll(view.Selector(section) + " tbody a[href]"));
        view.Intercept = null;
        view.Counts[section] = 10;
        await view.Click(RetryButton);
        Check(view, section, 1, 2, 5, 10);
        Assert.Empty(view.Page.FindAll(RetryButton));
    }

    /// <summary>Последний запрос при перекрытии меняет выборку. После отказа нужна именно вторая страница.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R1Overlap(bool filter)
    {
        await using var view = new Screen(false, 0, 0, 0, 51, 0);
        view.SeparateKeys = true;
        if (filter) await view.Size(3, 10);
        await view.Sort(3, "NetworkName");
        await view.Sort(3, "Equipment");
        var gate = new Gate(true);
        var last = new Gate(true, true);
        view.Intercept = (r, a) => r.Start == 1 ? gate.Hold(a) : last.Hold(a);
        bool pendingLinks = false;
        var first = filter ? view.Filter(3, "IsIt", "не ИТ") : view.Size(3, 10);
        Task second = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            second = view.Go(3, ^2);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
            gate.Released.TrySetResult();
            await first.WaitAsync(Timeout);
            await last.Started.Task.WaitAsync(Timeout);
            Assert.True(view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.Loading);
            pendingLinks = view.Page.FindAll(Equip + " tbody a[href]").Count != 0;
        }
        finally
        {
            gate.Released.TrySetResult();
            last.Released.TrySetResult();
            await Task.WhenAll(first, second).WaitAsync(Timeout);
        }
        Assert.True(view.Errors.HasError);
        Assert.Equal(11, view.Last(3).Start);
        Assert.Equal(20, view.Last(3).End);
        output.WriteLine($"late={gate.Delivered} failure SQL={view.Last(3).Start}..{view.Last(3).End} pendingLinks={pendingLinks} DOM={view.Page.FindAll(Equip + " tbody a[href]").Count}");
        Assert.DoesNotContain("N1-", view.Page.Find(Equip).TextContent);
        Assert.False(pendingLinks);
        Assert.Equal(10, gate.Delivered);
        view.Intercept = null;
        await view.Click(RetryButton);
        Check(view, 3, 1, 2, 10, filter ? 52 : 51, offset: filter ? 1000 : 0);
        Assert.StartsWith("Equipment ASC, NetworkName ASC", view.Last(3).Order);
        Assert.Equal(!filter, view.Last(3).Filter.Contains("IsIt"));
        Assert.Equal(2, view.Page.FindAll(Equip + " .chip-sort-badge").Count);
        Assert.Equal(!filter, view.Page.FindAll(Equip + " .clay-vf-icon--active").Count != 0);
    }

    /// <summary>Обычная ошибка навигации и ошибка пакетного чтения связей допускают повтор перехода.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R1SecondPageRetry(bool links)
    {
        await using var view = new Screen(false, 0, 20, 0, 0, 0);
        await view.Size(1, 5);
        if (links) view.DelayLinks = (_, _) => Script.Error(SqlExceptionFactory.Create(547, "links"));
        else view.FailSection = 1;
        await view.Go(1, ^2);
        Assert.True(view.Errors.HasError);
        CheckPrevious(view);
        view.DelayLinks = null;
        await view.Go(1, ^2);
        Check(view, 1, 1, 2, 5, 20);
        Assert.Contains("701", view.Page.Find("#location-network a[title='Перейти к оборудованию']").GetAttribute("href"));
    }

    private static void CheckPrevious(Screen view)
    {
        var grid = view.Page.Find("#location-network");
        Assert.Contains("Стр. 1 из 4", grid.TextContent);
        Assert.Contains("N1-0001!", grid.TextContent);
        Assert.DoesNotContain("N1-0006!", grid.TextContent);
    }

    /// <summary>Проверка разрешения выбора розетки второй страницы и результата JS.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task R1Picker(bool allow)
    {
        await using var view = new Screen(false, [101, 0, 0, 0, 0], true);
        view.Choose = allow;
        await view.Go(0, ^2);
        await view.Click("#location-sockets button[aria-label='Выбрать']");
        Assert.Equal(101, Assert.Single(view.Choices));
        var calls = view.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"];
        if (allow)
        {
            var args = Assert.Single(calls).Arguments;
            Assert.Equal("12345678123456781234567812345678", args[0]);
            Assert.Equal(101, args[1]);
        }
        else Assert.Empty(calls);
        Assert.Empty(view.Inserts);
        Assert.Empty(view.Deletes);
    }

    /// <summary>Код оборудования в ссылке и аргументах окна отличается от кода строки сети.</summary>
    [Fact]
    public async Task R1RelatedLink()
    {
        await using var view = new Screen(false, 0, 61, 0, 0, 0);
        view.Related = true;
        await view.Go(1, ^2);
        var link = view.Page.Find("#location-network tbody a");
        const string url = "http://localhost/Equipment/EquipmentForm?id=9061";
        Assert.Equal(url, link.GetAttribute("href"));
        await link.ClickAsync(new MouseEventArgs());
        var call = Assert.Single(view.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.Equal(url, call.Arguments[0]);
        Assert.Equal("equipment-form:9061", call.Arguments[1]);
    }

    /// <summary>Смена выделения во время проверки возможности возврата.</summary>
    [Fact]
    public async Task R1PendingReturn()
    {
        await using var view = new Screen(false, [101, 0, 0, 0, 0], true);
        await view.Go(0, ^2);
        var gate = new Gate(true);
        view.ChoiceGate = gate;
        var choose = view.Click("#location-sockets button[aria-label='Выбрать']");
        Task next = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            next = view.Select(2);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            gate.Released.TrySetResult();
            await Task.WhenAll(choose, next).WaitAsync(Timeout);
        }
        view.Selected(2);
        Assert.Equal(101, Assert.Single(view.Choices));
        Assert.Empty(view.JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]);
    }

    /// <summary>Опоздавший список значений с A не используется на B.</summary>
    [Fact]
    public async Task R1Distinct()
    {
        await using var view = new Screen(false, 0, 0, 0, 51, 0);
        view.DistinctGate = new Gate(true);
        var load = view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.DistinctValuesLoader!;
        var pending = view.Page.InvokeAsync(() => load("NetworkName", new ClayDataQuery(), 100));
        Task next = Task.CompletedTask;
        try
        {
            await view.DistinctGate.Started.Task.WaitAsync(Timeout);
            next = view.Select(2);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            view.DistinctGate.Released.TrySetResult();
            await next.WaitAsync(Timeout);
        }
        var result = await pending.WaitAsync(Timeout);
        Assert.DoesNotContain("OnlyA", result.Values);
        view.Selected(2);
        Assert.Equal(1, view.DistinctGate.Delivered);
    }

    /// <summary>Новая карточка вытесняет успешный или ошибочный ответ чтения B.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(3, false)]
    public async Task R1LateCard(int target, bool fail)
    {
        await using var view = new Screen(false, 1, 12, 2, 12, 3);
        var gate = new Gate(true, fail);
        view.Card = (node, a) => node == 2 ? gate.Hold(a) : a;
        var first = view.Select(2);
        Task next = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            next = view.Select(target);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            gate.Released.TrySetResult();
            await Task.WhenAll(first, next).WaitAsync(Timeout);
        }
        view.Selected(target);
        Assert.DoesNotContain(view.Reads, r => r.Node == 2);
        Assert.Equal(fail, view.Errors.HasError);
        Assert.DoesNotContain("Не удалось загрузить сведения", view.Page.Markup);
    }

    /// <summary>Устаревший пересчёт не запускает повторное чтение строк прежнего узла.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task R1LateRecount(bool ignore, bool error)
    {
        await using var view = new Screen(false, 0, 0, 0, 11, 0);
        await view.Size(3, 5);
        var gate = new Gate(ignore, error);
        int reads = 0;
        view.OnCount = (i, a) => i == 3 && ++reads == 2 ? gate.Hold(a) : a;
        view.Counts[3] = 10;
        var first = view.Go(3, ^1);
        Task next = Task.CompletedTask;
        int offset = view.Reads.Count;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            offset = view.Reads.Count;
            next = view.Select(3);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            gate.Released.TrySetResult();
            await Task.WhenAll(first, next).WaitAsync(Timeout);
        }
        Assert.DoesNotContain(view.Reads.Skip(offset), r => r.Node == 1);
        view.Selected(3);
        Check(view, 3, 3, 1, 5, 8);
        Assert.Equal(error, view.Errors.HasError);
        Assert.Equal(ignore && !error ? 1 : 0, gate.Delivered);
        output.WriteLine($"old COUNT delivered={gate.Delivered} cancelled={gate.Cancelled.Task.IsCompleted} sqlError={view.Errors.HasError}");
    }

    /// <summary>При смене узла сохраняются оба порядка сортировки и явное снятие ИТ.</summary>
    [Fact]
    public async Task R1PreserveOptions()
    {
        await using var view = new Screen(false, 0, 0, 0, 51, 0);
        await view.Size(3, 10);
        await view.Filter(3, "IsIt", "не ИТ");
        await view.Sort(3, "NetworkName");
        await view.Sort(3, "Equipment");
        await view.Go(3, ^2);
        await view.Select(2);
        view.Selected(2);
        Assert.Empty(view.Last(3).Filter);
        Assert.StartsWith("Equipment ASC, NetworkName ASC", view.Last(3).Order);
        Assert.Empty(view.Page.FindAll(Equip + " .clay-vf-icon--active"));
        Assert.Equal(2, view.Page.FindAll(Equip + " .chip-sort-badge").Count);
        Check(view, 3, 2, 1, 10, 52);
        await view.Filter(3, "IsIt", "не ИТ");
        Assert.Contains("IsIt", view.Last(3).Filter);
    }

    /// <summary>Перемешанные связи и равные значения на границах. Эталон не строится из SQL.</summary>
    [Theory]
    [InlineData(0, 102, "Notes")]
    [InlineData(1, 12, "Port")]
    [InlineData(2, 12, "State")]
    [InlineData(3, 12, "NetworkName")]
    [InlineData(4, 12, "Company")]
    public async Task R1Ties(int section, int total, string column)
    {
        int[] counts = [0, 0, 0, 0, 0];
        counts[section] = Math.Max(total, 101);
        await using var view = new Screen(false, counts);
        view.Counts[section] = total;
        view.CustomSection = section;
        int width = section == 0 ? 10 : 5;
        int pages = (total + width - 1) / width;
        int GroupOf(int n) => n <= total / 2 + 1 ? 0 : 1;
        string Expected(int n) => section switch
        {
            0 => $"P{(n - 1) / 2 + 1:D2}/L{(n - 1) % 2 + 1}",
            1 => $"S{n:D2}",
            2 => $"Printer-{n:D2}",
            3 => $"SIM-{n:D2}",
            _ => $"http://localhost/Person?id={n}"
        };
        Row Make(int n)
        {
            var key = GroupOf(n) == 0 ? "A" : "B";
            int id = section == 0 ? 1 : section == 2 || section == 3 ? (n - 1) / 4 + 1 : n;
            var row = Script.Row(("Id", id), (column, key));
            if (section == 0)
            {
                row["PhoneId"] = (n - 1) / 2 + 1;
                row["PhoneNumber"] = $"P{(n - 1) / 2 + 1:D2}";
                row["NetworkId"] = (n - 1) % 2 + 1;
                row["NetworkNamePort"] = $"L{(n - 1) % 2 + 1}";
                row["SocketName"] = "Общая";
            }
            if (section == 1) { row["Stack"] = $"S{n:D2}"; row["EquipmentId"] = 1000 + n; }
            if (section == 2) { row["Employee"] = $"Работник-{id}"; row["PrinterLocationId"] = n; row["DefaultPrinter"] = $"Printer-{n:D2}"; }
            if (section == 3) { row["EmployeeId"] = (n - 1) / 2 + 1; row["Equipment"] = $"SIM-{n:D2}"; row["LocationNotes"] = ""; row["IsIt"] = true; }
            return row;
        }
        var all = Enumerable.Range(1, total).ToArray();
        view.SourceRows = all.OrderBy(n => n * 37 % 103).Select(Make).ToArray();
        await view.Size(section, width);
        foreach (bool desc in new[] { false, true })
        {
            await view.Sort(section, column);
            var expected = (desc ? all.OrderByDescending(GroupOf).ToArray() : all).Select(Expected).ToArray();
            for (int step = 1; step <= 2 * pages - 1; step++)
            {
                int page = step <= pages ? step : 2 * pages - step;
                if (step > 1) await view.Go(section, step <= pages ? ^2 : ^3);
                var read = view.Last(section);
                Assert.StartsWith(column + (desc ? " DESC" : " ASC"), read.Order);
                Assert.True(read.Ordered);
                Assert.Equal((page - 1) * width + 1, read.Start);
                Assert.Equal(page * width, read.End);
                var actual = view.Page.FindAll(view.Selector(section) + " tbody tr").Select(r => section switch
                {
                    0 => string.Join("/", r.QuerySelectorAll(".locations-search-connections a").Select(a => a.TextContent.Trim())),
                    1 => r.QuerySelector("a")!.TextContent.Trim(),
                    2 => r.QuerySelectorAll("a").Last().TextContent.Trim(),
                    3 => r.QuerySelector("a")!.TextContent.Trim(),
                    _ => r.QuerySelector("a")!.GetAttribute("href")!
                }).ToArray();
                Assert.Equal(expected.Skip((page - 1) * width).Take(width), actual);
                output.WriteLine($"{Names[section]} {read.Order} {read.Start}..{read.End} {string.Join(",", actual)}");
            }
        }
        await view.Sort(section, column);
        Assert.Empty(view.Page.FindAll(view.Selector(section) + " .chip-sort-badge"));
        if (section == 1)
        {
            await view.Sort(section, "Stack");
            await view.Sort(section, "Stack");
            await view.Sort(section, "Port");
            Assert.StartsWith("Port ASC, Stack DESC, Id", view.Last(section).Order);
            var expected = all.OrderBy(GroupOf).ThenByDescending(n => n).Select(Expected);
            var actual = new List<string>();
            for (int page = 1; page <= pages; page++)
            {
                if (page > 1) await view.Go(section, ^2);
                actual.AddRange(view.Page.FindAll("#location-network tbody tr")
                    .Select(row => row.QuerySelector("a")!.TextContent.Trim()));
            }
            Assert.Equal(expected, actual);
        }
    }

    /// <summary>Команды фильтра старого грида не могут изменить фильтр на новом узле.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task R1QueuedFilter(bool clear)
    {
        await using var view = new Screen(false, 0, 0, 0, 51, 0);
        if (!clear) await view.Filter(3, "IsIt", "не ИТ");
        var old = view.Page.FindComponent<ClayGrid<LocationEquipmentRow>>().Instance.OnQueryChanged;
        await view.Select(2);
        var query = new ClayDataQuery { PageSize = 50, CompositeFilter = new() };
        if (!clear) query.CompositeFilter.Nodes.Add(new Clayzor.Lib.Web.Controls.Components.Filter.ValueFilter { Column = "IsIt", Values = [true] });
        int before = view.Reads.Count;
        await view.Page.InvokeAsync(() => old.InvokeAsync(query));
        Assert.Equal(before, view.Reads.Count);
        Assert.Equal(clear, view.Last(3).Filter.Contains("IsIt"));
        Assert.Equal(clear, view.Page.FindAll(Equip + " .clay-vf-icon--active").Count != 0);
        Check(view, 3, 2, 1, 50, clear ? 51 : 52);
    }

    /// <summary>Малая выдача доступна целиком без поля размера по правилу G1.</summary>
    [Fact]
    public async Task R1CompactAgain()
    {
        await using var view = new Screen(false, 0, 61, 0, 0, 0);
        await view.Size(1, 10);
        view.Counts[1] = 8;
        await view.Go(1, ^2);
        Check(view, 1, 1, 1, 10, 8);
        Assert.Empty(view.Page.FindAll("#location-network .clay-grid-paginator"));
    }

    /// <summary>Смена узла во время второго SELECT не принимает данные A даже при игнорировании отмены.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R1LateRecoveryRows(bool error)
    {
        await using var view = new Screen(false, 0, 0, 0, 11, 0);
        await view.Size(3, 5);
        var gate = new Gate(true, error);
        view.Counts[3] = 10;
        view.Intercept = (r, a) => r.Node == 1 && r.Section == 3 && r.Start == 6 ? gate.Hold(a) : a;
        var first = view.Go(3, ^1);
        Task next = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            next = view.Select(3);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            gate.Released.TrySetResult();
            await Task.WhenAll(first, next).WaitAsync(Timeout);
        }
        view.Selected(3);
        Check(view, 3, 3, 1, 5, 8);
        Assert.Equal(error, view.Errors.HasError);
        Assert.Equal(error ? 0 : 5, gate.Delivered);
        Assert.Empty(view.Page.FindAll(RetryButton));
    }

    /// <summary>Самостоятельный положительный сценарий создания на B при наличии второй страницы.</summary>
    [Fact]
    public async Task R1PositiveInsert()
    {
        await using var view = new Screen(true, 101, 0, 0, 0, 0);
        await view.Select(2);
        view.Selected(2);
        await view.Go(0, ^2);
        await view.Click(Add);
        await SaveSocket(view, "B-PAGE2");
        Assert.Equal((2, "B-PAGE2"), Assert.Single(view.Inserts));
        Assert.Equal("", view.Page.Find(Input).GetAttribute("value") ?? "");
        Assert.Empty(view.Deletes);
    }

}
