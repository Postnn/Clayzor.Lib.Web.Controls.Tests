using System.Text.Json;
using Bunit;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.TerritorialEntity;
using Clayzor.Lib.Web.Controls.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class LocationSearchPaginationTests
{
    private sealed partial class Screen
    {
        internal readonly IRenderedComponent<MudPopoverProvider> Popovers;
        internal readonly List<(int Id, int? Territory)> Updates = [];
        internal readonly List<(int Id, string Name, string Notes, bool Active)> SocketWrites = [];
        internal readonly List<(string Kind, int Id, int Value)> Flags = [];
        internal readonly TaskCompletionSource WriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource WriteRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string? Pause;
        internal bool RejectWrite;

        private ScriptEntry WriteStep(string name, int scalar = 0) => new()
        {
            Started = Pause == name ? WriteStarted : null,
            Release = Pause == name ? WriteRelease : null,
            Scalar = scalar,
            AffectedRows = 1,
            Exception = RejectWrite && name != "parent" ? SqlExceptionFactory.Create(547, "fixture declined") : null
        };

        private ScriptEntry? LocationCommand(string sql, Dictionary<string, object?> args)
        {
            if (sql == SQLQueries.SELECT_LocationTerritoryAllowed) return Script.Scalar(1);
            if (sql == SQLQueries.UPDATE_LocationTerritory)
            {
                Updates.Add(((int)args["Id"]!, args["TerritoryId"] as int?));
                return WriteStep("territory");
            }
            if (sql == SQLQueries.UPDATE_LocationOffice || sql == SQLQueries.UPDATE_LocationWorkPlace)
            {
                var field = sql == SQLQueries.UPDATE_LocationOffice ? "Office" : "WorkPlace";
                Flags.Add((field, (int)args["Id"]!, (int)args[field]!));
                return WriteStep(field);
            }
            if (sql == TerritorialEntitySql.LookupById)
                return Script.Rows(Script.Row(("Id", args["Id"]), ("Name", $"Region-{args["Id"]}")));
            if (sql.Contains("FROM dbo.Территории WHERE КодТТерритории IN")) return Script.Rows();
            return null;
        }

        internal async Task<(Task Open, string Id)> OpenTerritory()
        {
            var previous = JSInterop.Invocations["claySelectAdvancedSearch.open"].Count;
            await Click(".locations-search-territory .clay-select-button");
            Page.WaitForElement(".clay-select-advanced");
            var open = Click(".clay-select-advanced");
            Page.WaitForAssertion(() => Assert.Equal(previous + 1, JSInterop.Invocations["claySelectAdvancedSearch.open"].Count));
            var call = JSInterop.Invocations["claySelectAdvancedSearch.open"].Last();
            Assert.Equal("http://localhost/Territories/Search", call.Arguments[0]);
            return (open, (string)call.Arguments[1]!);
        }

        internal async Task FinishTerritory((Task Open, string Id) window, int? value)
        {
            var service = Services.GetRequiredService<ClaySelectAdvancedSearchService>();
            if (value.HasValue) await service.CompleteAsync(window.Id, JsonSerializer.SerializeToElement(value.Value));
            else await service.CancelAsync(window.Id);
            await window.Open.WaitAsync(Timeout);
        }

        internal Task ReturnNode() => Page.InvokeAsync(() => Page.FindAll("button.clay-form-toolbar-button")
            .Single(b => b.TextContent.Trim() == "Выбрать").ClickAsync(new MouseEventArgs()));

        internal int[] Returned => JSInterop.Invocations["claySelectAdvancedSearch.returnValue"]
            .Select(c => (int)c.Arguments[1]!).ToArray();
    }

    /// <summary>Завершение окна территории должно иметь только одного актуального получателя.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(1)]
    public async Task R2Territory(int target)
    {
        await using var view = new Screen(true, 1, 0, 0, 0, 0);
        var window = await view.OpenTerritory();
        try
        {
            if (target != 0) await view.Select(2);
            if (target == 1) await view.Select(1);
        }
        finally { await view.FinishTerritory(window, 42); }
        output.WriteLine($"target={target} UPDATE {string.Join(",", view.Updates)}");
        if (target == 0) Assert.Equal((1, (int?)42), Assert.Single(view.Updates));
        else
        {
            Assert.Empty(view.Updates);
            view.Selected(target);
            await view.FinishTerritory(await view.OpenTerritory(), 43);
            Assert.Equal((target, (int?)43), Assert.Single(view.Updates));
        }
        Assert.Empty(view.Unknown);
    }

    /// <summary>Отмена и отказ записи не дублируют UPDATE. Новое явное действие разрешено.</summary>
    [Fact]
    public async Task R2TerritoryCancelAndRetry()
    {
        await using var view = new Screen(true, 1, 0, 0, 0, 0);
        await view.FinishTerritory(await view.OpenTerritory(), null);
        Assert.Empty(view.Updates);
        view.RejectWrite = true;
        await view.FinishTerritory(await view.OpenTerritory(), 45);
        Assert.True(view.Errors.HasError);
        Assert.Equal((1, (int?)45), Assert.Single(view.Updates));
        view.RejectWrite = false;
        await view.FinishTerritory(await view.OpenTerritory(), 46);
        Assert.Equal(new[] { (1, (int?)45), (1, (int?)46) }, view.Updates);
        Assert.Empty(view.Unknown);
    }

    private const string Notes = "#location-sockets tbody td:nth-child(4) input";

    private static async Task StartDraft(Screen view)
    {
        await view.Click(Add);
        view.Page.WaitForElement(Input).Input("DRAFT-1");
        view.Page.Find(Notes).Input("Примечание");
    }

    /// <summary>После ошибки чтения или удаления A восстанавливается черновик либо возможен явный отказ.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task R2LostDraft(bool missing, bool child, bool discard)
    {
        await using var view = new Screen(true, 1, 0, 0, 0, 0);
        await StartDraft(view);
        view.Card = (node, a) => node != 1 ? a : missing ? Script.Rows() : Script.Error(SqlExceptionFactory.Create(547, "A"));
        if (child) await view.Page.Instance.RefreshFromChildAsync();
        else await view.Refresh();
        Assert.Empty(view.Inserts);
        if (!discard)
        {
            view.Card = null;
            await view.Select(1);
            Assert.Equal("DRAFT-1", view.Page.Find(Input).GetAttribute("value"));
            Assert.Equal("Примечание", view.Page.Find(Notes).GetAttribute("value"));
            await view.Click(Save);
            Assert.Equal((1, "DRAFT-1", "Примечание", true), Assert.Single(view.SocketWrites));
        }
        else
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += _ =>
            {
                opened.TrySetResult();
                return Task.CompletedTask;
            };
            var change = view.Select(2);
            await Task.WhenAny(opened.Task, change).WaitAsync(Timeout);
            Assert.True(opened.Task.IsCompleted, "Выбор B завершился без решения по черновику.");
            view.Dialog.WaitForElement(".clay-editor-cancel-dialog");
            await view.Dialog.FindAll(".clay-editor-cancel-dialog .mud-dialog-actions button")
                .Single(x => x.TextContent.Trim() == "Не сохранять и перейти").ClickAsync(new MouseEventArgs());
            await change.WaitAsync(Timeout);
            view.Selected(2);
            Assert.Empty(view.Page.FindAll(Input));
            Assert.Empty(view.Inserts);
            await view.Click(Add);
            await SaveSocket(view, "B-ONLY");
            Assert.Equal((2, "B-ONLY"), Assert.Single(view.Inserts));
        }
        Assert.Empty(view.Unknown);
    }

    /// <summary>Запись создаётся ровно один раз из неизменяемого набора введённых значений.</summary>
    [Theory]
    [InlineData("parent")]
    [InlineData("insert")]
    public async Task R2InFlight(string stage)
    {
        await using var view = new Screen(true, 0, 0, 0, 0, 0);
        await StartDraft(view);
        view.Pause = stage;
        var queued = view.Page.FindComponents<ClayTextBox>().Select(x => x.Instance.ValueChanged).ToArray();
        var flag = view.Page.FindComponents<ClayCheckbox>().Single(x => x.Instance.Label == null).Instance.StateChanged;
        var save = view.Click(Save);
        Task change = Task.CompletedTask;
        bool locked = false;
        try
        {
            await view.WriteStarted.Task.WaitAsync(Timeout);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
            var active = view.Page.Find("#location-sockets tbody .clay-checkbox");
            locked = view.Page.Find(Input).HasAttribute("disabled") && view.Page.Find(Notes).HasAttribute("disabled")
                && active.ClassList.Contains("clay-checkbox--disabled");
            if (locked)
            {
                await view.Page.InvokeAsync(() => queued[0].InvokeAsync("LATER"));
                await view.Page.InvokeAsync(() => queued[1].InvokeAsync("Позже"));
                await view.Page.InvokeAsync(() => flag.InvokeAsync(false));
                Assert.Equal("DRAFT-1",view.Page.Find(Input).GetAttribute("value"));
                Assert.Equal("Примечание",view.Page.Find(Notes).GetAttribute("value"));
            }
            else
            {
                view.Page.Find(Input).Input("LATER");
                view.Page.Find(Notes).Input("Позже");
                active.Click();
            }
            await view.Click(Save);
            change = view.Select(2);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            view.WriteRelease.TrySetResult();
            await Task.WhenAll(save, change).WaitAsync(Timeout);
        }
        output.WriteLine($"{stage} locked={locked} {string.Join(",", view.SocketWrites)}");
        Assert.Equal((1, "DRAFT-1", "Примечание", true), Assert.Single(view.SocketWrites));
        Assert.True(locked);
        Assert.Empty(view.Unknown);
    }

    /// <summary>Смена узла во время проверки выбора аннулирует старую отправку.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task R2StaleLocationReturn(int target)
    {
        await using var view = new Screen(false, [1, 0, 0, 0, 0], false, true);
        await view.Select(2);
        await view.Select(1);
        view.Selected(1);
        var gate = new Gate(true);
        view.Card = (id, a) => id == 1 ? gate.Hold(a) : a;
        var select = view.ReturnNode();
        Task next = Task.CompletedTask, back = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            next = view.Select(2);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
            if (target == 1)
            {
                back = view.Select(1);
                await view.Page.InvokeAsync(() => Task.CompletedTask);
            }
        }
        finally
        {
            view.Card = null;
            gate.Released.TrySetResult();
            await Task.WhenAll(select, next, back).WaitAsync(Timeout);
        }
        view.Selected(target);
        output.WriteLine("returned before explicit selection: " + string.Join(",", view.Returned));
        Assert.Empty(view.Returned);
        await view.ReturnNode();
        Assert.Equal([target], view.Returned);
    }

    /// <summary>Двойной клик по выбору одного узла не означает два возврата.</summary>
    [Fact]
    public async Task R2DoubleReturn()
    {
        await using var view = new Screen(false, [1, 0, 0, 0, 0], false, true);
        await view.Select(2);
        await view.Select(1);
        view.Selected(1);
        var gate = new Gate(true);
        view.Card = (_, a) => gate.Hold(a);
        var first = view.ReturnNode();
        Task next = Task.CompletedTask;
        try
        {
            await gate.Started.Task.WaitAsync(Timeout);
            next = view.ReturnNode();
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            gate.Released.TrySetResult();
            await Task.WhenAll(first, next).WaitAsync(Timeout);
        }
        Assert.Equal([1], view.Returned);
    }

    /// <summary>Начальное выделение из URL доступно без обхода других узлов.</summary>
    [Fact]
    public async Task R2InitialReturn()
    {
        await using var view = new Screen(false, [1, 0, 0, 0, 0], false, true);
        view.Selected(1);
        await view.ReturnNode();
        Assert.Equal([1], view.Returned);
    }

    /// <summary>Ошибка SQL при проверке выбора допускает явный повтор.</summary>
    [Fact]
    public async Task R2ReturnRetry()
    {
        await using var view = new Screen(false, [1, 0, 0, 0, 0], false, true);
        await view.Select(2);
        await view.Select(1);
        view.Selected(1);
        view.Card = (_, _) => Script.Error(SqlExceptionFactory.Create(547, "verify"));
        await view.ReturnNode();
        Assert.Empty(view.Returned);
        view.Card = null;
        await view.ReturnNode();
        Assert.Equal([1], view.Returned);
    }

    /// <summary>Контекстная команда возвращает узел меню независимо от выделенного.</summary>
    [Fact]
    public async Task R2MenuReturn()
    {
        await using var view = new Screen(false, [1, 0, 0, 0, 0], false, true);
        await view.Select(2);
        await view.Select(1);
        view.Selected(1);
        await view.Click("[data-clay-tree-node='2'] .clay-tree-node-menu button");
        view.Popovers.WaitForAssertion(() => Assert.Contains("Выбрать значение", view.Popovers.Markup));
        await view.Popovers.FindAll(".mud-menu-item").Single(x => x.TextContent.Trim() == "Выбрать значение").ClickAsync(new MouseEventArgs());
        Assert.Equal([2], view.Returned);
    }

    /// <summary>Запись, начатая для A, не меняет управляемые поля B после ожидания.</summary>
    [Theory]
    [InlineData("Office", false)]
    [InlineData("WorkPlace", false)]
    [InlineData("territory", false)]
    [InlineData("Office", true)]
    [InlineData("WorkPlace", true)]
    [InlineData("territory", true)]
    public async Task R2WriteCompletion(string kind, bool error)
    {
        await using var view = new Screen(true, 1, 0, 0, 0, 0);
        view.Pause = kind;
        view.RejectWrite = error;
        var label = kind == "Office" ? "Расположение с отдельной серверной" : "Рабочее место";
        var write = kind == "territory"
            ? view.FinishTerritory(await view.OpenTerritory(), 51)
            : view.Page.FindAll(".locations-search-specifications .clay-checkbox").Single(c => c.TextContent.Trim() == label)
                .ClickAsync(new MouseEventArgs());
        Task select = Task.CompletedTask;
        try
        {
            await view.WriteStarted.Task.WaitAsync(Timeout);
            select = view.Select(2);
            await view.Page.InvokeAsync(() => Task.CompletedTask);
        }
        finally
        {
            view.WriteRelease.TrySetResult();
            await Task.WhenAll(write, select).WaitAsync(Timeout);
        }
        view.Selected(2);
        if (kind == "territory") Assert.Equal((1, (int?)51), Assert.Single(view.Updates));
        else Assert.Equal(1, Assert.Single(view.Flags).Id);
        Assert.Equal(error, view.Errors.HasError);
        Assert.DoesNotContain("Не удалось изменить", view.Page.Markup);
        Assert.DoesNotContain("Region-51", view.Page.Markup);
        Assert.Equal("false", view.Page.FindAll(".locations-search-specifications .clay-checkbox")
            .Single(c => c.TextContent.Trim() == label).GetAttribute("aria-checked"));
        Assert.Empty(view.Unknown);
    }

    /// <summary>После отказа INSERT сохранённый ввод остаётся доступен и разрешён явный повтор.</summary>
    [Fact]
    public async Task R2InsertRetry()
    {
        await using var view = new Screen(true, 0, 0, 0, 0, 0);
        await StartDraft(view);
        view.RejectWrite = true;
        await view.Click(Save);
        Assert.True(view.Errors.HasError);
        Assert.Equal("DRAFT-1", view.Page.Find(Input).GetAttribute("value"));
        Assert.Equal("Примечание", view.Page.Find(Notes).GetAttribute("value"));
        Assert.False(view.Page.Find(Input).HasAttribute("disabled"));
        view.RejectWrite = false;
        await view.Click(Save);
        Assert.Equal(2, view.SocketWrites.Count);
        Assert.Equal(view.SocketWrites[0], view.SocketWrites[1]);
        Assert.Equal("", view.Page.Find(Input).GetAttribute("value") ?? "");
    }
}
