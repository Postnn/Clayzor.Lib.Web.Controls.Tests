using System.Data;
using System.Data.Common;
using System.Text.Json;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Web.Controls.Components.Select;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Inventory.Components.Pages.Default;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Маршруты чтения, выбора и отмены в FinderTel.</summary>
public sealed class FinderTelPageTests
{
    private const string RequestId = "f0de1f3077ad485496d048ae0dc92442";
    private const string ReturnValue = "claySelectAdvancedSearch.returnValue";

    /// <summary>Отказ справочника типов сохраняет выдачу, повтор перечитывает только подписи.</summary>
    [Fact]
    public async Task TypesFailureKeepsNumbersAndRetriesOnlyMetadata()
    {
        using var database = new FinderConnection(1) { FailTypeLookup = true };
        await using var context = Configure(database, "/Default/FinderTel");
        var page = context.Render<FinderTel>();
        page.WaitForAssertion(() => Assert.Contains("Не удалось загрузить типы телефонных номеров", page.Markup));
        var alert = page.FindComponents<MudAlert>().Single(item => item.Markup.Contains("Не удалось загрузить типы"));
        Assert.Equal(Severity.Warning, alert.Instance.Severity);
        Assert.Equal("7", page.Find("tbody span[title='7']").TextContent.Trim());
        Assert.False(ChoiceButtons(page).Single().HasAttribute("disabled"));
        Assert.Equal(1, database.PageReads);
        Assert.Equal(1, database.TypeReads);

        database.FailTypeLookup = false;
        await page.FindAll("button").Single(button => button.TextContent.Trim() == "Повторить загрузку типов")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Equal("Рабочий", page.Find("tbody span[title='Рабочий']").TextContent.Trim());
        Assert.DoesNotContain("Не удалось загрузить типы", page.Markup);
        Assert.Equal(1, database.PageReads);
        Assert.Equal(2, database.TypeReads);
    }

    /// <summary>Из одного или нескольких кандидатов возвращается ровно один числовой ключ.</summary>
    [Theory]
    [InlineData("/Default/FinderTel", 1)]
    [InlineData("/Default/FinderTel.aspx", 2)]
    public async Task SingleReturnPreservesDisplayedNumberAndReturnsOnlyChosenId(string path, int count)
    {
        using var database = new FinderConnection(count);
        await using var context = Configure(database, path);
        context.JSInterop.Setup<bool>(ReturnValue, _ => true).SetResult(true);
        var page = context.Render<FinderTel>();
        page.WaitForAssertion(() => Assert.Equal(count, ChoiceButtons(page).Length));
        Assert.Contains("+7 (001) 002-03", page.Markup);
        Assert.Contains("0012", page.Markup);

        ChoiceButtons(page)[count - 1].Click();

        var invocation = Assert.Single(context.JSInterop.Invocations[ReturnValue]);
        Assert.Equal(RequestId, invocation.Arguments[0]);
        Assert.Equal(16 + count, Assert.IsType<int>(invocation.Arguments[1]));
        Assert.Equal(1, database.CandidateReads);
        Assert.Equal(16 + count, database.ResolvedPhoneId);
        Assert.All(ChoiceButtons(page), button => Assert.True(button.HasAttribute("disabled")));
    }

