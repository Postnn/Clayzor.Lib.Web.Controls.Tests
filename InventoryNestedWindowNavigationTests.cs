using System.Data;
using System.Reflection;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Services;
using Kesco.App.Web.Inventory.Components.Pages.Equipment;
using Kesco.App.Web.Inventory.Components.Pages.Telefon.Beeline;
using Kesco.App.Web.Inventory.Components.Pages.TerritorialEntity;
using Microsoft.AspNetCore.Components;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет адреса, выдаваемые прикладными командами открытия окон Inventory.</summary>
public sealed class InventoryNestedWindowNavigationTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>Команда шаблона телефона передаёт оконному сервису абсолютный адрес под BaseUri.</summary>
    [Theory]
    [InlineData("/")]
    [InlineData("/Inventory/")]
    public async Task ModelPhoneTemplateUsesApplicationBase(string basePath)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var page = new ModelEquipmentForm();
        typeof(ModelEquipmentForm).GetField("_model", PrivateInstance)!.SetValue(page, new EquipmentModel { Id = 17 });
        SetProperty(typeof(ModelEquipmentForm), page, "JS", context.JSInterop.JSRuntime);
        SetProperty(typeof(ModelEquipmentForm), page, "Navigation", new NestedNavigation(basePath, "Equipment/ModelEquipmentForm?id=17"));
        try
        {
            await RunCommand(page, "OpenPhoneTemplateAsync");

            var call = Assert.Single(context.JSInterop.Invocations["clayOpen"]);
            Assert.Equal($"http://localhost{basePath}Equipment/PhoneTemplateForm?id=17", call.Arguments[0]);
        }
        finally { await page.DisposeAsync(); }
    }

    /// <summary>Переход из договора Билайн использует проверенный ID и базу текущего приложения.</summary>
    [Theory]
    [InlineData("/")]
    [InlineData("/Inventory/")]
    public async Task BeelineSimCommandUsesApplicationBase(string basePath)
    {
        DapperColumnMapper.Initialize();
        await using var context = new BunitContext();
        context.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        var original = new BeelineContract("008", "008", "010", "100", 17, null, "",
            DateTime.UnixEpoch, "", "", false, 0, DateTime.UnixEpoch, null);
        var entries = new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Id", 4))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Администратор_тарифов_связи), ("PersonId", 0))),
            TypedRow(("CanRead", true), ("CanUpdate", false), ("NamedWriter", false)),
            TypedRow(("Number", original.Number), ("BaseNumber", original.BaseNumber),
                ("BudgetNumber", original.BudgetNumber), ("BudgetPhone", original.BudgetPhone),
                ("EquipmentId", original.EquipmentId!), ("Customer", ""), ("UserName", original.UserName),
                ("Actual", original.Actual), ("TimeZone", original.TimeZone), ("EmailManager", original.EmailManager),
                ("HasAccount", original.HasAccount), ("ChangedBy", original.ChangedBy), ("ChangedAt", original.ChangedAt),
                ("ChangedByName", "")),
        ]);
        using var connection = new ScriptedConnection(entries, emulateEquipmentIdentity: false);
        var page = new BeelineParamsForm();
        typeof(BeelineParamsForm).GetField("_contract", PrivateInstance)!.SetValue(page, original);
        SetProperty(typeof(BeelineParamsForm), page, "Windows", new ClayFormWindowService(context.JSInterop.JSRuntime));
        var host = typeof(TerritorialEntityCardBase<BeelineDraft>);
        SetProperty(host, page, "Db", new DbManager("Server=fixture", null, () => connection));
        SetProperty(host, page, "Authentication", new TestAuthenticationStateProvider());
        SetProperty(host, page, "Navigation", new NestedNavigation(basePath, "Telefon/BeelineParams?id=008"));
        SetProperty(host, page, "CurrentUser", new Employee { Id = 4 });
        SetProperty(host, page, "Loading", false);
        try
        {
            await RunCommand(page, "OpenSimAsync");

            Assert.Null(host.GetProperty("Message", PrivateInstance)!.GetValue(page));
            var call = Assert.Single(context.JSInterop.Invocations["clayFormWindow.open"]);
            Assert.Equal($"http://localhost{basePath}Equipment/EquipmentForm?id=17", call.Arguments[0]);
            Assert.Equal("beeline-sim-17", call.Arguments[1]);
            Assert.Empty(entries);
        }
        finally { await page.DisposeAsync(); }
    }

    private static ScriptEntry TypedRow(params (string Name, object Value)[] columns) => new()
    {
        ReaderFactory = () =>
        {
            var table = new DataTable();
            foreach (var column in columns)
                table.Columns.Add(column.Name, column.Value.GetType());
            table.Rows.Add(columns.Select(column => column.Value).ToArray());
            return table.CreateDataReader();
        },
    };

    private static void SetProperty(Type type, object target, string name, object value) =>
        type.GetProperty(name, PrivateInstance)!.SetValue(target, value);

    private static Task RunCommand(object page, string name) =>
        (Task)page.GetType().GetMethod(name, PrivateInstance)!.Invoke(page, null)!;

    private sealed class NestedNavigation : NavigationManager
    {
        internal NestedNavigation(string basePath, string page) =>
            Initialize($"http://localhost{basePath}", $"http://localhost{basePath}{page}");
    }
}
