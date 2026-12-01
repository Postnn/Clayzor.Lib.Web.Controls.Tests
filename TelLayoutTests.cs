using System.Reflection;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.Inventory.Components.Pages.Telefon;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет подписи ClayField и их соответствие компоновке legacy Tel.</summary>
public sealed class TelLayoutTests
{
    /// <summary>Верхние пары и секции используют Left, а Connected/ATS/Notes — Above.</summary>
    [Fact]
    public void Fields_UseLegacyLabelPlacementAndRequiredMarkers()
    {
        var form = new Tel();
        (string Field, string Label)[] left =
        [
            ("_numberOptions", "Номер телефона"), ("_quickCallOptions", "Переадресация"),
            ("_autoDialOptions", "Номер автонабора"), ("_stationOptions", "Станция"),
            ("_typeOptions", "Тип номера"), ("_employeeOptions", "Сотрудник"),
            ("_customerOptions", "Компания заказчик"), ("_drivenOptions", "Ведомый от"),
            ("_displayedOptions", "Отображаемый от"), ("_socketOptions", "Розетка"),
            ("_portSelectOptions", "Порт АТС"), ("_pickupSelectOptions", "Группа перехвата"),
        ];
        foreach (var item in left)
        {
            var options = Options(form, item.Field);
            Assert.Equal(item.Label, Property(options, "Label"));
            Assert.Equal(ClayLabelPlacement.Left, Property(options, "LabelPlacement"));
        }
        foreach (var field in new[] { "_connectedOptions", "_atsDescriptionOptions", "_notesOptions" })
            Assert.Equal(ClayLabelPlacement.Above, Property(Options(form, field), "LabelPlacement"));

        foreach (var field in new[] { "_numberOptions", "_stationOptions", "_typeOptions", "_customerOptions" })
            Assert.True(Property(Options(form, field), "Required") is true);
        foreach (var field in new[] { "_parallelFieldOptions", "_defaultFieldOptions", "_membershipsFieldOptions",
            "_groupFieldOptions", "_equipmentFieldOptions", "_returnDateFieldOptions" })
            Assert.Equal(ClayLabelPlacement.Left, Property(Options(form, field), "Placement"));
    }

    private static object Options(Tel form, string name) =>
        typeof(Tel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;

    private static object? Property(object options, string name) =>
        options.GetType().GetProperty(name)!.GetValue(options);
}
