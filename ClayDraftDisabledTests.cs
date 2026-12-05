using Bunit;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки централизованно отключённого клиентского черновика.</summary>
public sealed class ClayDraftDisabledTests
{
    /// <summary>Отключённый RAM-черновик не вызывает JS и не блокирует операции формы.</summary>
    [Fact]
    public async Task DisabledRamDraft_IsHealthyAndDoesNotCallJavaScript()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        await using var service = new ClayDraftService(context.JSInterop.JSRuntime,
            new ClayDraftSettings { Enabled = false });

        var registration = await service.RegisterRamHandleAsync(
            "equipment", "5", "27", 1, "[data-draft-owner]", Guid.NewGuid());

        Assert.False(service.IsEnabled);
        Assert.False(registration.Restore.HasDraft);
        Assert.StartsWith("disabled:", registration.RegistrationId);
        Assert.Equal(0, await registration.SaveTypedAsync("{\"SerialNumber\":\"edited\"}"));
        Assert.Equal(0, await registration.SaveTypedScopeAsync("main", "{}"));
        Assert.Empty((await registration.ApplyRawWithResultAsync()).Pending);
        var readiness = await registration.GetRestoreReadinessAsync();
        Assert.True(readiness.Complete);
        Assert.Empty(readiness.PendingScopes);
        Assert.Empty(readiness.FailedScopes);
        await registration.EnsureScopesCanBeAcceptedAsync(["main"]);
        var health = await registration.GetHealthAsync();
        Assert.True(health.Healthy);
        Assert.Equal(0, health.PendingWrites);
        Assert.False((await registration.ReadEditorCloseStateAsync()).HasRaw);
        Assert.True(await registration.ReplaceEditorScopeAsync("main", 0, "{}"));
        Assert.Empty(context.JSInterop.Invocations);

        await registration.DiscardScopeAsync("main");
        await registration.ReleaseAsync();
        Assert.Empty(context.JSInterop.Invocations);
    }

    /// <summary>Отключение не удаляет прежний черновик: закрытие и очистка не обращаются к хранилищу.</summary>
    [Fact]
    public async Task DisabledDraft_DiscardAndCloseDoNotTouchStorage()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;
        await using var service = new ClayDraftService(context.JSInterop.JSRuntime,
            new ClayDraftSettings { Enabled = false });
        var registration = await service.RegisterRamHandleAsync(
            "equipment", "5", "27", 1, "[data-draft-owner]", Guid.NewGuid());

        await registration.DiscardAsync();
        Assert.Empty(context.JSInterop.Invocations);
    }

    /// <summary>Отсутствие настройки сохраняет прежнее включённое поведение.</summary>
    [Fact]
    public void Settings_DefaultToEnabled()
    {
        Assert.True(new ClayDraftSettings().Enabled);
    }
}
