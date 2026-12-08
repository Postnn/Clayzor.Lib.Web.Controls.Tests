using System.Text.Json;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Tests;

public sealed partial class EquipmentFormTests
{
    /// <summary>Вызывающая карточка принимает ответ FinderTel только после добавления одной локальной связи.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinderTelAcknowledgesOnlyAnAppliedEquipmentPhone(bool changedLocation)
    {
        var fixture = CreateFixture(phones: true);
        await using var context = fixture.Context;
        context.Services.AddScoped<ClaySelectAdvancedSearchService>();
        context.Services.AddScoped<DbManager>(_ => CreateDb(Script.Rows(),
            Script.Rows(Script.Row(("Id", 19), ("Name", "Выбранный номер")))));
        var service = context.Services.GetRequiredService<ClaySelectAdvancedSearchService>();
        var page = context.Render<EquipmentForm>();
        WaitForSn(page, "CLAY_TEST_7");
        var phones = (List<EquipmentPhoneLink>)GetPrivate(page.Instance, "_phones")!;
        var pending = InvokeHandler(page, "OpenPhoneFinderAsync", new ClaySelectAdvancedSearchContext());
        page.WaitForAssertion(() => Assert.Single(context.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        var call = Assert.Single(context.JSInterop.Invocations["claySelectAdvancedSearch.open"]);
        var requestId = Assert.IsType<string>(call.Arguments[1]);
        Assert.Equal(true, call.Arguments[4]);
        var value = JsonSerializer.SerializeToElement(19);

        try
        {
            if (changedLocation)
            {
                await page.InvokeAsync(() => CurrentModel(page.Instance).LocationId = 99);
                Assert.Equal("Stale", await service.ApplyAsync(requestId, 1, value));
                Assert.DoesNotContain(phones, link => link.PhoneId == 19);
                return;
            }

            Assert.Equal("Rejected", await service.ApplyAsync(requestId, 1, value));
            Assert.False(pending.IsCompleted);
            Assert.DoesNotContain(phones, link => link.PhoneId == 19);

            Assert.Equal("Accepted", await service.ApplyAsync(requestId, 2, value));
            await pending;
            Assert.Equal("Accepted", await service.ApplyAsync(requestId, 2, value));

            var phone = Assert.Single(phones, link => link.PhoneId == 19);
            Assert.Equal("Выбранный номер", phone.Description);
            Assert.Equal(0, fixture.Service.UpdateCalls);
        }
        finally
        {
            await service.CancelAsync(requestId);
            await pending;
        }
    }
}
