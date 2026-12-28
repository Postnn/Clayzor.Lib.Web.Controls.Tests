using Bunit;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет восстановление окна фильтра, отдельно от пустого результата.</summary>
public sealed class GridValueFilterNtfTests
{
    /// <summary>Сбой допускает повтор, но до загрузки успешных значений не применяет фильтр.</summary>
    [Fact]
    public async Task ValueFilterLoadFailure_CanRetryInSameDialog()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddScoped<ClayErrorService>();
        var provider = context.Render<MudDialogProvider>();
        var reads = 0;
        var reference = await context.Services.GetRequiredService<IDialogService>().ShowAsync<ClayColumnValueFilterDialog>("Фильтр",
            new DialogParameters<ClayColumnValueFilterDialog>
            {
                { d => d.ColumnDisplayName, "Модель" }, { d => d.ColumnSqlName, "Model" },
                { d => d.LoadValues, () => ++reads == 1
                    ? Task.FromException<DistinctValuesResult>(new InvalidOperationException("fixture read failed"))
                    : Task.FromResult(new DistinctValuesResult { Values = ["контрольное значение"] }) },
            });
        provider.WaitForAssertion(() => Assert.Contains("Не удалось загрузить значения", provider.Markup));
        Assert.DoesNotContain("fixture read failed", provider.Markup);
        Assert.DoesNotContain(provider.FindAll("button"), item => item.TextContent.Trim() == "OK");
        await provider.FindAll("button").Single(item => item.TextContent.Trim() == "Повторить").ClickAsync();
        provider.WaitForAssertion(() => Assert.Contains("контрольное значение", provider.Markup));
        Assert.Equal(2, reads);
        Assert.False(reference.Result.IsCompleted);
        await provider.FindAll("button").Single(item => item.TextContent.Trim() == "Отмена").ClickAsync();
        Assert.True((await reference.Result.WaitAsync(TimeSpan.FromSeconds(2)))?.Canceled);
    }

    /// <summary>Ноль доступных значений не снимает ранее установленный фильтр по ошибке.</summary>
    [Fact]
    public async Task EmptyValueFilterResult_IsNotAnErrorOrAnApplyAction()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddScoped<ClayErrorService>();
        var provider = context.Render<MudDialogProvider>();
        _ = await context.Services.GetRequiredService<IDialogService>().ShowAsync<ClayColumnValueFilterDialog>("Фильтр",
            new DialogParameters<ClayColumnValueFilterDialog>
            {
                { d => d.ColumnDisplayName, "Модель" }, { d => d.ColumnSqlName, "Model" },
                { d => d.LoadValues, () => Task.FromResult(new DistinctValuesResult()) },
            });
        provider.WaitForAssertion(() => Assert.Contains("Нет значений для фильтрации", provider.Markup));
        Assert.DoesNotContain("Повторить", provider.Markup);
        Assert.DoesNotContain(provider.FindAll("button"), item => item.TextContent.Trim() == "OK");
    }
}
