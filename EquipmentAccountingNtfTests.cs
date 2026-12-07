using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Новая запись требует явного типа и показывает все применимые ошибки.</summary>
    [Fact]
    public async Task AccountingNew_ReportsMissingOwnerTypeAndDateTogether()
    {
        var fixture = CreateFixture();
        await using var context = fixture.Context;
        var provider = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenAccountingDialogAsync", (object?)null);
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = provider.FindComponent<EquipmentAccountingDialog>();
        await editor.InvokeAsync(() => { editor.Instance.Value.OwnerId = null; editor.Instance.Value.DateFrom = null; });

        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.Contains("Необходимо указать владельца оборудования!", editor.Markup);
        Assert.Contains("как материал или как основное средство!", editor.Markup);
        Assert.Contains("Необходимо указать дату поступления!", editor.Markup);
        Assert.DoesNotContain("Необходимо указать инвентарный номер!", editor.Markup);
        Assert.Equal(0, fixture.Service.SaveAccountingCalls);
        await provider.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
        await opening;
    }

    /// <summary>Недоступный документ не проходит до обработчика записи.</summary>
    [Fact]
    public async Task AccountingWriteOff_MissingDocumentDoesNotWrite()
    {
        var fixture = CreateFixture(accountingDocumentMissing: true);
        await using var context = fixture.Context;
        var provider = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        SetPrivate(page.Instance, "_canUseAccounting", true);
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenAccountingDialogAsync", new EquipmentAccounting
        {
            Id = 17, EquipmentId = 7, OwnerId = 1, IsMaterial = true, DateFrom = DateTime.Today, WriteOffDocumentId = 173,
        });
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = provider.FindComponent<EquipmentAccountingDialog>();

        Assert.Equal(173, editor.Instance.Value.WriteOffDocumentId);
        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.Equal(0, fixture.Service.SaveAccountingCalls);
        Assert.Contains(EquipmentAccounting.WriteOffUnavailableMessage, string.Join(" ", editor.FindAll(".mud-alert").Select(alert => alert.TextContent)));
        await provider.InvokeAsync(() => reference.Close(DialogResult.Cancel()));
        await opening;
    }

    /// <summary>Неизменённый OK закрывает существующую запись без SQL.</summary>
    [Fact]
    public async Task AccountingUnchanged_OkDoesNotWrite()
    {
        var fixture = CreateFixture();
        await using var context = fixture.Context;
        context.JSInterop.Setup<bool>("clayDraftStore.replaceNestedEditorScope", _ => true).SetResult(true);
        var provider = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        SetPrivate(page.Instance, "_canUseAccounting", true);
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenAccountingDialogAsync", new EquipmentAccounting
        {
            Id = 17, EquipmentId = 7, OwnerId = 1, IsMaterial = true, DateFrom = DateTime.Today,
        });
        var reference = await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = provider.FindComponent<EquipmentAccountingDialog>();
        Assert.True(editor.FindComponent<ClayRadioGroup<bool?>>().Instance.Value);

        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();

        Assert.NotNull(await reference.Result.WaitAsync(TimeSpan.FromSeconds(3)));
        await opening;
        Assert.Equal(0, fixture.Service.SaveAccountingCalls);
    }

    /// <summary>Явный выбор материала разрешает создание без инвентарного номера.</summary>
    [Fact]
    public async Task AccountingNew_MaterialSelectionAllowsWrite()
    {
        var fixture = CreateFixture();
        await using var context = fixture.Context;
        var provider = context.Render<MudDialogProvider>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        SetPrivate(page.Instance, "_canUseAccounting", true);
        var added = TrackNextDialog(context);
        var opening = InvokeHandler(page, "OpenAccountingDialogAsync", (object?)null);
        await added.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var editor = provider.FindComponent<EquipmentAccountingDialog>();
        var type = editor.FindComponent<ClayRadioGroup<bool?>>();
        Assert.Null(type.Instance.Value);

        await editor.InvokeAsync(() => type.Instance.ValueChanged.InvokeAsync(true));
        await editor.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync();
        await opening.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, fixture.Service.SaveAccountingCalls);
        Assert.True(fixture.Service.LastAccountingDraft?.IsMaterial);
    }

    /// <summary>Новая запись не начинает вставку при отказе в доступе к документу.</summary>
    [Fact]
    public async Task AccountingInsert_MissingDocumentStopsBeforeInsert()
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Scalar(0)])) { AllowTransactions = true };
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var draft = new EquipmentAccounting
        {
            EquipmentId = 7, OwnerId = 1, IsMaterial = true, DateFrom = DateTime.Today, WriteOffDocumentId = 173,
        };

        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        var error = await Assert.ThrowsAsync<EquipmentAccountingWriteRejectedException>(
            () => draft.SaveEnlistedAsync(db, connection, tx, default));

        Assert.Equal(EquipmentAccounting.WriteOffUnavailableMessage, error.Message);
        Assert.Contains("vwДокументы", Assert.Single(connection.CommandLog));
        Assert.Equal(0, connection.CommittedTransactions);
    }
}