    /// <summary>Адресат определяется связанным ключом, переход не возвращает номер и не закрывает выбор.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CardLinksUseRelatedKeysWithoutChoosingThePhone(bool configured)
    {
        using var database = new FinderConnection(2);
        await using var context = Configure(database, "/Default/FinderTel", configureLinks: configured);
        var page = context.Render<FinderTel>();
        page.WaitForAssertion(() => Assert.Equal(2, ChoiceButtons(page).Length));
        var rows = page.FindAll("tbody tr");
        Assert.Contains("Тестовый абонент", rows[0].TextContent);
        Assert.Contains("61", rows[0].TextContent);
        if (configured)
        {
            var employee = rows[0].QuerySelector("a[href='https://users.example/card?id=42']");
            var location = rows[0].QuerySelector("a[href='https://locations.example/card?id=73']");
            Assert.NotNull(employee);
            Assert.NotNull(location);
            Assert.Equal("_blank", employee.GetAttribute("target"));
            Assert.Equal("_blank", location.GetAttribute("target"));
            Assert.Equal("61", location.TextContent.Trim());
            Assert.Contains("noopener", employee.GetAttribute("rel"));
            Assert.Contains("noopener", location.GetAttribute("rel"));
        }
        else
            Assert.Empty(rows[0].QuerySelectorAll("a[href]"));
        Assert.Empty(rows[1].QuerySelectorAll("a[href]"));
        Assert.Contains("Без связей", rows[1].TextContent);
        Assert.Empty(context.JSInterop.Invocations[ReturnValue]);
        Assert.Empty(context.JSInterop.Invocations["claySelectAdvancedSearch.close"]);
        Assert.Equal(0, database.CandidateReads);
        Assert.All(ChoiceButtons(page), button => Assert.False(button.HasAttribute("disabled")));
    }

    /// <summary>Пустая выдача не отправляет результат, а отмена только закрывает окно.</summary>
    [Fact]
    public async Task EmptyPageCancelsWithoutReturningAValue()
    {
        using var database = new FinderConnection(0);
        await using var context = Configure(database, "/Default/FinderTel");
        var page = context.Render<FinderTel>();
        page.WaitForAssertion(() => Assert.Equal(1, database.PageReads));
        Assert.Empty(ChoiceButtons(page));

        page.FindAll("button").Single(button => button.TextContent.Trim() == "Отмена").Click();

        Assert.Single(context.JSInterop.Invocations["claySelectAdvancedSearch.close"]);
        Assert.DoesNotContain(context.JSInterop.Invocations, invocation => invocation.Identifier == ReturnValue);
        Assert.Equal(0, database.CandidateReads);
    }

    /// <summary>Запрос множественного возврата оставляет список доступным только для просмотра.</summary>
    [Fact]
    public async Task MultipleReturnModeCannotSubmitASinglePhone()
    {
        using var database = new FinderConnection(2);
        await using var context = Configure(database, "/Default/FinderTel", mode: 2);
        var page = context.Render<FinderTel>();

        page.WaitForAssertion(() => Assert.Equal(2, ChoiceButtons(page).Length));
        Assert.All(ChoiceButtons(page), button => Assert.True(button.HasAttribute("disabled")));
        Assert.Contains("Возврат по этой ссылке недоступен.", page.Markup);
        Assert.DoesNotContain(context.JSInterop.Invocations, invocation => invocation.Identifier == ReturnValue);
    }

    /// <summary>Номер, исчезнувший после загрузки списка, не возвращается вызывающей форме.</summary>
    [Fact]
    public async Task StaleCandidateDoesNotReturnAValue()
    {
        using var database = new FinderConnection(1, candidateAvailable: false);
        await using var context = Configure(database, "/Default/FinderTel");
        var page = context.Render<FinderTel>();
        page.WaitForAssertion(() => Assert.Single(ChoiceButtons(page)));

        ChoiceButtons(page).Single().Click();

        Assert.Contains("Выбранная запись стала недоступна.", page.Markup);
        Assert.DoesNotContain(context.JSInterop.Invocations, invocation => invocation.Identifier == ReturnValue);
        Assert.Equal(17, database.ResolvedPhoneId);
    }

