using Bunit;
using Clayzor.Lib.Web.Controls.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет границу ответа и отображение многострочного подтверждения.</summary>
public sealed class ConfirmDialogNtfTests
{
    /// <summary>Переносы сохраняются, а только явное «Да» возвращает положительный ответ.</summary>
    [Theory]
    [InlineData("Да", false, true)]
    [InlineData("Нет", true, null)]
    public async Task Confirmation_PreservesMessageAndReturnsOnlyExplicitAcceptance(string button, bool canceled, bool? payload)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        var provider = context.Render<MudDialogProvider>();
        const string message = "Добавить примечание:\n<дата и место>\nиз предыдущего расположения?";
        var reference = await context.Services.GetRequiredService<IDialogService>().ShowAsync<ConfirmDialog>("Сообщение",
            new DialogParameters<ConfirmDialog>
            {
                { d => d.Title, "Сообщение" }, { d => d.Message, message }, { d => d.CancelText, "Нет" },
            });
        var dialog = provider.FindComponent<ConfirmDialog>();
        Assert.Equal(message, dialog.Find(".clay-confirm-message").TextContent);
        Assert.Contains("&lt;дата и место&gt;", dialog.Markup);
        Assert.False(reference.Result.IsCompleted);
        await dialog.InvokeAsync(() => dialog.FindAll("button").Single(item => item.TextContent.Trim() == button).ClickAsync());
        var result = await reference.Result.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(result);
        Assert.Equal(canceled, result.Canceled);
        Assert.Equal(payload, result.Data);
    }

    /// <summary>В трёхходовом вопросе только «Нет» запускает ветку восстановления.</summary>
    [Theory]
    [InlineData("Да", false, true)]
    [InlineData("Нет", false, false)]
    [InlineData(null, true, null)]
    public async Task Confirmation_ExplicitRejectionIsNotWindowDismissal(string? button, bool canceled, bool? payload)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        var provider = context.Render<MudDialogProvider>();
        var reference = await context.Services.GetRequiredService<IDialogService>().ShowAsync<ConfirmDialog>("Сообщение",
            new DialogParameters<ConfirmDialog>
            {
                { d => d.CancelText, "Нет" }, { d => d.DistinguishRejection, true },
            });
        if (button is not null)
        {
            var dialog = provider.FindComponent<ConfirmDialog>();
            await dialog.InvokeAsync(() => dialog.FindAll("button").Single(item => item.TextContent.Trim() == button).ClickAsync());
        }
        else await provider.InvokeAsync(() => reference.Close(DialogResult.Cancel()));

        var result = await reference.Result.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(result);
        Assert.Equal(canceled, result.Canceled);
        Assert.Equal(payload, result.Data);
    }
}
