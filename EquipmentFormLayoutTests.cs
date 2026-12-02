using System.Reflection;
using Clayzor.Lib.Web.Controls.Components.Form;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Equipment.Details;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет общие подписи основной карточки оборудования и её редакторов.</summary>
public sealed class EquipmentFormLayoutTests
{
    /// <summary>Простые и составные поля основной карточки используют ClayField Left.</summary>
    [Fact]
    public void MainFields_UseSharedLeftLabelsAndRequiredMarkers()
    {
        var form = new EquipmentForm();
        (string Field, string Label)[] inputs =
        [
            ("_typeOptions", "Тип"), ("_modelOptions", "Модель"), ("_snOptions", "SN"),
            ("_networkNameOptions", "Сетевое имя"), ("_descriptionOptions", "Примечания"),
            ("_phonePoolOptions", "Пул телефона"), ("_ownerOptions", "Владелец"),
            ("_tenantOptions", "Арендатор"), ("_receiptDocumentOptions", "Документ поступления"),
            ("_shipperOptions", "Поставщик"),
        ];
        foreach (var item in inputs)
        {
            var options = Options(form, item.Field);
            Assert.Equal(item.Label, Property(options, "Label"));
            Assert.Equal(ClayLabelPlacement.Left, Property(options, "LabelPlacement"));
        }
        foreach (var field in new[] { "_typeOptions", "_modelOptions", "_ownerOptions" })
            Assert.True(Property(Options(form, field), "Required") is true);
        Assert.Equal(ClayLabelPlacement.Left, Property(Options(form, "_writeOffOptions"), "LabelPlacement"));
        foreach (var field in new[] { "_phonesFieldOptions", "_cameraFieldOptions", "_macFieldOptions" })
            Assert.Equal(ClayLabelPlacement.Left, Property(Options(form, field), "Placement"));
    }