    /// <summary>Реальный Finder отправляет составной ключ с nullable частью в подтверждаемый запрос.</summary>
    [Fact]
    public async Task ActualFinderSendsNullableKeyAndWaitsForAcknowledgement()
    {
        await using var opener = new BunitContext();
        opener.JSInterop.Mode = JSRuntimeMode.Loose;
        await using var service = new ClaySelectAdvancedSearchService(opener.JSInterop.JSRuntime);
        PhoneEquipmentKey? applied = null;
        var pending = service.OpenAcknowledgedAsync<PhoneEquipmentLookup, PhoneEquipmentKey>(
            "http://localhost/Default/Finder.aspx", (result, _) =>
            {
                applied = result.Value;
                return Task.FromResult(ClaySelectReturnDecision.Accepted);
            });
        var requestId = Assert.IsType<string>(Assert.Single(opener.JSInterop.Invocations["claySelectAdvancedSearch.open"]).Arguments[1]);
        using var database = new FinderConnection(1, equipment: true);
        await using var sender = Configure(database, "/Default/Finder.aspx", requestId: requestId);
        var returned = sender.JSInterop.Setup<bool>(ReturnValue, _ => true);
        var page = sender.Render<Finder>();
        var choices = page.FindAll("button").Where(button => button.TextContent.Trim() == "Выбрать").ToArray();
        var choose = Assert.Single(choices).ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        try
        {
            page.WaitForAssertion(() => Assert.Single(sender.JSInterop.Invocations[ReturnValue]));
            var invocation = Assert.Single(sender.JSInterop.Invocations[ReturnValue]);
            Assert.Equal(requestId, invocation.Arguments[0]);
            var key = Assert.IsType<PhoneEquipmentKey>(invocation.Arguments[1]);
            Assert.Equal(new PhoneEquipmentKey(17, null), key);
            Assert.Null(applied);
            Assert.False(pending.IsCompleted);

            Assert.Equal("Accepted", await service.ApplyAsync(requestId, 1, JsonSerializer.SerializeToElement(key)));
            Assert.True(await pending);
            Assert.Equal(key, applied);
            Assert.Equal(1, database.CandidateReads);
        }
        finally
        {
            returned.SetResult(applied is not null);
            await choose;
            await service.CancelAsync(requestId);
        }
    }

    private static AngleSharp.Dom.IElement[] ChoiceButtons(IRenderedComponent<FinderTel> page) =>
        page.FindAll("button").Where(button => button.TextContent.Trim() == "Выбрать").ToArray();

