using System.Reflection;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки NTF имени и PN модели.</summary>
public sealed class ModelEquipmentNtfTests
{
    /// <summary>Оба обязательных поля видны в независимых сообщениях.</summary>
    [Fact]
    public void ModelValidation_ReportsBothMissingFields()
    {
        var errors = new EquipmentModel().ValidateAll();
        Assert.Equal(["Не заполнено поле Тип", "Не заполнено поле Модель"], errors);
    }

    /// <summary>Старый ответ о дубликате не помечает новый PN.</summary>
    [Fact]
    public async Task DuplicateNotice_IsScopedToTheCurrentNameAndPn()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            new() { Scalar = 1, Started = started, Release = release },
            Script.Scalar(0),
            Script.Scalar(1),
        ]));
        using var db = new DbManager("Server=fixture", new FakeSqlErrorHandler(), () => connection);
        var editor = new ModelEquipmentForm();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var model = new EquipmentModel { Id = 7, Name = "Модель" };
        typeof(ModelEquipmentForm).GetField("_model", flags)!.SetValue(editor, model);
        typeof(ModelEquipmentForm).GetField("_canEdit", flags)!.SetValue(editor, true);
        typeof(ModelEquipmentForm).GetProperty("Db", flags)!.SetValue(editor, db);
        var method = typeof(ModelEquipmentForm).GetMethod("ChangeDuplicateFieldAsync", flags)!;
        var notice = typeof(ModelEquipmentForm).GetProperty("DuplicateNotice", flags)!;
        Task Change(string value, bool pn) => (Task)method.Invoke(editor, [value, pn])!;

        var old = Change("старый", true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var next = Change("новый", true);
        release.SetResult();
        await Task.WhenAll(old, next).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Null(notice.GetValue(editor));

        await Change("Новая модель", false);

        Assert.Equal("Уже существует модель оборудования с указанными наименованием и PN", notice.GetValue(editor));
        Assert.Equal("новый", connection.ParameterLog.Last()["PartNumber"]);
        Assert.Equal(7, connection.ParameterLog.Last()["Id"]);
    }
}
