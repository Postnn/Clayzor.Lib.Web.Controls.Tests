using System.Reflection;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет общие подписи и компоновку полей модели оборудования.</summary>
public sealed class ModelEquipmentLayoutTests
{
    /// <summary>Все простые и составные поля используют ClayField с подписью слева.</summary>
    [Fact]
    public void Fields_UseSharedLeftLabelsAndRequiredMarkers()
    {
        var form = new ModelEquipmentForm();
        (string Field, string Label)[] inputs =
        [
            ("_typeOptions", "Тип оборудования"),
            ("_modelNameOptions", "Модель"),
            ("_resourceOptions", "Ресурс"),
            ("_partNumberOptions", "PN"),
            ("_monitorSizeOptions", "Размер монитора"),
            ("_cpuOptions", "CPU"),
            ("_lifeTimeOptions", "Срок службы"),
            ("_driverOptions", "Драйвер"),
            ("_descriptionOptions", "Примечания"),
            ("_memoryBanksOptions", "кол-во банков"),
        ];
        foreach (var item in inputs)
        {
            var options = Options(form, item.Field);
            Assert.Equal(item.Label, Property(options, "Label"));
            Assert.Equal(ClayLabelPlacement.Left, Property(options, "LabelPlacement"));
        }

        Assert.True(Property(Options(form, "_typeOptions"), "Required") is true);
        Assert.True(Property(Options(form, "_modelNameOptions"), "Required") is true);
        foreach (var field in new[] { "_multimediaFieldOptions", "_networkFieldOptions", "_memoryFieldOptions", "_phoneTemplateFieldOptions" })
            Assert.Equal(ClayLabelPlacement.Left, Property(Options(form, field), "Placement"));
    }

    private static object Options(ModelEquipmentForm form, string name) =>
        typeof(ModelEquipmentForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;

    private static object? Property(object options, string name) =>
        options.GetType().GetProperty(name)!.GetValue(options);
}
