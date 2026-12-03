#pragma warning disable MUD0012
using Bunit;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки единого индикатора блокирующих операций формы.</summary>
public sealed class ClayFormBusyScopeTests
{
    /// <summary>Первая завершённая операция не скрывает индикатор до завершения последней.</summary>
    [Fact]
    public async Task ParallelOperations_KeepIndicatorUntilLastOperationCompletes()
    {
        using var scope = new ClayFormBusyScope();
        var first = scope.BeginOperation("Первая операция");
        var second = scope.BeginOperation("Вторая операция");

        await WaitUntilVisibleAsync(scope);
        Assert.Equal(2, scope.ActiveCount);
        Assert.Equal("Вторая операция", scope.Label);

        first.Dispose();
        Assert.True(scope.IsVisible);
        Assert.Equal(1, scope.ActiveCount);

        second.Dispose();
        Assert.False(scope.IsVisible);
        Assert.Equal(0, scope.ActiveCount);
        Assert.Null(scope.Label);
    }

    /// <summary>Короткая операция не вызывает вспышку индикатора.</summary>
    [Fact]
    public async Task ShortOperation_NeverShowsIndicator()
    {
        using var scope = new ClayFormBusyScope();
        scope.BeginOperation("Быстрая операция").Dispose();

        await Task.Delay(180);

        Assert.False(scope.IsVisible);
        Assert.Equal(0, scope.ActiveCount);
    }

    /// <summary>Повторное освобождение аренды не завершает чужую активную операцию.</summary>
    [Fact]
    public async Task DoubleDispose_DoesNotDecrementOtherOperation()
    {
        using var scope = new ClayFormBusyScope();
        var first = scope.BeginOperation("Первая операция");
        var second = scope.BeginOperation("Вторая операция");
        await WaitUntilVisibleAsync(scope);

        first.Dispose();
        first.Dispose();

        Assert.Equal(1, scope.ActiveCount);
        Assert.True(scope.IsVisible);
        second.Dispose();
    }

    /// <summary>Независимые формы не влияют на индикаторы друг друга.</summary>
    [Fact]
    public async Task IndependentScopes_DoNotShareState()
    {
        using var firstScope = new ClayFormBusyScope();
        using var secondScope = new ClayFormBusyScope();
        var first = firstScope.BeginOperation("Первая форма");
        var second = secondScope.BeginOperation("Вторая форма");
        await WaitUntilVisibleAsync(firstScope);
        await WaitUntilVisibleAsync(secondScope);

        first.Dispose();

        Assert.False(firstScope.IsVisible);
        Assert.True(secondScope.IsVisible);
        second.Dispose();
    }

    /// <summary>Две дочерние операции формы отображаются одним общим overlay.</summary>
    [Fact]
    public async Task EntityForm_TwoChildOperations_RenderOneOverlay()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ClayFormBusyScope? scope = null;
        var cut = ctx.Render<ClayEntityForm>(parameters => parameters
            .Add(component => component.ChildContent, ScopeProbe(value => scope = value)));
        Assert.NotNull(scope);
        var first = scope.BeginOperation("Первая операция");
        var second = scope.BeginOperation("Вторая операция");

        Assert.Single(cut.FindComponents<MudOverlay>());
        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<MudOverlay>().Instance.Visible));
        first.Dispose();
        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<MudOverlay>().Instance.Visible));

        second.Dispose();
        cut.WaitForAssertion(() => Assert.False(cut.FindComponent<MudOverlay>().Instance.Visible));
    }

    /// <summary>Состояние загрузки самой формы использует тот же общий overlay и переданную подпись.</summary>
    [Fact]
    public async Task EntityForm_Loading_UsesSharedOverlayAndText()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();

        var cut = ctx.Render<ClayEntityForm>(parameters => parameters
            .Add(component => component.Loading, true)
            .Add(component => component.LoadingText, "Сохранение оборудования…"));

        cut.WaitForAssertion(() =>
        {
            Assert.True(cut.FindComponent<MudOverlay>().Instance.Visible);
            var busy = cut.Find(".clay-entity-form-layout > .mud-overlay .clay-busy");
            Assert.Contains("Сохранение оборудования…", busy.TextContent);
        });
    }

    /// <summary>Короткая первичная загрузка формы не вызывает вспышку и пустой экран с индикатором.</summary>
    [Fact]
    public async Task EntityForm_ShortLoading_NeverShowsOverlay()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayEntityForm>(parameters => parameters
            .Add(component => component.Loading, true));

        cut.Render(parameters => parameters.Add(component => component.Loading, false));
        await Task.Delay(180);

        Assert.False(cut.FindComponent<MudOverlay>().Instance.Visible);
    }

    private static async Task WaitUntilVisibleAsync(ClayFormBusyScope scope)
    {
        var visible = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scope.Changed += OnChanged;
        if (scope.IsVisible)
            visible.TrySetResult();
        await visible.Task.WaitAsync(TimeSpan.FromSeconds(2));
        scope.Changed -= OnChanged;

        void OnChanged()
        {
            if (scope.IsVisible)
                visible.TrySetResult();
        }
    }

    private static RenderFragment ScopeProbe(Action<ClayFormBusyScope> received) => builder =>
    {
        builder.OpenComponent<BusyScopeProbe>(0);
        builder.AddAttribute(1, nameof(BusyScopeProbe.ScopeReceived), received);
        builder.CloseComponent();
    };

    /// <summary>Передаёт тесту каскадный scope ближайшей формы.</summary>
    public sealed class BusyScopeProbe : ComponentBase
    {
        [CascadingParameter] private ClayFormBusyScope? Scope { get; set; }

        /// <summary>Получает scope при инициализации дочернего компонента.</summary>
        [Parameter] public Action<ClayFormBusyScope>? ScopeReceived { get; set; }

        /// <inheritdoc />
        protected override void OnInitialized()
        {
            Assert.NotNull(Scope);
            ScopeReceived?.Invoke(Scope);
        }
    }
}