    /// <summary>Во всех табличных редакторах отсутствуют прежние ручные подписи.</summary>
    [Fact]
    public void DetailEditors_DoNotUseLegacyLabelSpans()
    {
        var root = Directory.GetParent(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Clayzor.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var details = Path.Combine(root!.FullName, "src", "Kesco.App.Web.Inventory", "Components", "Pages", "Equipment", "Details");
        foreach (var file in Directory.EnumerateFiles(details, "*.razor"))
            Assert.DoesNotContain("equipment-ins-label", File.ReadAllText(file));
    }

    /// <summary>Примечания всех табличных редакторов имеют одинаковую высоту две строки.</summary>
    [Theory]
    [InlineData(typeof(EquipmentAccountDialog))]
    [InlineData(typeof(EquipmentPhoneDialog))]
    [InlineData(typeof(EquipmentLocationDialog))]
    [InlineData(typeof(EquipmentResponsibleDialog))]
    [InlineData(typeof(EquipmentComputerDialog))]
    [InlineData(typeof(EquipmentSoftwareDialog))]
    [InlineData(typeof(EquipmentAccountingDialog))]
    public void DetailEditors_NotesUseTwoLines(Type editorType)
    {
        var editor = Activator.CreateInstance(editorType)!;
        var options = editorType.GetField("_notesOptions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
        Assert.Equal(2, Property(options, "Lines"));
    }

    /// <summary>Обязательные поля всех редакторов отмечаются согласованно с их валидацией.</summary>
    [Fact]
    public void DetailEditors_RequiredMarkersMatchValidation()
    {
        (Type Editor, string Field)[] required =
        [
            (typeof(EquipmentResponsibleDialog), "_employeeOptions"),
            (typeof(EquipmentResponsibleDialog), "_fromOptions"),
            (typeof(EquipmentResponsibleDialog), "_toOptions"),
            (typeof(EquipmentLocationDialog), "_locationOptions"),
            (typeof(EquipmentLocationDialog), "_employeeOptions"),
            (typeof(EquipmentLocationDialog), "_fromOptions"),
            (typeof(EquipmentSimDialog), "_phoneOptions"),
            (typeof(EquipmentSimDialog), "_activationOptions"),
            (typeof(EquipmentSimDialog), "_contractOptions"),
            (typeof(EquipmentAccountDialog), "_loginOptions"),
            (typeof(EquipmentSoftwareDialog), "_softwareOptions"),
            (typeof(EquipmentSoftwareDialog), "_installedOptions"),
            (typeof(EquipmentSoftwareDialog), "_distributionOptions"),
            (typeof(EquipmentSoftwareDialog), "_installedAtOptions"),
            (typeof(EquipmentAccountingDialog), "_ownerOptions"),
            (typeof(EquipmentAccountingDialog), "_inventoryOptions"),
            (typeof(EquipmentAccountingDialog), "_receiptFieldOptions"),
            (typeof(EquipmentLicenseDialog), "_typeOptions"),
            (typeof(EquipmentLicenseDialog), "_numberOptions"),
            (typeof(EquipmentLicenseDialog), "_serverOptions"),
            (typeof(EquipmentLicenseDialog), "_clientOptions"),
            (typeof(EquipmentSimServiceDialog), "_nameOptions"),
            (typeof(EquipmentSimServiceDialog), "_fromOptions"),
            (typeof(EquipmentUpsLinkDialog), "_upsOptions"),
            (typeof(EquipmentUpsTestDialog), "_dateTimeOptions"),
            (typeof(EquipmentUpsTestDialog), "_batteryOptions"),
        ];
        foreach (var item in required)
            Assert.True(Property(EditorOptions(item.Editor, item.Field), "Required") is true,
                $"{item.Editor.Name}.{item.Field} должен быть обязательным");

        (Type Editor, string Field)[] optional =
        [
            (typeof(EquipmentResponsibleDialog), "_returnDateOptions"),
            (typeof(EquipmentSimDialog), "_personOptions"),
            (typeof(EquipmentSimDialog), "_pinOptions"),
            (typeof(EquipmentSimServiceDialog), "_typeOptions"),
            (typeof(EquipmentUpsDialog), "_serverOptions"),
            (typeof(EquipmentUpsTestDialog), "_issuesOptions"),
        ];
        foreach (var item in optional)
            Assert.False(Property(EditorOptions(item.Editor, item.Field), "Required") is true,
                $"{item.Editor.Name}.{item.Field} должен оставаться необязательным");
    }

    /// <summary>Временная лицензия отмечает обе даты как обязательные.</summary>
    [Fact]
    public void LicenseEditor_TemporaryTypeRequiresBothDateLabels()
    {
        var editor = new EquipmentLicenseDialog
        {
            Types = [new Clayzor.Lib.Entities.Inventory.LicenseType { Id = 1, Temporary = 1 }],
            Value = new Clayzor.Lib.Entities.Inventory.EquipmentLicense { LicenseTypeId = 1 },
        };
        typeof(EquipmentLicenseDialog).GetMethod("OnParametersSet", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(editor, null);

        Assert.True(Property(GetField(editor, "_fromFieldOptions"), "Required") is true);
        Assert.True(Property(GetField(editor, "_toFieldOptions"), "Required") is true);
    }

    /// <summary>Связанные значения конфигураций компьютера включают условные обязательные маркеры.</summary>
    [Fact]
    public void ComputerEditor_ConfigurationRequirementsFollowRelatedValues()
    {
        var editor = new EquipmentComputerDialog { Configuration2Id = 2 };
        typeof(EquipmentComputerDialog).GetMethod("UpdateConfigurationRequirements", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(editor, null);

        Assert.True(Property(GetField(editor, "_configuration1FieldOptions"), "Required") is true);
        Assert.True(Property(GetField(editor, "_configuration2FieldOptions"), "Required") is true);
    }

    /// <summary>Связь оборудования и телефонного номера использует одинаковые настройки поиска с обеих сторон.</summary>
    [Fact]
    public void RelationSelectors_UseMatchingSearchSettings()
    {
        var equipmentOptions = Options(new EquipmentForm(), "_phoneOptions");
        var tel = new Kesco.App.Web.Inventory.Components.Pages.Telefon.Tel();
        var phoneOptions = typeof(Kesco.App.Web.Inventory.Components.Pages.Telefon.Tel)
            .GetField("_equipmentChoiceOptions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tel)!;

        foreach (var property in new[] { "AutoSelectSingle", "AlwaysShowAdvancedSearch", "MaxItems" })
            Assert.Equal(Property(equipmentOptions, property), Property(phoneOptions, property));
        Assert.Equal("Добавить телефонный номер", Property(equipmentOptions, "Placeholder"));
        Assert.Equal("Добавить оборудование", Property(phoneOptions, "Placeholder"));
    }

    /// <summary>Форма создания оборудования занимает всю доступную ширину контейнера.</summary>
    [Fact]
    public void CreationEditor_UsesFullWidthEntityForm()
    {
        var form = new EquipmentIns();
        var options = typeof(EquipmentIns).GetField("_entityFormOptions", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(form)!;
        Assert.Equal("100%", Property(options, "MaxWidth"));
    }

    private static object EditorOptions(Type editorType, string name)
    {
        var editor = Activator.CreateInstance(editorType)!;
        return GetField(editor, name);
    }

    private static object GetField(object instance, string name) =>
        instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static object? Property(object instance, string name, BindingFlags flags = BindingFlags.Instance | BindingFlags.Public) =>
        instance.GetType().GetProperty(name, flags)!.GetValue(instance);

    private static object Options(EquipmentForm form, string name) =>
        typeof(EquipmentForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;

    private static object? Property(object options, string name) =>
        options.GetType().GetProperty(name)!.GetValue(options);
}
