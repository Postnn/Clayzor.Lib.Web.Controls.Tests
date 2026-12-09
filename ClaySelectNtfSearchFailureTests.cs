using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Select;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет доступность старых строк и единичное сообщение после сбоя поиска.</summary>
public sealed class ClaySelectNtfSearchFailureTests
{
    /// <summary>Ошибка открытого поиска показывает один текст и одну кнопку повтора.</summary>
    [Fact]
    public async Task LookupError_IsShownOnceWhilePopupIsOpen()
    {
        await using var context = new BunitContext();
        var source = new Source { Fails = true };
        var changes = new List<int?>();
        var cut = Render(context, source, changes);
        cut.Find(".clay-select-button").Click();

        Assert.Equal(1, cut.FindAll("span,div").Count(item => item.TextContent.Trim() == "Ошибка контрольного чтения"));
        Assert.Single(cut.FindAll(".clay-select-retry"));
        Assert.Empty(changes);
    }

    /// <summary>Повторное открытие после успешного поиска не оставляет выбираемые клавиатурой строки при отказе.</summary>
    [Fact]
    public async Task FailedNewSearch_CannotSelectRowFromPriorSuccessfulSearch()
    {
        await using var context = new BunitContext();
        var source = new Source();
        var changes = new List<int?>();
        var cut = Render(context, source, changes);
        cut.Find(".clay-select-button").Click();
        Assert.Equal("Старая строка", cut.Find(".clay-select-option").TextContent);
        cut.Find(".clay-select-button").Click();
        source.Fails = true;
        cut.Find(".clay-select-button").Click();
        cut.Find("input").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        cut.Find("input").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.Empty(changes);
        Assert.Empty(cut.FindAll(".clay-select-option"));
        Assert.Single(cut.FindAll(".clay-select-retry"));
    }

    /// <summary>Повтор чтения подписи не превращает выбор только для чтения в редактируемый.</summary>
    [Fact]
    public async Task ReadOnly_ResolveRetryDoesNotPublishNewId()
    {
        await using var context = new BunitContext();
        var source = new Source { FailsResolve = true };
        var changes = new List<int?>();
        var cut = Render(context, source, changes,
            new ClaySelectOptions { ReadOnly = true }, p => p.Add(c => c.Value, 42));
        var retry = cut.Find(".clay-select-retry");
        Assert.False(retry.HasAttribute("disabled"));
        source.FailsResolve = false;
        retry.Click();
        Assert.Equal(42, cut.Instance.Value);
        Assert.Equal("Подпись 42", cut.Find("input").GetAttribute("value"));
        Assert.Empty(changes);
    }

    /// <summary>Ошибка кандидата во внешнем окне не предлагает перечитать другой, прежний ID.</summary>
    [Fact]
    public async Task AcknowledgedCandidateFailure_IsRetriedFromTheExternalWindow()
    {
        await using var context = new BunitContext();
        var source = new Source { FailsResolve = true };
        var changes = new List<int?>();
        ClaySelectAdvancedSearchContext? finder = null;
        var done = new TaskCompletionSource<ClaySelectExternalResult<Item, int?>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = Render(context, source, changes,
            new ClaySelectOptions { MinSearchLength = 0, AlwaysShowAdvancedSearch = true }, p => p
                .Add(c => c.Value, 42)
                .Add(c => c.SelectedItem, new Item(42, "Существующий выбор"))
                .Add(c => c.AdvancedSearch, async scope => { finder = scope; return await done.Task; }));
        cut.Find(".clay-select-button").Click();
        var opened = cut.InvokeAsync(() => cut.Find(".clay-select-advanced").ClickAsync());
        try
        {
            cut.WaitForAssertion(() => Assert.NotNull(finder));
            var candidate = ClaySelectExternalResult<Item, int?>.FromValue(99);
            Assert.Equal(ClaySelectReturnDecision.Rejected, await finder!.ApplyAsync(candidate));
            Assert.Equal(42, cut.Instance.Value);
            Assert.Empty(changes);
            Assert.Empty(cut.FindAll(".clay-select-retry"));
            Assert.Contains("Повторите выбор во внешнем справочнике", cut.Markup);

            source.FailsResolve = false;
            Assert.Equal(ClaySelectReturnDecision.Accepted, await finder.ApplyAsync(candidate));
            Assert.Equal(99, Assert.Single(changes));
            Assert.Equal(new int?[] { 99, 99 }, source.RequestedIds);
        }
        finally { done.TrySetResult(null); }
        await opened.WaitAsync(TimeSpan.FromSeconds(3));
    }