    private static BunitContext Configure(FinderConnection database, string path, int mode = 1, string requestId = RequestId,
        bool configureLinks = false)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddScoped(_ => new DbManager("Server=test", null, () => database));
        context.Services.AddSingleton<AuthenticationStateProvider, TestAuthenticationStateProvider>();
        var settings = configureLinks ? new Dictionary<string, string?>
        {
            ["URI_user_form"] = "https://users.example/card",
            ["URI_location_form"] = "https://locations.example/card",
        } : [];
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        context.Services.AddSingleton(new ClayAppSettings());
        context.Services.AddScoped<ClayFormWindowService>();
        context.Services.AddScoped<ClayErrorService>();
        context.Services.AddMudServices();
        context.Render<MudPopoverProvider>();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(
            $"{path}?return={mode}&requestId={requestId}&returnOrigin=http%3A%2F%2Flocalhost");
        return context;
    }

    private sealed class FinderConnection(int count, bool candidateAvailable = true, bool equipment = false) : DbConnection
    {
        private ConnectionState _state;
        internal int PageReads { get; private set; }
        internal int TypeReads { get; private set; }
        internal bool FailTypeLookup { get; set; }
        internal int CandidateReads { get; private set; }
        internal int? ResolvedPhoneId { get; private set; }

        public override string ConnectionString { get; set; } = "";
        public override string Database => "";
        public override string DataSource => "";
        public override string ServerVersion => "1.0";
        public override ConnectionState State => _state;
        public override void Open() => _state = ConnectionState.Open;
        public override void Close() => _state = ConnectionState.Closed;
        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
        protected override DbCommand CreateDbCommand() => new Command(this);

        private DbDataReader Read(DbCommand command)
        {
            var sql = command.CommandText;
            if (sql.Contains("SUSER_SID()", StringComparison.Ordinal))
                return Table("КодСотрудника", 4).CreateDataReader();
            if (sql.Contains("dbo.ТипыТелефонныхНомеров", StringComparison.Ordinal))
            {
                TypeReads++;
                if (FailTypeLookup) throw new InvalidOperationException("Ошибка чтения справочника.");
                var types = new DataTable();
                types.Columns.Add("Id", typeof(int));
                types.Columns.Add("Name", typeof(string));
                types.Columns.Add("Icon", typeof(string));
                types.Rows.Add(7, "Рабочий", DBNull.Value);
                return types.CreateDataReader();
            }
            if (sql.Contains("SELECT COUNT(*)", StringComparison.Ordinal))
            {
                PageReads++;
                if (equipment)
                {
                    var equipmentRows = EquipmentRow();
                    return new DataTableReader([Table("Total", count), equipmentRows]);
                }
                var rows = new DataTable();
                rows.Columns.Add("Id", typeof(int));
                rows.Columns.Add("FullNumber", typeof(string));
                rows.Columns.Add("ShortNumber", typeof(string));
                rows.Columns.Add("PhoneTypeId", typeof(int));
                rows.Columns.Add("Subscriber", typeof(string));
                rows.Columns.Add("SubscriberEmployeeId", typeof(int));
                rows.Columns.Add("ConnectionEquipmentId", typeof(int));
                rows.Columns.Add("ConnectionLocationId", typeof(int));
                for (var index = 0; index < count; index++)
                    rows.Rows.Add(17 + index, $"+7 (001) 002-0{3 + index}", $"001{2 + index}", 7,
                        index == 0 ? "Тестовый абонент" : "Без связей",
                        index == 0 ? 42 : DBNull.Value, index == 0 ? 61 : DBNull.Value,
                        index == 0 ? 73 : DBNull.Value);
                return new DataTableReader([Table("Total", count), rows]);
            }
            if (sql.Contains("@SelectedEquipmentId", StringComparison.Ordinal))
            {
                CandidateReads++;
                Assert.Equal(17, command.Parameters["SelectedEquipmentId"].Value);
                Assert.Equal(DBNull.Value, command.Parameters["SelectedConnectionId"].Value);
                return EquipmentRow().CreateDataReader();
            }
            if (sql.Contains("@SelectedPhoneId", StringComparison.Ordinal))
            {
                CandidateReads++;
                ResolvedPhoneId = (int)command.Parameters["SelectedPhoneId"].Value!;
                var row = Table("Id", ResolvedPhoneId.Value);
                return (candidateAvailable ? row : row.Clone()).CreateDataReader();
            }
            throw new InvalidOperationException(sql);
        }

        private static DataTable EquipmentRow()
        {
            var table = new DataTable();
            table.Columns.Add("EquipmentId", typeof(int));
            table.Columns.Add("ConnectionEquipmentId", typeof(int));
            table.Columns.Add("Model", typeof(string));
            table.Rows.Add(17, DBNull.Value, "Телефон без подключения");
            return table;
        }

        private static DataTable Table(string column, int value)
        {
            var table = new DataTable();
            table.Columns.Add(column, typeof(int));
            table.Rows.Add(value);
            return table;
        }

        private sealed class Command(FinderConnection owner) : DbCommand
        {
            public override string CommandText { get; set; } = "";
            public override int CommandTimeout { get; set; }
            public override CommandType CommandType { get; set; }
            public override bool DesignTimeVisible { get; set; }
            public override UpdateRowSource UpdatedRowSource { get; set; }
            protected override DbConnection? DbConnection { get; set; } = owner;
            protected override DbTransaction? DbTransaction { get; set; }
            protected override DbParameterCollection DbParameterCollection { get; } = new FakeParameterCollection();
            protected override DbParameter CreateDbParameter() => new FakeParameter();
            public override void Cancel() { }
            public override void Prepare() { }
            public override int ExecuteNonQuery() => throw new NotSupportedException();
            public override object ExecuteScalar() => throw new NotSupportedException();
            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => owner.Read(this);
        }
    }
}
