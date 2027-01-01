using System.Reflection;
using System.Text.Json;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.BProjects;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Transactions;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Bunit;
using Dapper;
using Kesco.App.Web.Transactions.Components.Pages;
using Kesco.App.Web.Transactions.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionPageStateTests
{
    [Fact]
    public async Task FinOpWrite_DraftConflictStopsBeforeInputOrDml()
    {
        var js = new PageJsRuntime();
        var page = new FinOp();
        var row = new FinancialTransaction { Id = 42, GroupId = 2, TypeId = 12 };
        SetMember(page, "_entry", new FinOpEntry { Id = 42 });
        SetMember(page, "_original", row);
        SetMember(page, "_model", row.Clone());
        SetMember(page, "_access", new TransactionAccess { CanBrowse = true, CanEdit = true, WriteRealization = true });
        SetMember(page, "_loaded", true);
        SetMember(page, "_draftConflict", true);
        SetMember(page, "JS", js);

        await Invoke(page, "Write", false, Array.Empty<TransactionWarningKind>());

        Assert.Empty(js.Calls);
    }

    [Theory]
    [InlineData(999, false)]
    [InlineData(201, true)]
    [InlineData(0, true)]
    public void FinOpScope_UiUsesSameLocalOrGlobalAreaAsServer(int rolePerson, bool expected)
    {
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        var session = new TransactionUserContext(users);
        var employee = new Employee { Id = 54 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)Роли.Финансист_реализации, PersonId = rolePerson }]);
        SetMember(session, "CurrentUser", employee);
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var page = new FinOp();
        SetMember(page, "Session", session);
        SetMember(page, "_entry", new FinOpEntry { Id = 42 });
        SetMember(page, "_original", original);
        SetMember(page, "_model", original.Clone());
        SetMember(page, "_access", new TransactionAccess { CanBrowse = true, CanEdit = true, WriteRealization = true });

        Assert.Equal(expected, Call<bool>(page, "get_Writable"));
    }

    [Fact]
    public void FinOpPresence_UsesOnlyConfirmedSavedEntity()
    {
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", new Employee { Id = 54 });
        var page = new FinOp();
        SetMember(page, "Session", session);
        SetMember(page, "_loaded", true);
        SetMember(page, "_access", new TransactionAccess { CanBrowse = true });
        SetMember(page, "_original", new FinancialTransaction());
        SetMember(page, "_model", new FinancialTransaction());
        Assert.Null(Call<ClayPresenceTarget?>(page, "GetPresenceTarget"));

        var row = new FinancialTransaction { Id = 42 };
        SetMember(page, "_original", row);
        SetMember(page, "_model", row.Clone());
        var target = Call<ClayPresenceTarget?>(page, "GetPresenceTarget");
        Assert.NotNull(target);
        Assert.Equal(ClayPresenceKey.Create("DS_doc", "vwТранзакции", 42), target!.Key);
        SetMember(page, "_model", new FinancialTransaction { Id = 43 });
        Assert.Null(Call<ClayPresenceTarget?>(page, "GetPresenceTarget"));
    }

    [Fact]
    public async Task FinOpReadState_InputAndPendingDeliveryAreNotClean()
    {
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var js = new PageJsRuntime();
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "_original", original);
        SetMember(page, "_model", original.Clone());
        SetMember(page, "_loaded", true);

        CallVoid(page, "TrackInput");
        js.Responses.Enqueue(true);
        var inputState = await (Task<ClayEditorState?>)Start(page, "ReadState");
        Assert.True(inputState!.Modified);

        SetMember(page, "_rawPending", false);
        SetMember(page, "_pendingParentRefresh", Guid.NewGuid().ToString("N"));
        js.Responses.Enqueue(false);
        var deliveryState = await (Task<ClayEditorState?>)Start(page, "ReadState");
        Assert.True(deliveryState!.Modified);
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpReadState_ReturnedRawValueDoesNotCountAsChange()
    {
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var js = new PageJsRuntime();
        await using var drafts = new ClayDraftService(js);
        var registration = await drafts.RegisterRamHandleAsync("Transactions.FinOp", "42", "54", 1,
            "#finop-test", Guid.NewGuid());
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "_draft", registration);
        SetMember(page, "_original", original);
        SetMember(page, "_model", original.Clone());
        SetMember(page, "_loaded", true);
        CallVoid(page, "TrackInput");
        js.Responses.Enqueue(false);
        js.Responses.Enqueue(new ClayDraftEditorCloseState(7, true, ["main"]));

        var state = await (Task<ClayEditorState?>)Start(page, "ReadState");

        Assert.NotNull(state);
        Assert.False(state!.Modified);
        Assert.False(GetMember<bool>(page, "_rawPending"));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpBeforeNavigation_CleanSavedDraftIsClosed()
    {
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var js = new PageJsRuntime();
        await using var drafts = new ClayDraftService(js);
        var registration = await drafts.RegisterRamHandleAsync("Transactions.FinOp", "42", "54", 1,
            "#finop-test", Guid.NewGuid());
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "_draft", registration);
        SetMember(page, "_original", original);
        SetMember(page, "_model", original.Clone());
        SetMember(page, "_loaded", true);
        js.Responses.Enqueue(false);
        var navigation = new LocationChangingContext { TargetLocation = "http://localhost/finop.aspx" };

        await Invoke(page, "BeforeNavigationAsync", navigation);

        Assert.False(NavigationPrevented(navigation));
        Assert.True(GetMember<bool>(page, "_allowConfirmedNavigation"));
        Assert.Null(GetMember<ClayDraftRegistration?>(page, "_draft"));
        Assert.Single(js.Calls, x => x.Name == "clayDraftStore.closeRam");
        await page.DisposeAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinOpBeforeNavigation_UndeliveredParentRefreshRequiresExplicitChoice(bool abandon)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        var dialogs = context.Render<MudDialogProvider>();
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var parent = Guid.NewGuid().ToString("N");
        var js = new PageJsRuntime();
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "Dialogs", context.Services.GetRequiredService<IDialogService>());
        SetMember(page, "_original", original);
        SetMember(page, "_model", original.Clone());
        SetMember(page, "_loaded", true);
        SetMember(page, "_pendingParentRefresh", parent);
        js.Responses.Enqueue(false);
        var navigation = new LocationChangingContext { TargetLocation = "http://localhost/finop.aspx" };

        var operation = dialogs.InvokeAsync(() => Start(page, "BeforeNavigationAsync", navigation));
        var choice = abandon ? "Перейти без передачи" : "Остаться";
        dialogs.WaitForAssertion(() => Assert.Contains(choice, dialogs.Markup));
        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(button => button.TextContent.Trim() == choice).ClickAsync());
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(!abandon, NavigationPrevented(navigation));
        Assert.Equal(abandon, GetMember<bool>(page, "_allowConfirmedNavigation"));
        Assert.Equal(abandon, GetMember<string?>(page, "_pendingParentRefresh") is null);
        Assert.Single(js.Calls, x => x.Name == "transactionsEditor.refreshParent");
        Assert.DoesNotContain(js.Calls, x => x.Name.StartsWith("clayDialogResult.finish", StringComparison.Ordinal));
        await page.DisposeAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinOpBeforeNavigation_RawInputRequiresConfirmation(bool confirmed)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        var dialogs = context.Render<MudDialogProvider>();
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var js = new PageJsRuntime();
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "Dialogs", context.Services.GetRequiredService<IDialogService>());
        SetMember(page, "_original", original);
        SetMember(page, "_model", original.Clone());
        SetMember(page, "_loaded", true);
        CallVoid(page, "TrackInput");
        js.Responses.Enqueue(true);
        var navigation = new LocationChangingContext { TargetLocation = "http://localhost/finop.aspx" };

        var operation = dialogs.InvokeAsync(() => Start(page, "BeforeNavigationAsync", navigation));
        var choice = confirmed ? "Перейти" : "Остаться";
        dialogs.WaitForAssertion(() => Assert.Contains("Несохранённые изменения", dialogs.Markup));
        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(button => button.TextContent.Trim() == choice).ClickAsync());
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(!confirmed, NavigationPrevented(navigation));
        Assert.Equal(confirmed, GetMember<bool>(page, "_allowConfirmedNavigation"));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpBeforeNavigation_DraftCleanupFailurePreventsConfirmedExit()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        var dialogs = context.Render<MudDialogProvider>();
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var js = new PageJsRuntime { FailNextClose = true };
        await using var drafts = new ClayDraftService(js);
        var registration = await drafts.RegisterRamHandleAsync("Transactions.FinOp", "42", "54", 1,
            "#finop-test", Guid.NewGuid());
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "Dialogs", context.Services.GetRequiredService<IDialogService>());
        SetMember(page, "_draft", registration);
        SetMember(page, "_original", original);
        SetMember(page, "_model", original.Clone());
        SetMember(page, "_loaded", true);
        CallVoid(page, "TrackInput");
        js.Responses.Enqueue(true);
        var navigation = new LocationChangingContext { TargetLocation = "http://localhost/finop.aspx" };

        var operation = dialogs.InvokeAsync(() => Start(page, "BeforeNavigationAsync", navigation));
        dialogs.WaitForAssertion(() => Assert.Contains("Несохранённые изменения", dialogs.Markup));
        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Перейти").ClickAsync());
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(NavigationPrevented(navigation));
        Assert.False(GetMember<bool>(page, "_allowConfirmedNavigation"));
        Assert.True(GetMember<bool>(page, "_draftCleanupPending"));
        Assert.NotNull(GetMember<ClayDraftRegistration?>(page, "_draft"));
        Assert.Single(js.Calls, x => x.Name == "clayDraftStore.closeRam");
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpBeforeNavigation_CancellingSecondDialogKeepsDeliveryRetry()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        var dialogs = context.Render<MudDialogProvider>();
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var parent = Guid.NewGuid().ToString("N");
        var js = new PageJsRuntime();
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "Dialogs", context.Services.GetRequiredService<IDialogService>());
        SetMember(page, "_original", original);
        SetMember(page, "_model", original.Clone());
        SetMember(page, "_loaded", true);
        SetMember(page, "_pendingParentRefresh", parent);
        CallVoid(page, "TrackInput");
        js.Responses.Enqueue(false);
        js.Responses.Enqueue(true);
        var navigation = new LocationChangingContext { TargetLocation = "http://localhost/finop.aspx" };

        var operation = dialogs.InvokeAsync(() => Start(page, "BeforeNavigationAsync", navigation));
        dialogs.WaitForAssertion(() => Assert.Contains("Перейти без передачи", dialogs.Markup));
        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Перейти без передачи").ClickAsync());
        dialogs.WaitForAssertion(() => Assert.Contains("Несохранённые изменения", dialogs.Markup));
        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Остаться").ClickAsync());
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(NavigationPrevented(navigation));
        Assert.False(GetMember<bool>(page, "_allowConfirmedNavigation"));
        Assert.Equal(parent, GetMember<string?>(page, "_pendingParentRefresh"));
        Assert.Single(js.Calls, x => x.Name == "transactionsEditor.refreshParent");
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpClose_PageCloseFailureKeepsDeliveryRetry()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        var dialogs = context.Render<MudDialogProvider>();
        var parent = Guid.NewGuid().ToString("N");
        var js = new PageJsRuntime { FailNextPageClose = true };
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "Dialogs", context.Services.GetRequiredService<IDialogService>());
        SetMember(page, "_pendingParentRefresh", parent);
        js.Responses.Enqueue(false);

        var operation = dialogs.InvokeAsync(() => Start(page, "Close"));
        dialogs.WaitForAssertion(() => Assert.Contains("Закрыть без передачи", dialogs.Markup));
        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Закрыть без передачи").ClickAsync());
        await operation.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(GetMember<bool>(page, "_done"));
        Assert.True(GetMember<bool>(page, "_pendingReturn"));
        Assert.Equal(parent, GetMember<string?>(page, "_pendingParentRefresh"));
        js.Responses.Enqueue(true);
        await Invoke(page, "Close");
        Assert.True(GetMember<bool>(page, "_done"));
        Assert.Null(GetMember<string?>(page, "_pendingParentRefresh"));
        Assert.Equal(2, js.Calls.Count(x => x.Name == "transactionsEditor.refreshParent"));
        await page.DisposeAsync();
    }

    [Fact]
    public void FinOpTechnicalStore_ExpectedInputUsesSameHashIdFallbackAsSelect()
    {
        var page = new FinOp();
        SetMember(page, "_model", new FinancialTransaction { StoreBeforeId = -1, StoreAfterId = 555 });
        SetMember(page, "_selectedText", new Dictionary<string, string>
        {
            ["StoreBefore"] = "", ["StoreAfter"] = ""
        });

        var expected = Call<Dictionary<string, string>>(page, "ExpectedInput");

        Assert.Equal("#-1", expected["StoreBefore"]);
        Assert.Equal("#555", expected["StoreAfter"]);
    }

    [Fact]
    public async Task FinOpInvalidEntry_CleanStateAllowsRefreshAndCloseWithoutDml()
    {
        var js = new PageJsRuntime();
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "_loaded", true);
        SetMember(page, "_error", "Параметр «id» должен содержать целый код.");

        var state = await (Task<ClayEditorState?>)Start(page, "ReadState");
        Assert.NotNull(state);
        Assert.False(state!.Modified);

        await Invoke(page, "Close");

        Assert.True(GetMember<bool>(page, "_done"));
        Assert.Single(js.Calls.Where(x => x.Name == "transactionsEditor.close"));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpClose_RamFailureKeepsHandleAndRetriesSameRevisionWithoutDml()
    {
        var js = new PageJsRuntime { FailNextClose = true };
        await using var drafts = new ClayDraftService(js);
        var registration = await drafts.RegisterRamHandleAsync("Transactions.FinOp", "new", "54", 1,
            "#finop-test", Guid.NewGuid());
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "_draft", registration);

        await Invoke(page, "Close");

        Assert.True(GetMember<bool>(page, "_draftCleanupPending"));
        Assert.False(GetMember<bool>(page, "_done"));
        Assert.Empty(js.Calls.Where(x => x.Name == "transactionsEditor.close"));
        var failed = js.Calls.Single(x => x.Name == "clayDraftStore.closeRam");

        await Invoke(page, "Close");

        var retries = js.Calls.Where(x => x.Name == "clayDraftStore.closeRam").ToArray();
        Assert.Equal(2, retries.Length);
        Assert.Equal(failed.Arguments, retries[1].Arguments);
        Assert.Equal(7L, retries[1].Arguments[1]);
        Assert.Single(js.Calls.Where(x => x.Name == "transactionsEditor.close"));
        Assert.True(GetMember<bool>(page, "_done"));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpLoad_LateCardAfterDisposeIsNotPublished()
    {
        DapperColumnMapper.Initialize();
        var documents = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(), Script.Rows()])));
        var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        var resources = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()])));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", new Employee { Id = 54 });
        var directory = new DeferredDirectory();
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/finop.aspx?id=42");
        var page = new FinOp();
        SetMember(page, "Session", session);
        SetMember(page, "Directory", directory);
        SetMember(page, "Documents", documents);
        SetMember(page, "Users", users);
        SetMember(page, "People", people);
        SetMember(page, "Resources", resources);
        SetMember(page, "Auth", new TestAuthenticationStateProvider());
        SetMember(page, "Nav", navigation);
        SetMember(page, "JS", new PageJsRuntime());

        var loading = Invoke(page, "OnAfterRenderAsync", true);
        await directory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await page.DisposeAsync();
        directory.Release.SetResult(new FinancialTransaction { Id = 42, GroupId = 2, TypeId = 12 });
        await loading.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Null(GetMember<FinancialTransaction?>(page, "_original"));
        Assert.Null(GetMember<FinancialTransaction?>(page, "_model"));
        Assert.False(GetMember<bool>(page, "_loaded"));
        documents.Dispose();
        users.Dispose();
        people.Dispose();
        resources.Dispose();
    }

    [Fact]
    public async Task FinOpDraft_ReconnectWithSameInstanceRestoresOwnSnapshot()
    {
        DapperColumnMapper.Initialize();
        using var documents = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Id", 12), ("Name", "Реализация"), ("GroupId", 2))), Script.Rows(), Script.Rows(), Script.Rows()
        ])));
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        using var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        using var resources = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()])));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", new Employee { Id = 54 });
        var original = new FinancialTransaction { Date = DateTime.Today, CurrencyId = (int)Валюты.Рубль, Description = "" };
        var model = original.Clone();
        model.TypeId = 12;
        model.GroupId = 2;
        model.Description = "Восстановленный ввод";
        var json = JsonSerializer.Serialize(new
        {
            EntryId = 0, Original = original, Model = model,
            SelectedText = new Dictionary<string, string>(), Operations = Array.Empty<FinancialTransaction>(),
            OperationsStale = false, CorrectionOriginals = Array.Empty<FinancialTransaction>(),
            SourceStamps = new Dictionary<int, DateTime>(), PrimaryIndex = 0
        });
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayErrorService());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton(documents);
        context.Services.AddKeyedSingleton("DS_user", users);
        context.Services.AddKeyedSingleton("DS_person", people);
        context.Services.AddKeyedSingleton("DS_resource", resources);
        context.Services.AddSingleton(session);
        context.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        context.Services.AddSingleton<TransactionDirectory>(new DeferredDirectory
        {
            Access = new TransactionAccess { CanBrowse = true, CanCreate = true, WriteRealization = true }
        });
        context.Services.AddSingleton(new ClayFormWindowService(context.JSInterop.JSRuntime));
        context.Services.AddSingleton(new ClayDraftService(context.JSInterop.JSRuntime));
        context.Services.AddSingleton(new ClaySelectAdvancedSearchService(context.JSInterop.JSRuntime));
        context.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam", _ => true)
            .SetResult(new ClayDraftRestore("reg-reconnect", true, 3, null,
                new Dictionary<string, string> { ["main"] = json }));
        context.JSInterop.Setup<ClayDraftRawApplyResult>("clayDraftStore.applyRaw", _ => true)
            .SetResult(new ClayDraftRawApplyResult([], []));
        context.JSInterop.Setup<ClayDraftRestoreReadiness>("clayDraftStore.getRestoreReadiness", _ => true)
            .SetResult(new ClayDraftRestoreReadiness(true, [], []));
        var page = context.Render<FinOp>();
        page.WaitForAssertion(() => Assert.Equal("Восстановленный ввод",
            GetMember<FinancialTransaction>(page.Instance, "_model").Description));
        var instance = GetMember<Guid>(page.Instance, "_draftInstance");
        var first = GetMember<ClayDraftRegistration>(page.Instance, "_draft");

        await page.InvokeAsync(async () =>
        {
            await first.DisposeAsync();
            SetMember(page.Instance, "_draft", null);
            SetMember(page.Instance, "_draftStarted", false);
            await Invoke(page.Instance, "InitializeDraft");
        });

        Assert.Equal("Восстановленный ввод", GetMember<FinancialTransaction>(page.Instance, "_model").Description);
        var registrations = context.JSInterop.Invocations["clayDraftStore.registerRam"].ToArray();
        Assert.Equal(2, registrations.Length);
        Assert.All(registrations, call => Assert.Equal(instance.ToString("D"), call.Arguments[5]));
        Assert.All(registrations, call => Assert.Equal("54", call.Arguments[2]));
        Assert.All(registrations, call => Assert.Equal("new", call.Arguments[1]));
        Assert.False(GetMember<bool>(page.Instance, "_draftConflict"));
    }

    [Fact]
    public async Task Extraction_AddRemoveTwoCompaniesAndProjectsAndBuildReport()
    {
        DapperColumnMapper.Initialize();
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_ТекущийСотрудникПоPrincipal
                ? Script.Rows(Script.Row(("КодСотрудника", 54)))
                : Script.Rows(Script.Row(("Value", 71)))
        });
        using var persons = Manager(new ScriptedConnection(new Queue<ScriptEntry>(), false)
        {
            Respond = command => command.CommandText == SQLQueries.SELECT_ТипыВыписки
                ? Script.Rows(Script.Row(("Id", 5), ("Name", "Выписка")))
                : Script.Rows(Script.Row(("Id", 12), ("Name", "Компания 12")),
                    Script.Row(("Id", 13), ("Name", "Компания 13")))
        });
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", new Employee { Id = 54 });
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayErrorService());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["rpt_PaysExtraction"] = "https://reports.invalid/extraction" }).Build());
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddKeyedSingleton("DS_user", users);
        context.Services.AddKeyedSingleton("DS_person", persons);
        context.Services.AddSingleton(session);
        context.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        context.Services.AddSingleton(new ClayFormWindowService(context.JSInterop.JSRuntime));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/extraction.aspx");
        context.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(navigation);
        var page = context.Render<Extraction>();
        page.WaitForAssertion(() => Assert.True(GetMember<bool>(page.Instance, "_loaded")));

        foreach (var id in new[] { 12, 13, 12 })
        {
            var select = page.FindComponent<ClaySelect<ExtractionCompanyInfo, int?>>();
            await page.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(id));
            await page.InvokeAsync(() => page.FindAll("button").Single(x => x.TextContent.Trim() == "Добавить компанию").ClickAsync());
        }
        foreach (var id in new[] { 15, 16, 15 })
        {
            var select = page.FindComponent<ClaySelect<BusinessProject, int?>>();
            await page.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(id));
            await page.InvokeAsync(() => select.Instance.SelectedItemChanged.InvokeAsync(new BusinessProject { Id = id, Name = $"Проект {id}" }));
            await page.InvokeAsync(() => page.FindAll("button").Single(x => x.TextContent.Trim() == "Добавить проект").ClickAsync());
        }

        Assert.Equal(2, page.FindAll("div[aria-label='Выбранные компании'] > span").Count);
        Assert.Equal(2, page.FindAll("div[aria-label='Выбранные проекты'] > span").Count);
        await page.InvokeAsync(() => page.FindAll("div[aria-label='Выбранные компании'] button").First().ClickAsync());
        await page.InvokeAsync(() => page.FindAll("div[aria-label='Выбранные проекты'] button").First().ClickAsync());
        Assert.Contains("Компания 13", page.Markup);
        Assert.Contains("Проект 16", page.Markup);
        Assert.True(Call<bool>(page.Instance, "get_CanRun"));
        var reportButton = page.FindAll("button").Single(x => x.TextContent.Trim() == "Выписка");
        Assert.False(reportButton.HasAttribute("disabled"));
        await page.InvokeAsync(() => reportButton.ClickAsync());
        var reportIssue = GetMember<string?>(page.Instance, "_error");
        Assert.True(reportIssue is null, reportIssue);

        Assert.True(Call<bool>(page.Instance, "get_CanRun"), GetMember<string?>(page.Instance, "_error") ?? "CanRun=false");
        var open = Assert.Single(context.JSInterop.Invocations["clayFormWindow.open"]);
        var url = Assert.IsType<string>(open.Arguments[0]);
        Assert.Contains("Persons=13", url);
        Assert.Contains("BProjects=16", url);
        Assert.Contains("Detail=2", url);
        Assert.Contains("BreakByCompany=1", url);
        Assert.Equal(13, Assert.Single(GetMember<List<int>>(page.Instance, "_companiesSelected")));
        Assert.Equal(16, Assert.Single(GetMember<List<int>>(page.Instance, "_projectsSelected")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Extraction_MenuModeAndReportRightsAreIndependentAndSqlFailureIsVisible(bool hideMenu)
    {
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))), Script.Rows()
        ]), false));
        using var persons = Manager(new ScriptedConnection(new Queue<ScriptEntry>(), false));
        var employee = new Employee { Id = 54 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)Роли.Аудитор_реализации, PersonId = 0 }]);
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", employee);
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayErrorService());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddKeyedSingleton("DS_user", users);
        context.Services.AddKeyedSingleton("DS_person", persons);
        context.Services.AddSingleton(session);
        context.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        context.Services.AddSingleton(new ClayFormWindowService(context.JSInterop.JSRuntime));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/extraction.aspx" + (hideMenu ? "?toolBar=0" : ""));
        context.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(navigation);
        var dialogHost = context.Render<MudDialogProvider>();
        var page = context.Render<Extraction>();
        page.WaitForAssertion(() => Assert.Contains("У вас нет прав для формирования выписки.", page.Markup));

        Assert.Equal(!hideMenu, page.FindAll("button").Any(x => x.TextContent.Trim() == "Поиск"));
        Assert.Equal(!hideMenu, page.FindAll("button").Any(x => x.TextContent.Trim() == "Создать"));
        Assert.All(page.FindAll("button").Where(x => x.TextContent.Trim() is "Выписка" or "Порядок в выписке"),
            button => Assert.True(button.HasAttribute("disabled")));
        Assert.Empty(context.JSInterop.Invocations["clayFormWindow.open"]);

        await page.InvokeAsync(() => Invoke(page.Instance, "RunExternal",
            (Func<Task>)(() =>
            {
                var error = SqlExceptionFactory.Create(53, "fixture");
                context.Services.GetRequiredService<ClayErrorService>().HandleSqlError(error, "Server=synthetic", "SELECT 1", []);
                return Task.FromException(error);
            })));

        Assert.True(context.Services.GetRequiredService<ClayErrorService>().HasError);
        Assert.DoesNotContain("Не удалось повторно проверить права выписки.", page.Markup);
        Assert.Empty(context.JSInterop.Invocations["clayFormWindow.open"]);

        GetMember<List<int>>(page.Instance, "_companiesSelected").Add(10);
        Task<bool>? navigating = null;
        await page.InvokeAsync(() => { navigating = navigation.CanNavigateAsync("http://localhost/search.aspx"); });
        dialogHost.WaitForAssertion(() => Assert.Contains("Остаться", dialogHost.Markup));
        await dialogHost.InvokeAsync(() => dialogHost.FindAll("button").Single(x => x.TextContent.Trim() == "Остаться").ClickAsync());
        Assert.False(await navigating!.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(10, Assert.Single(GetMember<List<int>>(page.Instance, "_companiesSelected")));

        await page.InvokeAsync(() => { navigating = navigation.CanNavigateAsync("http://localhost/search.aspx"); });
        dialogHost.WaitForAssertion(() => Assert.Contains("Перейти", dialogHost.Markup));
        await dialogHost.InvokeAsync(() => dialogHost.FindAll("button").Single(x => x.TextContent.Trim() == "Перейти").ClickAsync());
        Assert.True(await navigating!.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(10, Assert.Single(GetMember<List<int>>(page.Instance, "_companiesSelected")));
    }

    [Fact]
    public void FinancialNavigation_UsesFinancialRolesInsteadOfReportRights()
    {
        var employee = new Employee { Id = 54 };
        Assert.False(TransactionAccess.HasFinancialRole(employee));
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)Роли.Аудитор_реализации, PersonId = 0 }]);
        Assert.True(TransactionAccess.HasFinancialRole(employee));
    }

    [Theory]
    [InlineData(1, TransactionFilterField.TypeId, 1)]
    [InlineData(-2, TransactionFilterField.GroupId, 2)]
    public void SearchDomainFilter_FixedTypeStaysOutsideEditableOr(int type, TransactionFilterField field, int expected)
    {
        var page = new Search();
        SetMember(page, "_entry", new TransactionSearchEntry { TransactionType = type, TypeActive = true, TypeFixed = true });
        var root = new ClayFilterGroupNode
        {
            Logic = LogicalOperator.Or,
            Nodes =
            [
                new ColumnFilter { Column = "Amount", Operator = ColumnFilterOperator.Equals, Value = 1m },
                new ColumnFilter { Column = "Amount", Operator = ColumnFilterOperator.Equals, Value = 2m }
            ]
        };

        var result = Call<TransactionFilterNode>(page, "DomainFilter", root);

        var and = Assert.IsType<TransactionFilterNode.Group>(result);
        Assert.Equal(TransactionFilterLogic.And, and.Logic);
        var fixedLeaf = Assert.IsType<TransactionFilterNode.Leaf>(and.Nodes[0]);
        Assert.Equal(field, fixedLeaf.Condition.Field);
        Assert.Equal(expected, fixedLeaf.Condition.Value);
        var user = Assert.IsType<TransactionFilterNode.Group>(and.Nodes[1]);
        Assert.Equal(TransactionFilterLogic.Or, user.Logic);
        Assert.DoesNotContain(root.Nodes, x => x is ColumnFilter { Column: "TypeId" or "GroupId" });
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    public async Task SearchPreferences_UsesRegisteredLegacyKeysAndDoesNotWriteFixedType(bool fixedType, int expectedWrites)
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>(), false)
        {
            Respond = command => command.CommandText == SQLQueries.INSERT_PersonPreference
                ? Script.NonQuery()
                : Script.Rows(Script.Row(("КодСотрудника", 54)))
        };
        using var users = Manager(connection);
        var page = new Search();
        SetMember(page, "Users", users);
        SetMember(page, "Auth", new TestAuthenticationStateProvider());
        SetMember(page, "CurrentUser", new Employee { Id = 54 });
        SetMember(page, "_entry", new TransactionSearchEntry
        {
            Clid = 22, TransactionType = 1, TypeActive = fixedType, TypeFixed = fixedType
        });
        var query = GetMember<ClayDataQuery>(page, "_query");
        query.SearchText = " restored ";
        query.PageSize = 20;
        query.SortColumns = [new("Id", true)];
        query.GroupColumns = ["TypeId"];
        query.CompositeFilter = new()
        {
            Nodes = [new ColumnFilter { Column = "Amount", Operator = ColumnFilterOperator.Equals, Value = 1.25m }]
        };

        await Invoke(page, "SavePreferencesAsync", CancellationToken.None);

        var writes = connection.ParameterLog.Where(x => x.ContainsKey("Name")).ToArray();
        Assert.Equal(expectedWrites, writes.Length);
        var names = writes.Select(x => Convert.ToString(x["Name"])).ToArray();
        Assert.Contains("TransactionColumns", names);
        Assert.Contains("TransactionPageSize", names);
        Assert.Equal(fixedType, !names.Contains("TransactionType"));
        Assert.Equal(expectedWrites, names.Distinct().Count());
        Assert.DoesNotContain("TransactionFilter", names);
        Assert.DoesNotContain("TxParameters", names);
        Assert.DoesNotContain("TransactionSort", names);
        Assert.DoesNotContain("TransactionGroups", names);
        Assert.DoesNotContain("TxSearchText", names);
    }

    [Fact]
    public void SearchRecreate_PreservesFilterSortGroupsPageAndSize()
    {
        var page = new Search();
        var query = GetMember<ClayDataQuery>(page, "_query");
        query.SearchText = "state";
        query.CompositeFilter = new()
        {
            Nodes = [new ColumnFilter { Column = "Amount", Operator = ColumnFilterOperator.GreaterThan, Value = 100m }]
        };
        query.SortColumns = [new("Amount", true)];
        query.GroupColumns = ["TypeId"];
        query.ExpandedGroups = ["root"];
        query.PageNumber = 3;
        query.PageSize = 50;
        query.TotalCount = 120;

        CallVoid(page, "RecreateGrid");

        var initial = GetMember<ClayDataQuery>(page, "_initialQuery");
        Assert.Equal("state", initial.SearchText);
        Assert.Equal(3, initial.PageNumber);
        Assert.Equal(50, initial.PageSize);
        Assert.Equal(120, initial.TotalCount);
        Assert.Equal(["TypeId"], initial.GroupColumns);
        Assert.Equal(["root"], initial.ExpandedGroups);
        Assert.Equal("Amount", Assert.Single(initial.SortColumns).Column);
        var filter = Assert.IsType<ClayFilterGroupNode>(initial.CompositeFilter);
        Assert.Equal(100m, Assert.IsType<ColumnFilter>(Assert.Single(filter.Nodes)).Value);
        Assert.Equal(50, GetMember<ClayGridOptions>(page, "_gridOptions").PageSize);
        Assert.Equal("state", GetMember<ClayGridOptions>(page, "_gridOptions").InitialSearchText);
        Assert.Equal(1, GetMember<int>(page, "_gridKey"));
    }

    [Fact]
    public void FinOpApplyType_ReadOnlyRecordKeepsItsCurrentType()
    {
        var page = new FinOp();
        SetMember(page, "_types", new[]
        {
            new TransactionTypeInfo { Id = 1, GroupId = 1, Name = "Оплата" },
            new TransactionTypeInfo { Id = 12, GroupId = 2, Name = "Реализация" }
        });
        SetMember(page, "_access", new TransactionAccess { CanBrowse = true });
        SetMember(page, "_model", new FinancialTransaction { TypeId = 12, GroupId = 2 });

        CallVoid(page, "ApplyType", 12, false);

        Assert.Contains(GetMember<TransactionTypeInfo[]>(page, "_concreteTypes"), x => x.Id == 12 && x.Name == "Реализация");
        Assert.DoesNotContain(GetMember<TransactionTypeInfo[]>(page, "_concreteTypes"), x => x.Id < 0);
    }

    [Fact]
    public void SearchGroupDisplay_DoesNotMixCurrenciesAtParent()
    {
        var parent = new GridGroupNode { Aggregate = new GridGroupAgg { FullKey = "12", Depth = 0 } };
        var raw = new Dictionary<string, TransactionGroupAggregate>();
        foreach (var currency in new[] { 840, 978 })
        {
            var key = $"12\u001F{currency}";
            parent.Children.Add(new GridGroupNode
            {
                Aggregate = new GridGroupAgg { FullKey = key, Depth = 1, RawKeys = [12, currency] }
            });
            raw[key] = new TransactionGroupAggregate
            {
                Keys = [12, currency], Count = 1, Amount = 100, AmountRub = 200
            };
        }

        CallStaticVoid(typeof(Search), "ApplyDisplay", parent, raw);

        var display = parent.Aggregate.DisplayValue;
        Assert.Contains("[840]", display);
        Assert.Contains("[978]", display);
        Assert.DoesNotContain("200", display.Split("RUB")[0]);
        Assert.Contains("RUB 400", display);
    }

    [Fact]
    public async Task SearchOpen_PassesOwnRefreshRegistrationToChild()
    {
        var js = new PageJsRuntime();
        var navigation = new FakeNavigationManager();
        var page = new Search();
        SetMember(page, "JS", js);
        SetMember(page, "Nav", navigation);
        SetMember(page, "Windows", new ClayFormWindowService(js));

        await Invoke(page, "Open", 42);

        var registration = Assert.Single(js.Calls.Where(x => x.Name == "clayFormWindow.registerRefresh"));
        var id = Assert.IsType<string>(registration.Arguments[0]);
        var open = Assert.Single(js.Calls.Where(x => x.Name == "clayFormWindow.open"));
        Assert.Contains("id=42", Assert.IsType<string>(open.Arguments[0]));
        Assert.Equal(id, open.Arguments[3]);
        await page.DisposeAsync();
        Assert.Contains(js.Calls, x => x.Name == "clayFormWindow.unregisterRefresh" && Equals(x.Arguments[0], id));
    }

    [Theory]
    [InlineData(2, 4232, 183, 4232)]
    [InlineData(1, 0, 183, 0)]
    public void FinOpStoreScope_UsesResourceAndItsCurrentValueIncludingZero(int group, int resource,
        int currency, int expected)
    {
        var page = new FinOp();
        SetMember(page, "_model", new FinancialTransaction
        {
            GroupId = group, ResourceId = resource, CurrencyId = currency
        });

        var scope = Call<TransactionStoreScope>(page, "StoreScope", true);

        Assert.Equal(expected, scope.ResourceId);
    }

    [Fact]
    public async Task FinOpDelivery_NullParentAckKeepsPendingUntilExplicitTrue()
    {
        var parent = Guid.NewGuid().ToString("N");
        var js = new PageJsRuntime();
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "_entry", new FinOpEntry { Id = 42, ParentRefresh = parent });
        SetMember(page, "_pendingParentRefresh", parent);

        js.Responses.Enqueue(null);
        await Invoke(page, "DeliverPendingResultAsync");
        Assert.Equal(parent, GetMember<string?>(page, "_pendingParentRefresh"));

        js.Responses.Enqueue(true);
        await Invoke(page, "RetryDelivery");
        Assert.Null(GetMember<string?>(page, "_pendingParentRefresh"));
        Assert.Equal(2, js.Calls.Count(x => x.Name == "transactionsEditor.refreshParent"));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpDelivery_RetriesOnlyResultAndParentRefreshWithoutDml()
    {
        var parent = Guid.NewGuid().ToString("N");
        var js = new PageJsRuntime();
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/finop.aspx?callbackkey=callback&control=target");
        var page = new FinOp();
        SetMember(page, "JS", js);
        SetMember(page, "Nav", navigation);
        SetMember(page, "Config", new ConfigurationBuilder().Build());
        SetMember(page, "_entry", new FinOpEntry
        {
            Id = 42, CallbackKey = "callback", Control = "target", ParentRefresh = parent
        });

        js.Responses.Enqueue(false);
        await Invoke(page, "DeliverConfirmedResultAsync", 42);
        Assert.Equal(42, GetMember<int?>(page, "_pendingResultId"));
        Assert.Equal(parent, GetMember<string?>(page, "_pendingParentRefresh"));
        Assert.Empty(js.Calls.Where(x => x.Name == "transactionsEditor.refreshParent"));

        js.Responses.Enqueue(true);
        js.Responses.Enqueue(false);
        await Invoke(page, "RetryDelivery");
        Assert.Null(GetMember<int?>(page, "_pendingResultId"));
        Assert.Equal(parent, GetMember<string?>(page, "_pendingParentRefresh"));
        Assert.Single(js.Calls.Where(x => x.Name == "transactionsEditor.refreshParent"));

        js.Responses.Enqueue(true);
        await Invoke(page, "RetryDelivery");
        Assert.Null(GetMember<int?>(page, "_pendingResultId"));
        Assert.Null(GetMember<string?>(page, "_pendingParentRefresh"));
        Assert.Equal(2, js.Calls.Count(x => x.Name == "transactionsEditor.refreshParent"));
        Assert.Equal(2, js.Calls.Count(x => x.Name == "clayDialogResult.finish"));
        Assert.Null(GetMember<string?>(page, "_error"));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpWrite_LateInputAndRepeatAfterCommitKeepOneDmlAndOwnedBusyState()
    {
        DapperColumnMapper.Initialize();
        var stamp = new DateTime(2028, 3, 1, 10, 20, 30, DateTimeKind.Utc);
        var original = ValidWriteRow(stamp);
        original.Id = 42;
        var model = original.Clone();
        model.Description = "Сохраняемый ввод";
        var stored = model.Clone();
        stored.ChangedBy = 54;
        stored.ChangedAt = stamp.AddSeconds(1);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var afterCommit = new ScriptEntry
        {
            Rows = [WriteRow(stored)], Started = started, Release = release, IgnoreCancellation = true
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Grant(), WriteType(), Grant(), WriteType(), Script.Rows(), Script.Rows(WriteRow(original)),
            Script.Scalar(1), Script.Rows(WriteRow(stored)), afterCommit
        ])) { AllowTransactions = true };
        using var documents = Manager(connection);
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0))),
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0)))
        ]), false));
        using var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>(), false));
        var parent = Guid.NewGuid().ToString("N");
        var js = new PageJsRuntime();
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/finop.aspx?id=42&callbackkey=callback&control=target");
        var page = new FinOp();
        SetMember(page, "Documents", documents);
        SetMember(page, "Users", users);
        SetMember(page, "People", people);
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", ActorWithRealization());
        SetMember(page, "Session", session);
        SetMember(page, "Auth", new TestAuthenticationStateProvider());
        SetMember(page, "JS", js);
        SetMember(page, "Nav", navigation);
        SetMember(page, "Config", new ConfigurationBuilder().Build());
        SetMember(page, "_entry", new FinOpEntry
        {
            Id = 42, CallbackKey = "callback", Control = "target", ParentRefresh = parent
        });
        SetMember(page, "_original", original);
        SetMember(page, "_model", model);
        SetMember(page, "_access", new TransactionAccess
        {
            CanBrowse = true, CanEdit = true, CanUseProjects = true, WriteRealization = true
        });
        SetMember(page, "_loaded", true);
        SetMember(page, "_duplicateConsent", (102, 0L));
        var warnings = TransactionWriteCoordinator.Warnings(model);

        var writing = Start(page, "Write", false, warnings);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, connection.CommittedTransactions);
        CallVoid(page, "TrackInput");
        await Invoke(page, "Write", false, warnings);
        Assert.Single(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции", StringComparison.Ordinal));
        release.SetResult();
        await writing.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(GetMember<bool>(page, "_rawPending"));
        Assert.False(GetMember<bool>(page, "_busy"));
        Assert.Equal(1, GetMember<long>(page, "_inputRevision"));
        Assert.Equal("Сохраняемый ввод", GetMember<FinancialTransaction>(page, "_model").Description);
        Assert.Equal(stamp.AddSeconds(1), GetMember<FinancialTransaction>(page, "_original").ChangedAt);
        Assert.Contains("Более поздний ввод", GetMember<string>(page, "_error"));
        Assert.Single(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции", StringComparison.Ordinal));
        Assert.Equal("callback", GetMember<FinOpEntry>(page, "_entry").CallbackKey);
        Assert.Equal(parent, GetMember<FinOpEntry>(page, "_entry").ParentRefresh);
        Assert.Empty(js.Calls.Where(call => call.Name == "clayDialogResult.finish"));
        Assert.Empty(js.Calls.Where(call => call.Name == "transactionsEditor.refreshParent"));
        await Invoke(page, "RetryDelivery");
        Assert.Single(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции", StringComparison.Ordinal));
        await page.DisposeAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinOpWrite_DeliversConfirmedResultAndParentRefreshWithoutRepeatDml(bool readFailed)
    {
        DapperColumnMapper.Initialize();
        var stamp = new DateTime(2028, 3, 1, 10, 20, 30, DateTimeKind.Utc);
        var original = ValidWriteRow(stamp);
        original.Id = 42;
        var model = original.Clone();
        model.Description = "Подтверждённый ввод";
        var stored = model.Clone();
        stored.ChangedBy = 54;
        stored.ChangedAt = stamp.AddSeconds(1);
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Grant(), WriteType(), Grant(), WriteType(), Script.Rows(), Script.Rows(WriteRow(original)),
            Script.Scalar(1), Script.Rows(WriteRow(stored)), readFailed ? Script.Rows() : Script.Rows(WriteRow(stored))
        ])) { AllowTransactions = true };
        using var documents = Manager(connection);
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0))),
            Script.Rows(Script.Row(("КодСотрудника", 54))),
            Script.Rows(Script.Row(("RoleId", (int)Роли.Финансист_реализации), ("PersonId", 0)))
        ]), false));
        using var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>(), false));
        var parent = Guid.NewGuid().ToString("N");
        var js = new PageJsRuntime();
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/finop.aspx?id=42&callbackkey=callback&control=target");
        var page = new FinOp();
        SetMember(page, "Documents", documents);
        SetMember(page, "Users", users);
        SetMember(page, "People", people);
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", ActorWithRealization());
        SetMember(page, "Session", session);
        SetMember(page, "Auth", new TestAuthenticationStateProvider());
        SetMember(page, "JS", js);
        SetMember(page, "Nav", navigation);
        SetMember(page, "Config", new ConfigurationBuilder().Build());
        SetMember(page, "_entry", new FinOpEntry
        {
            Id = 42, CallbackKey = "callback", Control = "target", ParentRefresh = parent
        });
        SetMember(page, "_original", original);
        SetMember(page, "_model", model);
        SetMember(page, "_access", new TransactionAccess
        {
            CanBrowse = true, CanEdit = true, CanUseProjects = true, WriteRealization = true
        });
        SetMember(page, "_loaded", true);
        SetMember(page, "_duplicateConsent", (102, 0L));

        await Invoke(page, "Write", false, TransactionWriteCoordinator.Warnings(model));

        Assert.Single(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции", StringComparison.Ordinal));
        Assert.Single(js.Calls, call => call.Name == "clayDialogResult.finish");
        var refresh = Assert.Single(js.Calls.Where(call => call.Name == "transactionsEditor.refreshParent"));
        Assert.Equal(parent, refresh.Arguments[0]);
        Assert.Null(GetMember<int?>(page, "_pendingResultId"));
        Assert.Null(GetMember<string?>(page, "_pendingParentRefresh"));
        Assert.Equal("callback", GetMember<FinOpEntry>(page, "_entry").CallbackKey);
        Assert.Equal(readFailed, GetMember<bool>(page, "_unknown"));
        if (readFailed)
            Assert.Contains("перечитывание не удалось", GetMember<string>(page, "_error"));
        else
            Assert.Equal(stamp.AddSeconds(1), GetMember<FinancialTransaction>(page, "_original").ChangedAt);
        await Invoke(page, "RetryDelivery");
        Assert.Single(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции", StringComparison.Ordinal));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpPersonSearch_TwoWindowsApplyOnlyOwnSideWithoutRepeatFill()
    {
        DapperColumnMapper.Initialize();
        var documentConnection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Id", 12), ("Name", "Реализация"), ("GroupId", 2))), Script.Rows(), Script.Rows(), Script.Rows()
        ]));
        using var documents = Manager(documentConnection);
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        using var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(), Script.Rows(), Script.Rows(), Script.Rows()])));
        using var resources = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()])));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", new Employee { Id = 54 });
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayErrorService());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["URI_person_search"] = "http://localhost:5024/Search" }).Build());
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton(documents);
        context.Services.AddKeyedSingleton("DS_user", users);
        context.Services.AddKeyedSingleton("DS_person", people);
        context.Services.AddKeyedSingleton("DS_resource", resources);
        context.Services.AddSingleton(session);
        context.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        context.Services.AddSingleton<TransactionDirectory>(new DeferredDirectory
        {
            Access = new TransactionAccess { CanBrowse = true, CanCreate = true, WriteRealization = true }
        });
        context.Services.AddSingleton(new ClayFormWindowService(context.JSInterop.JSRuntime));
        var advanced = new ClaySelectAdvancedSearchService(context.JSInterop.JSRuntime);
        context.Services.AddSingleton(advanced);
        context.Services.AddSingleton(new ClayDraftService(context.JSInterop.JSRuntime));
        context.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam", _ => true)
            .SetResult(new ClayDraftRestore("reg-person-search", false, 0, null, null));
        context.JSInterop.Setup<ClayDraftRawApplyResult>("clayDraftStore.applyRaw", _ => true)
            .SetResult(new ClayDraftRawApplyResult([], []));
        context.JSInterop.Setup<ClayDraftRestoreReadiness>("clayDraftStore.getRestoreReadiness", _ => true)
            .SetResult(new ClayDraftRestoreReadiness(true, [], []));
        var page = context.Render<FinOp>();
        page.WaitForAssertion(() => Assert.True(GetMember<bool>(page.Instance, "_loaded")));
        var beforeSource = GetMember<object>(page.Instance, "_personBeforeSource");
        var afterSource = GetMember<object>(page.Instance, "_personAfterSource");
        var before = page.FindComponents<ClaySelect<PersonLookup, int?>>()
            .Single(x => ReferenceEquals(x.Instance.DataSource, beforeSource));
        var after = page.FindComponents<ClaySelect<PersonLookup, int?>>()
            .Single(x => ReferenceEquals(x.Instance.DataSource, afterSource));

        Task? first = null;
        await page.InvokeAsync(() => { first = Start(before.Instance, "OpenAdvancedSearchAsync"); });
        page.WaitForAssertion(() => Assert.Single(context.JSInterop.Invocations["claySelectAdvancedSearch.open"]));
        Task? second = null;
        await page.InvokeAsync(() => { second = Start(after.Instance, "OpenAdvancedSearchAsync"); });
        page.WaitForAssertion(() => Assert.Equal(2, context.JSInterop.Invocations["claySelectAdvancedSearch.open"].Count));
        var calls = context.JSInterop.Invocations["claySelectAdvancedSearch.open"].ToArray();
        var firstId = (string)calls[0].Arguments[1]!;
        var secondId = (string)calls[1].Arguments[1]!;
        Assert.NotEqual(firstId, secondId);
        Assert.All(calls, call =>
        {
            var url = Assert.IsType<string>(call.Arguments[0]);
            Assert.Contains("clid=28", url);
            Assert.Contains("_PersonWhereSearch=1", url);
            Assert.Contains("returnFormat=items", url);
        });

        using var invalid = JsonDocument.Parse("[{\"value\":0,\"label\":\"Недопустимо\"}]");
        Assert.Equal(nameof(ClaySelectReturnDecision.Rejected),
            await advanced.ApplyAsync(firstId, 1, invalid.RootElement));
        Assert.Null(GetMember<FinancialTransaction>(page.Instance, "_model").PersonBeforeId);
        using var left = JsonDocument.Parse("[{\"value\":101,\"label\":\"Лицо ДО\"}]");
        Assert.Equal(nameof(ClaySelectReturnDecision.Accepted), await advanced.ApplyAsync(firstId, 2, left.RootElement));
        await first!.WaitAsync(TimeSpan.FromSeconds(5));
        using var right = JsonDocument.Parse("[{\"value\":202,\"label\":\"Лицо ПОСЛЕ\"}]");
        var rightDecision = await advanced.ApplyAsync(secondId, 1, right.RootElement);
        Assert.True(rightDecision == nameof(ClaySelectReturnDecision.Accepted), $"decision={rightDecision}; before={GetMember<FinancialTransaction>(page.Instance, "_model").PersonBeforeId}; after={GetMember<FinancialTransaction>(page.Instance, "_model").PersonAfterId}; error={GetMember<string?>(page.Instance, "_error")}");
        await second!.WaitAsync(TimeSpan.FromSeconds(5));

        var model = GetMember<FinancialTransaction>(page.Instance, "_model");
        Assert.Equal(101, model.PersonBeforeId);
        Assert.Equal(202, model.PersonAfterId);
        Assert.Equal(4, documentConnection.CommandLog.Count);
    }

    [Fact]
    public async Task PaymentTypeContext_UsesDocumentPersonsInsteadOfByParties()
    {
        DapperColumnMapper.Initialize();
        var script = new Queue<ScriptEntry>();
        AddSourceRead(script, new DateTime(2028, 4, 1));
        script.Enqueue(Script.Rows(Script.Row(("Value", 2313))));
        using var documents = Manager(new ScriptedConnection(script, false) { AllowTransactions = true });
        using var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Id", 30), ("Bank", false)), Script.Row(("Id", 40), ("Bank", true)))
        ]), false));

        var context = await TransactionFill.PaymentTypeContextAsync(documents, people, 2066);

        Assert.Equal(30, context.PersonBeforeId);
        Assert.Equal(40, context.PersonAfterId);
        Assert.False(context.BankBefore);
        Assert.True(context.BankAfter);
        Assert.Equal(2313, context.ContractTypeId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinOpPaymentEntry_ChooseLoanAppliesTypeWithoutFinancialDml(bool duplicate)
    {
        DapperColumnMapper.Initialize();
        var stamp = new DateTime(2028, 4, 1);
        var documentConnection = new ScriptedConnection(PaymentScript(stamp, duplicate, true), false) { AllowTransactions = true };
        using var documents = Manager(documentConnection);
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        using var people = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Id", 30), ("Bank", false)), Script.Row(("Id", 40), ("Bank", false))),
            Script.Rows(), Script.Rows(), Script.Rows(), Script.Rows(), Script.Rows(),
            Script.Rows(), Script.Rows(), Script.Rows(), Script.Rows(), Script.Rows()
        ])));
        using var resources = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows(), Script.Rows()])));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", new Employee { Id = 54 });
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayErrorService());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton(documents);
        context.Services.AddKeyedSingleton("DS_user", users);
        context.Services.AddKeyedSingleton("DS_person", people);
        context.Services.AddKeyedSingleton("DS_resource", resources);
        context.Services.AddSingleton(session);
        context.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        context.Services.AddSingleton<TransactionDirectory>(new DeferredDirectory
        {
            Access = new TransactionAccess { CanBrowse = true, CanCreate = true, WritePayments = true }
        });
        context.Services.AddSingleton(new ClayFormWindowService(context.JSInterop.JSRuntime));
        context.Services.AddSingleton(new ClaySelectAdvancedSearchService(context.JSInterop.JSRuntime));
        context.Services.AddSingleton(new ClayDraftService(context.JSInterop.JSRuntime));
        context.JSInterop.Setup<ClayDraftRestore>("clayDraftStore.registerRam", _ => true)
            .SetResult(new ClayDraftRestore("reg-payment", false, 0, null, null));
        context.JSInterop.Setup<ClayDraftRawApplyResult>("clayDraftStore.applyRaw", _ => true)
            .SetResult(new ClayDraftRawApplyResult([], []));
        context.JSInterop.Setup<ClayDraftRestoreReadiness>("clayDraftStore.getRestoreReadiness", _ => true)
            .SetResult(new ClayDraftRestoreReadiness(true, [], []));
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/finop.aspx?docID=2066");
        context.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(navigation);
        var dialogs = context.Render<MudDialogProvider>();
        var page = context.Render<FinOp>();
        if (duplicate)
        {
            dialogs.WaitForAssertion(() => Assert.Contains("Документ уже использован", dialogs.Markup));
            Assert.DoesNotContain("Выберите тип операции", dialogs.Markup);
            await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(x => x.TextContent.Trim() == "Отмена").ClickAsync());
            page.WaitForAssertion(() => Assert.Contains("Создание по документу отменено", page.Markup));
            Assert.Null(GetMember<FinancialTransaction>(page.Instance, "_model").ProofDocumentId);
            Assert.DoesNotContain(documentConnection.CommandLog, x => x.Contains("INSERT", StringComparison.OrdinalIgnoreCase) ||
                x.Contains("UPDATE", StringComparison.OrdinalIgnoreCase) || x.Contains("DELETE", StringComparison.OrdinalIgnoreCase));
            Assert.Empty(context.JSInterop.Invocations["clayDraftStore.saveTypedScope"]);
            return;
        }
        dialogs.WaitForAssertion(() => Assert.Contains("Выберите тип операции", dialogs.Markup));

        await dialogs.InvokeAsync(() => dialogs.FindAll("input").Single(x => x.GetAttribute("type") == "radio" &&
            x.Closest("label")?.TextContent.Contains("Заём") == true).ClickAsync());
        await dialogs.InvokeAsync(() => dialogs.FindAll("button").Single(x => x.TextContent.Trim() == "OK").ClickAsync());
        page.WaitForAssertion(() => Assert.Equal(6, GetMember<FinancialTransaction>(page.Instance, "_model").TypeId));

        var model = GetMember<FinancialTransaction>(page.Instance, "_model");
        Assert.Equal(1, model.GroupId);
        Assert.Equal(2066, model.ProofDocumentId);
        Assert.Equal(10, model.PersonBeforeId);
        Assert.Equal(20, model.PersonAfterId);
        Assert.Equal(900, model.ContractDocumentId);
        Assert.Null(GetMember<(int, long)?>(page.Instance, "_duplicateConsent"));
        Assert.DoesNotContain(documentConnection.CommandLog, x => x.Contains("INSERT", StringComparison.OrdinalIgnoreCase) ||
            x.Contains("UPDATE", StringComparison.OrdinalIgnoreCase) || x.Contains("DELETE", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(context.JSInterop.Invocations["clayDraftStore.saveTypedScope"]);

        await Invoke(page.Instance, "ChangeDocument", "Proof", 2066);

        Assert.Empty(dialogs.FindComponents<PaymentTypeDialog>());
        Assert.Equal(2066, GetMember<FinancialTransaction>(page.Instance, "_model").ProofDocumentId);
        Assert.DoesNotContain(documentConnection.CommandLog, x => x.Contains("INSERT", StringComparison.OrdinalIgnoreCase) ||
            x.Contains("UPDATE", StringComparison.OrdinalIgnoreCase) || x.Contains("DELETE", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SearchDispose_LateResultFromIgnoringSourceDoesNotChangeState()
    {
        DapperColumnMapper.Initialize();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Grant(),
            new ScriptEntry
            {
                Rows = [Aggregate(9)], Started = started, Release = release, IgnoreCancellation = true
            },
            Grant(), Script.Rows()
        ]));
        using var documents = Manager(connection);
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))), Script.Rows()
        ]), false));
        var page = new Search();
        SetMember(page, "Documents", documents);
        SetMember(page, "Users", users);
        SetMember(page, "People", users);
        SetMember(page, "Auth", new TestAuthenticationStateProvider());
        SetMember(page, "CurrentUser", new Employee { Id = 54 });
        SetMember(page, "_loaded", true);
        var query = new ClayDataQuery { PageNumber = 2, PageSize = 20, GroupColumns = ["TypeId"] };

        var reading = page.OnQueryChangedAsync(query);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await page.DisposeAsync();
        release.SetResult();
        await reading.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, GetMember<int>(page, "_operationCount"));
        Assert.Equal(0, GetMember<int>(page, "_total"));
        Assert.Empty(GetMember<IReadOnlyList<IClayGridRow>>(page, "_gridRows"));
        Assert.Empty(GetMember<List<GridGroupNode>>(page, "_groupTree"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchRead_StaleResultOrErrorCannotOverwriteNewerQuery(bool failOld)
    {
        DapperColumnMapper.Initialize();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = new ScriptEntry
        {
            Rows = [Aggregate(9)], Started = started, Release = release, IgnoreCancellation = true,
            Exception = failOld ? new InvalidOperationException("late old") : null
        };
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(), Script.Rows(),
            Grant(), Grant(), old,
            Grant(), Grant(), Script.Rows(Aggregate(3, 13)), Grant(), Grant(), Script.Rows()
        ]));
        using var documents = Manager(connection);
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(), Script.Rows(Script.Row(("КодСотрудника", 54))), Script.Rows(),
            Script.Rows(Script.Row(("КодСотрудника", 54))), Script.Rows()
        ])));
        using var resources = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()])));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", new Employee { Id = 54 });
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayErrorService());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton(Options.Create(new ClayGridDynamicSettings()));
        context.Services.AddSingleton(documents);
        context.Services.AddKeyedSingleton("DS_user", users);
        context.Services.AddKeyedSingleton("DS_person", users);
        context.Services.AddKeyedSingleton("DS_resource", resources);
        context.Services.AddSingleton(session);
        context.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        context.Services.AddSingleton<TransactionDirectory>(new DeferredDirectory());
        context.Services.AddSingleton(new ClayFormWindowService(context.JSInterop.JSRuntime));
        var page = context.Render<Search>();
        page.WaitForAssertion(() => Assert.True(GetMember<bool>(page.Instance, "_loaded")));
        var groupOptions = GetMember<ClayGridOptions>(page.Instance, "_gridOptions").FilterLookupOptions!["GroupId"];
        Assert.Equal([1, 2, 3], groupOptions.Select(x => x.Value).ToArray());
        var actualGrid = GetMember<ClayGrid<IClayGridRow>>(page.Instance, "_grid");
        SetMember(actualGrid, "_groupColumns", new List<string> { "Date" });
        CallVoid(page.Instance, "CaptureColumnOrder");
        Assert.Equal([0, 1, 2, 3, 6, 9], GetMember<int[]>(page.Instance, "_visibleColumns"));
        SetMember(actualGrid, "_groupColumns", new List<string>());
        SetMember(page.Instance, "_grid", null);
        SetMember(page.Instance, "_savedPreferences", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TransactionColumns"] = "1,2,3,6,9", ["TransactionPageSize"] = "20", ["TransactionType"] = ""
        });
        var queryA = new ClayDataQuery { PageNumber = 1, PageSize = 20, SearchText = "old", GroupColumns = ["TypeId"] };
        var queryB = new ClayDataQuery { PageNumber = 2, PageSize = 20, SearchText = "new", GroupColumns = ["TypeId"] };

        var readingA = page.InvokeAsync(() => page.Instance.OnQueryChangedAsync(queryA));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var readingB = page.InvokeAsync(() => page.Instance.OnQueryChangedAsync(queryB));
        release.SetResult();
        await readingA.WaitAsync(TimeSpan.FromSeconds(5));
        await readingB.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Null(GetMember<string?>(page.Instance, "_issue"));
        Assert.Equal(3, GetMember<int>(page.Instance, "_operationCount"));
        Assert.Equal(2, GetMember<int>(page.Instance, "_page"));
        var tree = GetMember<List<GridGroupNode>>(page.Instance, "_groupTree");
        Assert.Equal(13, Assert.Single(tree).Aggregate.RawKeys[0]);
        Assert.False(GetMember<bool>(page.Instance, "_loading"));
    }

    [Fact]
    public void SearchUrl_FixedDocumentPersonAndCurrencyReachDomainSqlAfterReset()
    {
        var page = new Search();
        SetMember(page, "_entry", TransactionSearchEntry.Parse(new Uri(
            "http://localhost/search.aspx?TransactionDocument=71&TransactionPersonB=201&TransactionValuta=183"), null));
        var root = new ClayFilterGroupNode();

        var filter = Call<TransactionFilterNode?>(page, "DomainFilter", root);
        var parameters = new DynamicParameters();
        var sql = TransactionFilter.BuildSql(filter, parameters);
        var values = parameters.ParameterNames.Select(name => parameters.Get<object>(name)).ToArray();

        Assert.Contains("BasisDocumentId", sql);
        Assert.Contains("ProofDocumentId", sql);
        Assert.Contains("ContractDocumentId", sql);
        Assert.Contains("AnnexDocumentId", sql);
        Assert.Contains("PersonBeforeId", sql);
        Assert.Contains("CurrencyId", sql);
        Assert.Contains(71, values);
        Assert.Contains(201, values);
        Assert.Contains(183, values);
    }

    [Fact]
    public void SearchPeriod_UsesOneTwoClauseLeafForLeapDay()
    {
        var page = new Search();
        var changed = Call<bool>(page, "UpdatePeriod", "Date",
            new ClayPeriod(ClayPeriodKind.Day, new DateTime(2024, 2, 29), new DateTime(2024, 2, 29)), "tx-date");

        Assert.True(changed);
        var leaf = Assert.IsType<ColumnFilter>(Assert.Single(
            GetMember<ClayDataQuery>(page, "_query").CompositeFilter!.Nodes));
        Assert.True(leaf.HasSecondClause);
        Assert.Equal(new DateTime(2024, 2, 29), leaf.Value);
        Assert.Equal(new DateTime(2024, 3, 1), leaf.SecondValue);
    }

    [Fact]
    public void SearchPeriod_MultipleDateLeavesUseNeutralStateInsteadOfFirstLeaf()
    {
        var page = new Search();
        SetMember(page, "_operationPeriod", new ClayPeriod(ClayPeriodKind.Day, DateTime.Today, DateTime.Today));
        var query = new ClayDataQuery
        {
            CompositeFilter = new()
            {
                Nodes =
                [
                    new ColumnFilter { Column = "Date", Operator = ColumnFilterOperator.GreaterThanOrEqual, Value = new DateTime(2026, 1, 1) },
                    new ColumnFilter { Column = "Date", Operator = ColumnFilterOperator.LessThan, Value = new DateTime(2026, 2, 1) }
                ]
            }
        };

        CallVoid(page, "SynchronizePeriods", query);

        var period = GetMember<ClayPeriod>(page, "_operationPeriod");
        Assert.Equal(ClayPeriodKind.Custom, period.Kind);
        Assert.Null(period.From);
        Assert.Null(period.To);
    }

    [Fact]
    public async Task SearchPreferences_FullCatalogSurvivesAndVisibilityIsSavedWithoutStaleGrid()
    {
        DapperColumnMapper.Initialize();
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("Name", "TransactionColumns"), ("Value", "1,2,3,6,9")))
        ]), false)
        {
            Respond = command => command.CommandText == SQLQueries.INSERT_PersonPreference
                ? Script.NonQuery() : Script.Rows(Script.Row(("КодСотрудника", 54)))
        };
        using var users = Manager(connection);
        var page = new Search();
        SetMember(page, "Users", users);
        SetMember(page, "Auth", new TestAuthenticationStateProvider());
        SetMember(page, "CurrentUser", new Employee { Id = 54 });
        SetMember(page, "_access", new TransactionAccess { CanBrowse = true, CanUseProjects = true });
        var navigation = new FakeNavigationManager();
        navigation.NavigateTo("http://localhost/search.aspx");
        SetMember(page, "Nav", navigation);

        await Invoke(page, "LoadPreferencesAsync", CancellationToken.None);
        Assert.Equal(14, GetMember<int[]>(page, "_columnProfile").Length);
        Assert.Equal([0, 1, 2, 3, 6, 9], GetMember<int[]>(page, "_visibleColumns"));
        SetMember(page, "_visibleColumns", new[] { 0, 1, 2, 3, 6, 7, 9 });
        await Invoke(page, "SavePreferencesAsync", CancellationToken.None);

        var write = connection.ParameterLog.Single(x => x.ContainsKey("Name") && Equals(x["Name"], "TransactionColumns"));
        Assert.Equal("1,2,3,6,7,9", write["Value"]);
    }

    [Fact]
    public async Task FinOpPlan_ChangingDependentAmountRequiresFreshCalculation()
    {
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", ActorWithRealization());
        using var resources = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()])));
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        var model = original.Clone();
        model.CurrencyId = (int)Валюты.Рубль;
        var additional = original.Clone();
        additional.Id = 0;
        additional.Amount = 3;
        var page = new FinOp();
        SetMember(page, "Session", session);
        SetMember(page, "Resources", resources);
        SetMember(page, "_model", model);
        SetMember(page, "_original", original);
        SetMember(page, "_operations", new[] { model.Clone(), additional });
        SetMember(page, "_entry", new FinOpEntry { Id = 42 });
        SetMember(page, "_access", new TransactionAccess { CanBrowse = true, CanEdit = true, WriteRealization = true });
        SetMember(page, "_loaded", true);
        SetMember(page, "_documentCalculation", true);

        await Invoke(page, "ChangeAmount", 80m);

        Assert.True(GetMember<bool>(page, "_operationsStale"));
        Assert.Equal(3, GetMember<IReadOnlyList<FinancialTransaction>>(page, "_operations")[1].Amount);
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpChangeDocument_AccessFailureSetsGuardBeforeWrite()
    {
        DapperColumnMapper.Initialize();
        var stamp = new DateTime(2028, 3, 1);
        var original = ValidWriteRow(stamp);
        original.Id = 42;
        var model = original.Clone();
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>()));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", ActorWithRealization());
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(), Script.Error(new UnauthorizedAccessException("source revoked"))
        ]));
        using var documents = Manager(connection);
        var page = new FinOp();
        SetMember(page, "Documents", documents);
        SetMember(page, "Session", session);
        SetMember(page, "_entry", new FinOpEntry { Id = 42 });
        SetMember(page, "_original", original);
        SetMember(page, "_model", model);
        SetMember(page, "_access", new TransactionAccess { CanBrowse = true, CanEdit = true, WriteRealization = true });
        SetMember(page, "_loaded", true);

        await Invoke(page, "ChangeDocument", "Proof", 2066);

        Assert.True(GetMember<bool>(page, "_operationsStale"));
        Assert.Equal(2066, GetMember<FinancialTransaction>(page, "_model").ProofDocumentId);
        Assert.Null(GetMember<(int, long)?>(page, "_duplicateConsent"));
        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции") || x.Contains("INSERT INTO dbo.vwТранзакции"));
        await Invoke(page, "Write", false, Array.Empty<TransactionWarningKind>());
        Assert.DoesNotContain(connection.CommandLog, x => x.Contains("UPDATE dbo.vwТранзакции") || x.Contains("INSERT INTO dbo.vwТранзакции"));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task FinOpWrite_FailedOrDeferredFillBlocksSingleSave()
    {
        var connection = new ScriptedConnection(new Queue<ScriptEntry>());
        using var documents = Manager(connection);
        var original = ValidWriteRow(new DateTime(2028, 3, 1));
        original.Id = 42;
        var model = original.Clone();
        model.Amount = 500;
        model.ProofDocumentId = 2066;
        var page = new FinOp();
        SetMember(page, "Documents", documents);
        SetMember(page, "_entry", new FinOpEntry { Id = 42 });
        SetMember(page, "_original", original);
        SetMember(page, "_model", model);
        SetMember(page, "_access", new TransactionAccess { CanBrowse = true, CanEdit = true, WriteRealization = true });
        SetMember(page, "_loaded", true);
        SetMember(page, "_operationsStale", true);

        await Invoke(page, "Write", false, Array.Empty<TransactionWarningKind>());

        Assert.Empty(connection.CommandLog);
        Assert.Contains("Повторно выберите документ-источник", GetMember<string>(page, "_error"));
        await page.DisposeAsync();
    }

    [Fact]
    public async Task SearchExport_RevokedBrowseDoesNotReleaseCachedPage()
    {
        DapperColumnMapper.Initialize();
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))), Script.Rows()
        ]), false));
        var denied = Script.Rows(Script.Row(("CanBrowse", false), ("CanSelect", false),
            ("CanInsert", false), ("CanUpdate", false), ("CanDelete", false)));
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([denied]), false);
        using var documents = Manager(connection);
        var page = new Search();
        SetMember(page, "Users", users);
        SetMember(page, "Documents", documents);
        SetMember(page, "Auth", new TestAuthenticationStateProvider());
        SetMember(page, "CurrentUser", new Employee { Id = 54 });
        SetMember(page, "_gridRows", new IClayGridRow[]
        {
            new DetailRow<TransactionSearchRow> { Item = new TransactionSearchRow { Id = 200 } }
        });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await (Task<IReadOnlyList<IClayGridRow>>)Start(page, "ExportRowsAsync", ExcelExportMode.CurrentPage,
                Array.Empty<int>()));

        Assert.Single(connection.CommandLog);
        await page.DisposeAsync();
    }

    [Fact]
    public async Task SearchRead_CurrentSqlFailureClearsRowsTotalsAndMarksUnsuccessful()
    {
        DapperColumnMapper.Initialize();
        using var documents = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(), Script.Rows(), Script.Error(SqlExceptionFactory.Create(53, "read failure"))
        ]), false));
        using var users = Manager(new ScriptedConnection(new Queue<ScriptEntry>([
            Script.Rows(Script.Row(("КодСотрудника", 54))), Script.Rows()
        ]), false));
        using var resources = Manager(new ScriptedConnection(new Queue<ScriptEntry>([Script.Rows()])));
        var session = new TransactionUserContext(users);
        SetMember(session, "CurrentUser", new Employee { Id = 54 });
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Services.AddMudExtensions();
        context.Services.AddSingleton(new ClayErrorService());
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddSingleton(Options.Create(new ClayGridDynamicSettings()));
        context.Services.AddSingleton(documents);
        context.Services.AddKeyedSingleton("DS_user", users);
        context.Services.AddKeyedSingleton("DS_person", users);
        context.Services.AddKeyedSingleton("DS_resource", resources);
        context.Services.AddSingleton(session);
        context.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        context.Services.AddSingleton<TransactionDirectory>(new DeferredDirectory());
        context.Services.AddSingleton(new ClayFormWindowService(context.JSInterop.JSRuntime));
        var page = context.Render<Search>();
        page.WaitForAssertion(() => Assert.True(GetMember<bool>(page.Instance, "_loaded")));
        SetMember(page.Instance, "_hasSearched", true);
        SetMember(page.Instance, "_lastReadSucceeded", true);
        SetMember(page.Instance, "_gridRows", new IClayGridRow[]
        {
            new DetailRow<TransactionSearchRow> { Item = new TransactionSearchRow { Id = 200 } }
        });
        SetMember(page.Instance, "_totals", new[] { new TransactionCurrencyTotal { Amount = 10 } });

        var refreshed = await page.InvokeAsync(() => page.Instance.RefreshFromChildAsync());

        Assert.False(refreshed);
        Assert.False(GetMember<bool>(page.Instance, "_lastReadSucceeded"));
        Assert.Empty(GetMember<IReadOnlyList<IClayGridRow>>(page.Instance, "_gridRows"));
        Assert.Empty(GetMember<IReadOnlyList<TransactionCurrencyTotal>>(page.Instance, "_totals"));
        Assert.Equal(0, GetMember<ClayDataQuery>(page.Instance, "_query").TotalCount);
    }

    private static ScriptEntry Grant() => Script.Rows(Script.Row(("CanBrowse", true), ("CanSelect", true),
        ("CanInsert", true), ("CanUpdate", true), ("CanDelete", true)));

    private static Queue<ScriptEntry> PaymentScript(DateTime stamp, bool duplicate = false, bool replacement = false)
    {
        var result = new Queue<ScriptEntry>();
        result.Enqueue(Script.Rows(Script.Row(("Id", 6), ("Name", "Заём"), ("GroupId", 1)),
            Script.Row(("Id", 3), ("Name", "Проценты"), ("GroupId", 1))));
        result.Enqueue(Script.Rows());
        result.Enqueue(Script.Rows());
        result.Enqueue(Script.Rows());
        result.Enqueue(duplicate ? Script.Rows(Script.Row(("Value", 42))) : Script.Rows());
        result.Enqueue(Script.Rows(Script.Row(("Value", 2066))));
        AddSourceRead(result, stamp);
        result.Enqueue(Script.Rows(Script.Row(("Value", 2313))));
        AddSourceRead(result, stamp);
        if (replacement && !duplicate)
        {
            result.Enqueue(Script.Rows());
            result.Enqueue(Script.Rows(Script.Row(("Value", 2066))));
            AddSourceRead(result, stamp);
            result.Enqueue(Script.Rows(Script.Row(("Value", 2313))));
            AddSourceRead(result, stamp);
        }
        if (!duplicate)
        {
            result.Enqueue(Script.Rows());
            result.Enqueue(Script.Rows());
        }
        return result;
    }

    private static void AddSourceRead(Queue<ScriptEntry> script, DateTime stamp)
    {
        var fields = new[] { 1, 788, 2, 1444, 3, 4, 578, 23, 5, 1048, 22, 451, 452, 50, 7 };
        script.Enqueue(TypedRows(Script.Row(("Id", 2066), ("TypeId", 2066), ("Date", stamp),
            ("Description", "Платёж"), ("IsContract", false), ("ChangedAt", stamp))));
        var columns = new Dictionary<int, string>
        {
            [1] = "КодЛица1", [788] = "КодЛица2", [2] = "КодЛица3", [1444] = "КодЛица4",
            [3] = "Int1", [4] = "Int2", [578] = "Дата2", [23] = "Money1", [5] = "КодРесурса1",
            [1048] = "Decimal1", [22] = "Text1000_1", [451] = "Int3", [452] = "Int4",
            [50] = "Int5", [7] = "Int6"
        };
        script.Enqueue(TypedRows(fields.Select(id => Script.Row(("Id", id), ("DocumentType", 2066),
            ("Column", columns[id]), ("Kind", 1), ("Required", false), ("Scale", 0), ("Calculated", false),
            ("Multiple", false), ("Size", 1000), ("Label", columns[id]), ("Order", id))).ToArray()));
        var data = DocumentValues.Names.ToDictionary(name => name, name => (object?)(name.StartsWith("Text") ||
            name == "ТекстДокумента" ? "" : null));
        data["КодЛица1"] = 30;
        data["КодЛица2"] = 10;
        data["КодЛица3"] = 40;
        data["КодЛица4"] = 20;
        data["Money1"] = 10m;
        data["КодРесурса1"] = 183;
        data["Text1000_1"] = "Назначение";
        script.Enqueue(Script.Rows(data));
        script.Enqueue(TypedRows(Script.Row(("FieldId", 451), ("BasisId", 900), ("ChildId", 2066),
            ("BasisType", 2039), ("ChildType", 2066), ("BasisIsContract", true))));
    }

    private static ScriptEntry TypedRows(params Dictionary<string, object?>[] rows) => new()
    {
        ReaderFactory = () => new TypedDataReader(rows)
    };

    private sealed class TypedDataReader(Dictionary<string, object?>[] rows) : ScriptedDataReader(rows.ToList())
    {
        public override Type GetFieldType(int i) => rows
            .Select(x => x.Values.ElementAt(i)).FirstOrDefault(x => x is not null && x != DBNull.Value)?.GetType() ?? typeof(object);
    }

    private static FinancialTransaction ValidWriteRow(DateTime stamp) => new()
    {
        TypeId = 12, GroupId = 2, Date = stamp.Date, BasisDocumentId = 101, ProofDocumentId = 102,
        ContractDocumentId = 103, AnnexDocumentId = 104, PersonBeforeId = 201, PersonAfterId = 202,
        StoreBeforeId = 301, StoreAfterId = 302, ProjectBeforeId = 401, ProjectAfterId = 402,
        AmountRub = 500, CurrencyId = 900, Amount = 10, ResourceId = 777, Quantity = 2.5m,
        Description = "Исходный ввод", ChangedBy = 7, ChangedAt = stamp
    };

    private static ScriptEntry WriteType() => Script.Rows(Script.Row(("Id", 12), ("GroupId", 2)));

    private static Dictionary<string, object?> WriteRow(FinancialTransaction x) => Script.Row(
        ("КодТранзакции", x.Id), ("КодТипаТранзакции", DbValue(x.TypeId)), ("КодГруппыТиповТранзакций", DbValue(x.GroupId)),
        ("Дата", DbValue(x.Date)), ("КодДокументаОснования", DbValue(x.BasisDocumentId)),
        ("КодДокументаПодтверждения", DbValue(x.ProofDocumentId)), ("КодДокументаДоговора", DbValue(x.ContractDocumentId)),
        ("КодДокументаПриложения", DbValue(x.AnnexDocumentId)), ("КодДокументаСФ", DbValue(x.InvoiceDocumentId)),
        ("КодХранителяДо", DbValue(x.KeeperBeforeId)), ("КодХранителяПосле", DbValue(x.KeeperAfterId)),
        ("КодЛицаДО", DbValue(x.PersonBeforeId)), ("КодЛицаПОСЛЕ", DbValue(x.PersonAfterId)),
        ("КодСкладаДО", DbValue(x.StoreBeforeId)), ("КодСкладаПОСЛЕ", DbValue(x.StoreAfterId)),
        ("КодБизнесПроектаДО", DbValue(x.ProjectBeforeId)), ("КодБизнесПроектаПОСЛЕ", DbValue(x.ProjectAfterId)),
        ("СуммаРуб", DbValue(x.AmountRub)), ("КодВалюты", DbValue(x.CurrencyId)), ("Сумма", DbValue(x.Amount)),
        ("КодРесурса", DbValue(x.ResourceId)), ("Количество", DbValue(x.Quantity)), ("Примечание", DbValue(x.Description)),
        ("Изменил", DbValue(x.ChangedBy)), ("Изменено", DbValue(x.ChangedAt)));

    private static object DbValue(object? value) => value ?? DBNull.Value;

    private static Dictionary<string, object?> Aggregate(int count, int type = 12) => Script.Row(
        ("K0", type), ("K1", 810), ("Cnt", count), ("Amount", 10m), ("AmountRub", 10m));

    private static DbManager Manager(ScriptedConnection connection) =>
        new("Server=synthetic", new FakeSqlErrorHandler(), () => connection);

    private static void CallStaticVoid(Type target, string name, params object?[] arguments)
    {
        var method = target.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(target.Name, name);
        method.Invoke(null, arguments);
    }

    private static void CallVoid(object target, string name, params object?[] arguments)
    {
        var method = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(target.GetType().Name, name);
        method.Invoke(target, arguments);
    }

    private static Task Start(object target, string name, params object?[] arguments)
    {
        var method = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(target.GetType().Name, name);
        return (Task)method.Invoke(target, arguments)!;
    }

    private static async Task Invoke(object target, string name, params object?[] arguments)
    {
        var method = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(target.GetType().Name, name);
        await ((Task)method.Invoke(target, arguments)!).WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static T Call<T>(object target, string name, params object?[] arguments)
    {
        var method = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(target.GetType().Name, name);
        return (T)method.Invoke(target, arguments)!;
    }

    private static bool NavigationPrevented(LocationChangingContext context) =>
        (bool)(typeof(LocationChangingContext).GetProperty("DidPreventNavigation",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(context) ?? false);

    private static void SetMember(object target, string name, object? value)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var field = target.GetType().GetField(name, flags);
        if (field is not null)
        {
            field.SetValue(target, value);
            return;
        }
        var property = target.GetType().GetProperty(name, flags)
            ?? throw new MissingMemberException(target.GetType().Name, name);
        property.SetValue(target, value);
    }

    private static T GetMember<T>(object target, string name)
    {
        var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(target.GetType().Name, name);
        return (T)field.GetValue(target)!;
    }

    private static Employee ActorWithRealization()
    {
        var employee = new Employee { Id = 54 };
        employee.SetRoleGrants([new EmployeeRoleGrant { RoleId = (int)Роли.Финансист_реализации, PersonId = 0 }]);
        return employee;
    }

    private sealed class DeferredDirectory : TransactionDirectory
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<FinancialTransaction> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TransactionAccess Access { get; init; } = new() { CanBrowse = true };

        public override Task<TransactionAccess> AccessAsync(DbManager documents, DbManager users,
            string? windowsPrincipal, CancellationToken cancellationToken = default) =>
            Task.FromResult(Access);

        public override async Task<FinancialTransaction> GetAsync(DbManager documents, DbManager users,
            string? windowsPrincipal, int id, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            return await Release.Task;
        }
    }

    private sealed record JsCall(string Name, object?[] Arguments);

    private sealed class PageJsRuntime : IJSRuntime
    {
        public List<JsCall> Calls { get; } = [];
        public Queue<object?> Responses { get; } = new();
        public bool FailNextClose { get; set; }
        public bool FailNextPageClose { get; set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => Invoke<TValue>(identifier, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            Invoke<TValue>(identifier, args);

        private ValueTask<TValue> Invoke<TValue>(string identifier, object?[]? args)
        {
            var arguments = args ?? [];
            Calls.Add(new JsCall(identifier, arguments));
            if (identifier == "clayDraftStore.closeRam" && FailNextClose)
            {
                FailNextClose = false;
                return ValueTask.FromException<TValue>(new JSException("delete refused"));
            }
            if (identifier == "transactionsEditor.close" && FailNextPageClose)
            {
                FailNextPageClose = false;
                return ValueTask.FromException<TValue>(new JSException("close refused"));
            }
            if (Responses.Count > 0) return new ValueTask<TValue>((TValue)Responses.Dequeue()!);
            object? result = identifier switch
            {
                "clayDraftStore.registerRam" => (TValue)(object)new ClayDraftRestore("reg-finop", false, 0, null, null),
                "clayDraftStore.readEditorCloseState" => (TValue)(object)new ClayDraftEditorCloseState(7, false, ["main"]),
                "clayDraftStore.closeRam" => (TValue)(object)true,
                "clayDialogResult.finish" => (TValue)(object)true,
                "transactionsEditor.refreshParent" => (TValue)(object)true,
                _ => default
            };
            return new ValueTask<TValue>((TValue)result!);
        }
    }
}