    /// <summary>Пустая успешная выдача имеет отдельный текст и не предлагает повтор после ошибки.</summary>
    [Fact]
    public async Task EmptySuccessfulLookup_ShowsLegacyEmptyText()
    {
        await using var context = new BunitContext();
        var cut = Render(context, new Source { Empty = true }, []);
        cut.Find(".clay-select-button").Click();
        Assert.Equal("Ничего не найдено.", cut.Find(".clay-select-popup .clay-select-status").TextContent);
        Assert.Empty(cut.FindAll(".clay-select-read-error"));
    }

    /// <summary>Сетевая и обычная SQL-ошибки показываются в одном баннере, повтор остаётся в селекторе.</summary>
    [Theory]
    [InlineData(53)]
    [InlineData(207)]
    public async Task SqlLookupFailure_RetainsRetryAndExactDiagnostic(int number)
    {
        await using var context = new BunitContext();
        var errors = new ClayErrorService();
        context.Services.AddSingleton(errors);
        var failure = SqlExceptionFactory.Create(number, "fixture lookup SQL failure");
        var queue = new Queue<ScriptEntry>([
            Script.Error(failure),
            Script.Rows(Script.Row(("Id", 7))),
        ]);
        using var connection = new ScriptedConnection(queue);
        using var db = new DbManager("Server=fixture;Database=Lookup", errors, () => connection);
        const string sql = "SELECT Id FROM FixtureLookup WHERE Owner=@Owner";
        var source = new Source
        {
            SearchOverride = async (_, ct) => new ClaySelectResult<Item>
            {
                Items = (await db.QueryRequiredAsync<int>(sql, new { Owner = 42 }, ct))
                    .Select(id => new Item(id, "Результат повтора")).ToList(),
            },
        };
        var cut = Render(context, source, []);
        var bar = context.Render<ClayErrorBar>();

        await cut.Find(".clay-select-button").ClickAsync();

        Assert.Single(cut.FindAll(".clay-select-retry"));
        Assert.Empty(cut.FindAll(".clay-error-details"));
        Assert.DoesNotContain("fixture lookup SQL failure", cut.Markup);
        Assert.Single(bar.FindAll(".clay-error-bar"));
        Assert.Contains("fixture lookup SQL failure", bar.Markup);
        bar.Find(".clay-error-details").Click();
        var details = bar.Find(".clay-error-details-wrapper").TextContent;
        Assert.Contains(sql, details);
        Assert.Contains("42", details);
        Assert.Contains("Database=Lookup", details);

        await cut.Find(".clay-select-retry").ClickAsync();
        Assert.Empty(cut.FindAll(".clay-select-read-error"));
        Assert.Equal(2, connection.CommandLog.Count);
        cut.WaitForAssertion(() => Assert.Contains("Результат повтора", cut.Markup));
        Assert.Empty(queue);
    }

    private static IRenderedComponent<ClaySelect<Item, int?>> Render(BunitContext context, Source source, List<int?> changes, ClaySelectOptions? options = null,
        Action<ComponentParameterCollectionBuilder<ClaySelect<Item, int?>>>? configure = null)
    {
        context.Services.AddMudServices();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        return context.Render<ClaySelect<Item, int?>>(p =>
        {
            p
            .Add(c => c.ValueSelector, value => (int?)value.Id)
            .Add(c => c.TextSelector, value => value.Label)
            .Add(c => c.DataSource, source)
            .Add(c => c.Options, options ?? new ClaySelectOptions { MinSearchLength = 0, ReadErrorText = "Ошибка контрольного чтения" })
            .Add(c => c.ValueChanged, id => changes.Add(id));
            configure?.Invoke(p);
        });
    }

    private sealed record Item(int Id, string Label);

    private sealed class Source : IClaySelectDataSource<Item, int?>
    {
        public bool Fails { get; set; }
        public Func<ClaySelectSearchRequest, CancellationToken, Task<ClaySelectResult<Item>>>? SearchOverride { get; set; }
        public bool FailsResolve { get; set; }
        public bool Empty { get; set; }
        public List<int?> RequestedIds { get; } = [];

        public Task<ClaySelectResult<Item>> SearchAsync(ClaySelectSearchRequest request, CancellationToken cancellationToken = default) =>
            SearchOverride?.Invoke(request, cancellationToken) ??
            (Fails ? Task.FromException<ClaySelectResult<Item>>(new InvalidOperationException("read failed")) :
                Task.FromResult(new ClaySelectResult<Item> { Items = Empty ? [] : [new(7, "Старая строка")] }));

        public Task<Item?> GetByIdAsync(int? id, CancellationToken cancellationToken = default)
        {
            RequestedIds.Add(id);
            return FailsResolve ? Task.FromException<Item?>(new InvalidOperationException("resolve failed")) :
                Task.FromResult<Item?>(id is int value ? new(value, $"Подпись {value}") : null);
        }
    }
}
