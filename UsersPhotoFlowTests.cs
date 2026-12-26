using System.Security.Claims;
using System.Xml.Linq;
using Bunit;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.Inventory;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Web.Controls.Services;
using Clayzor.Lib.Web.Settings;
using Kesco.App.Web.Users.Components.Pages;
using Kesco.App.Web.Users.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using MudBlazor.Extensions;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки списка, выбора оригинала и протокола отчёта.</summary>
public sealed class UsersPhotoFlowTests
{
    private sealed class Operator : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "operator")], "Windows"))));
    }

    private static BunitContext Context(params ScriptEntry[] rows)
    {
        DapperColumnMapper.Initialize();
        var commands = new Queue<ScriptEntry>();
        commands.Enqueue(Script.Rows(Script.Row(("КодСотрудника", 7), ("Сотрудник", "Оператор"))));
        foreach (var row in rows) commands.Enqueue(row);
        var connection = new ScriptedConnection(commands, emulateEquipmentIdentity: false);
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var errors = new ClayErrorService();
        ctx.Services.AddMudServices();
        ctx.Services.AddMudExtensions();
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationManager
        {
            ["URI_report"] = "https://reports.test/rs",
            ["URI_report_srv"] = "https://reports.test/service",
            ["URI_person_form"] = "https://people.test/person"
        });
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new Operator());
        ctx.Services.AddSingleton(new ClayAppSettings());
        ctx.Services.AddSingleton(errors);
        ctx.Services.AddSingleton<ISqlErrorHandler>(errors);
        ctx.Services.AddSingleton(new DbManager("Server=test", errors, () => connection));
        ctx.Services.AddSingleton(new ClayFormWindowService(ctx.JSInterop.JSRuntime));
        ctx.Services.AddSingleton(TimeProvider.System);
        return ctx;
    }

    /// <summary>Смена выбранного оригинала не подменяет автора последней фотографии.</summary>
    [Theory]
    [InlineData("", 9)]
    [InlineData("&phId=6", 6)]
    [InlineData("&phId=100", 9)]
    public async Task OriginalSelection(string suffix, int expected)
    {
        var date = new DateTime(2026, 12, 1);
        await using var ctx = Context(
            Script.Rows(Script.Row(("Id", 42), ("Name", "Сотрудник"), ("CanAdd", true))),
            Script.Rows(Script.Row(("Id", 9), ("Taken", date), ("ChangedAt", date), ("Editor", "Последний")),
                Script.Row(("Id", 6), ("Taken", date.AddDays(-1)), ("ChangedAt", date), ("Editor", "Первый"))));
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/photos.aspx?id=42" + suffix);
        var page = ctx.Render<Photos>();
        page.WaitForAssertion(() => Assert.Contains($"phId={expected}&", page.Find(".users-photo-frame img").GetAttribute("src")));
        Assert.Contains("мини-фотография отсутствует", page.Markup);
        Assert.Contains("30.11.2026", page.Markup);
        Assert.Contains("Добавить", page.Markup);
        Assert.Contains("Печать пропуска", page.Markup);
        page.Find("a[href*='phId=6']").Click();
        Assert.Contains("phId=6&", page.Find(".users-photo-frame img").GetAttribute("src"));
        Assert.Contains("Последний", page.Find(".clay-entity-form-footer").TextContent);
    }

    /// <summary>Доступность обновления зависит от mini, адреса компании и сотрудника различаются.</summary>
    [Fact]
    public async Task RefreshOneThumbnail()
    {
        var date = new DateTime(2026, 12, 1);
        await using var ctx = Context(Script.Rows(
            Script.Row(("Id", 1), ("Name", "А"), ("CompanyId", 55), ("Company", "Организация"), ("MiniChangedAt", date)),
            Script.Row(("Id", 2), ("Name", "Б"), ("CompanyId", DBNull.Value), ("Company", DBNull.Value), ("MiniChangedAt", date)),
            Script.Row(("Id", 3), ("Name", "В"), ("CompanyId", DBNull.Value), ("Company", DBNull.Value), ("MiniChangedAt", DBNull.Value))));
        var page = ctx.Render<PhotoList>();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("img[src*='mini=1']").Count));
        var urls = page.FindAll("img[src*='mini=1']").Select(el => el.GetAttribute("src")).ToArray();
        Assert.Contains("нет мини-фото", page.Markup);
        Assert.Single(page.FindAll("a[href='https://people.test/person?id=55']"));
        Assert.Equal(3, page.FindAll("a[href^='user?id=']").Count);
        Assert.Equal(3, page.FindAll("a[href^='photos.aspx?id=']").Count);
        var actions = page.FindAll("button[aria-label='Обновить']");
        Assert.Equal(2, actions.Count);
        actions[0].Click();
        var updated = page.FindAll("img[src*='mini=1']");
        Assert.NotEqual(urls[0], updated[0].GetAttribute("src"));
        Assert.Equal(urls[1], updated[1].GetAttribute("src"));
    }

    private sealed class ReportHandler : HttpMessageHandler
    {
        public List<XElement> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
            XNamespace rs = "http://schemas.microsoft.com/sqlserver/2005/06/30/reporting/reportingservices";
            var xml = XElement.Parse(await request.Content!.ReadAsStringAsync(token));
            var operation = xml.Element(soap + "Body")!.Elements().Single();
            Requests.Add(operation);
            var expected = new[] { "LoadReport", "SetExecutionParameters", "Render" }[Requests.Count - 1];
            Assert.Equal(rs + expected, operation.Name);
            if (Requests.Count > 1) Assert.Equal("session", xml.Descendants(rs + "ExecutionID").Single().Value);
            var result = new XElement(soap + "Envelope",
                new XElement(soap + "Header", new XElement(rs + "ExecutionHeader", new XElement(rs + "ExecutionID", "session"))),
                new XElement(soap + "Body", new XElement(rs + (expected + "Response"),
                    new XElement(rs + "Result", Convert.ToBase64String("%PDF-test"u8)))));
            return new HttpResponseMessage { Content = new StringContent(result.ToString()) };
        }
    }

    /// <summary>Проверка трёх вызовов ReportExecution2005 без внешнего SSRS.</summary>
    [Fact]
    public async Task BadgeUsesEmployeeAndDeviceSettings()
    {
        using var handler = new ReportHandler();
        using var client = new HttpClient(handler);
        var report = new EmployeeBadgeReport(client, new ConfigurationManager
        {
            ["URI_report_srv"] = "https://example.test/Service.asmx",
            ["URI_styles"] = "https://example.test/Styles"
        });
        var result = await report.RenderAsync(284, default);
        Assert.Equal("%PDF-test"u8.ToArray(), result);
        Assert.Equal("/INVENTORY/карточка", handler.Requests[0].Value);
        Assert.Equal("КодСотрудника284en-us", handler.Requests[1].Value);
        var device = XElement.Parse(handler.Requests[2].Elements().Last().Value);
        Assert.Equal("300", device.Element("DpiX")!.Value);
        Assert.Equal("300", device.Element("DpiY")!.Value);
        Assert.Equal("32", device.Element("ColorDepth")!.Value);
        Assert.Equal("https://example.test/Styles", device.Element("StreamRoot")!.Value);
    }

    /// <summary>Проверка файла до ввода даты, затем одна запись или отказ после отзыва прав.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UploadCommitsOnlyOnSuccess(bool allowed)
    {
        await using var ctx = Context(Script.Rows(Script.Row(("Id", 42), ("CanAdd", true),
            ("OriginalAllowed", allowed))), Script.NonQuery());
        ctx.JSInterop.Setup<PhotoChecks>("clayUsersFields.checkPhoto", _ => true).SetResult(new PhotoChecks());
        var saved = 0;
        var page = ctx.Render<PhotoUploadForm>(p => p.Add(x => x.EmployeeId, 42).Add(x => x.Saved, () => saved++));
        var jpeg = UsersPhotoTests.Jpeg(300, 400);
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(jpeg, "photo.jpg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("img")));
        Assert.Equal(0, saved);
        Assert.True(page.Find("button.clay-form-toolbar-button").HasAttribute("disabled"));
        await page.InvokeAsync(() => page.FindComponent<ClayDatePicker>().Instance.ValueChanged.InvokeAsync(new DateTime(2020, 3, 5)));
        page.WaitForAssertion(() => Assert.False(page.Find("button.clay-form-toolbar-button").HasAttribute("disabled")));
        page.Find("button.clay-form-toolbar-button").Click();
        if (allowed)
        {
            page.WaitForAssertion(() => Assert.Equal(1, saved));
            Assert.True(page.Find("button.clay-form-toolbar-button").HasAttribute("disabled"));
        }
        else
        {
            page.WaitForAssertion(() => Assert.Contains("Нет прав", page.Markup));
            Assert.Equal(0, saved);
            Assert.Single(page.FindAll("img"));
            page.Find(".mud-alert button").Click();
            page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-alert")));
            Assert.Single(page.FindAll("img"));
            Assert.Equal(new DateTime(2020, 3, 5), page.FindComponent<ClayDatePicker>().Instance.Value);
            Assert.Equal(0, saved);
        }
    }

    /// <summary>Ошибка загрузки не закрывает редактор. Отмена не вызывает обратный вызов успешной записи.</summary>
    [Fact]
    public async Task UploadCancelAfterConnectionFailure()
    {
        await using var ctx = Context();
        ctx.JSInterop.Setup<PhotoChecks>("clayUsersFields.checkPhoto", _ => true)
            .SetException(new Microsoft.JSInterop.JSException("test"));
        var saved = 0;
        var cancelled = 0;
        var page = ctx.Render<PhotoUploadForm>(p => p.Add(x => x.EmployeeId, 42)
            .Add(x => x.Saved, () => saved++).Add(x => x.Cancelled, () => cancelled++));
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(UsersPhotoTests.Jpeg(300, 400), "photo.jpg"));
        page.WaitForAssertion(() => Assert.Contains("Не удалось прочитать файл", page.Markup));
        Assert.Equal(0, cancelled);
        page.FindAll("button.clay-form-toolbar-button").Last().Click();
        Assert.Equal(1, cancelled);
        Assert.Equal(0, saved);
    }

    /// <summary>При смене выделенной строки редактор кадра удаляется. Отмена оставляет исходный снимок.</summary>
    [Fact]
    public async Task SwitchingPhotoDropsSelection()
    {
        var date = new DateTime(2026, 12, 1);
        await using var ctx = Context(
            Script.Rows(Script.Row(("Id", 42), ("Name", "Сотрудник"), ("MiniAllowed", true),
                ("MiniChangedAt", date), ("MiniChangedBy", 31))),
            Script.Rows(Script.Row(("Id", 9), ("Taken", date), ("ChangedAt", date)),
                Script.Row(("Id", 6), ("Taken", date.AddDays(-1)), ("ChangedAt", date))));
        var module = ctx.JSInterop.SetupModule("./js/photoCrop.js");
        module.Setup<bool>("start", _ => true).SetResult(true);
        module.SetupVoid("cancel", _ => true).SetVoidResult();
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/photos.aspx?id=42");
        var page = ctx.Render<Photos>();
        page.WaitForAssertion(() => Assert.Contains("Создать мини-фотографию", page.Markup));
        Assert.DoesNotContain("мини-фотография отсутствует", page.Markup);
        Assert.Contains("#31", page.Find("img[width='128']").GetAttribute("title"));
        page.Find(".users-photo-original button").Click();
        page.WaitForAssertion(() => Assert.Contains("Перетащите рамку", page.Markup));
        page.FindAll(".users-photo-original button").Last().Click();
        Assert.DoesNotContain("Перетащите рамку", page.Markup);
        page.Find(".users-photo-original button").Click();
        page.Find("a[href*='phId=6']").Click();
        Assert.DoesNotContain("Перетащите рамку", page.Markup);
        Assert.Contains("phId=6&", page.Find(".users-photo-frame img").GetAttribute("src"));
    }

    /// <summary>Ответ проверки первого файла не заменяет предпросмотр и результат второго.</summary>
    [Fact]
    public async Task EarlierPreflightCannotOverwriteNewFile()
    {
        await using var ctx = Context();
        var first = true;
        var delayed = ctx.JSInterop.Setup<PhotoChecks>("clayUsersFields.checkPhoto", _ => first);
        var page = ctx.Render<PhotoUploadForm>(p => p.Add(x => x.EmployeeId, 42));
        var input = page.FindComponent<InputFile>();
        var pending = Task.Run(() => input.UploadFiles(InputFileContent.CreateFromBinary(UsersPhotoTests.Jpeg(300, 400), "first.jpg")));
        page.WaitForAssertion(() => Assert.Single(delayed.Invocations));
        first = false;
        ctx.JSInterop.Setup<PhotoChecks>("clayUsersFields.checkPhoto", _ => true).SetResult(new PhotoChecks());
        var second = UsersPhotoTests.Jpeg(531, 709);
        input.UploadFiles(InputFileContent.CreateFromBinary(second, "second.jpg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("img")));
        await page.InvokeAsync(() => delayed.SetResult(new PhotoChecks(AdditionalInfo: "Ошибка первого файла")));
        await pending;
        Assert.DoesNotContain("Ошибка первого файла", page.Markup);
        Assert.Equal("data:image/jpeg;base64," + Convert.ToBase64String(second), page.Find("img").GetAttribute("src"));
    }

    private sealed class NestedNavigation : NavigationManager
    {
        public NestedNavigation(string path) => Initialize("https://test.local/Users/", "https://test.local/Users/" + path);
    }

    /// <summary>Прямая загрузка из /Users/ и переход к пропуску сохраняют базовый путь и тип ключа.</summary>
    [Fact]
    public async Task VirtualDirectoryKeepsEmployeeAndPhotoSeparate()
    {
        var date = new DateTime(2026, 12, 1);
        await using var ctx = Context(Script.Rows(Script.Row(("Id", 42), ("Name", "Пример"))),
            Script.Rows(Script.Row(("Id", 9), ("Taken", date), ("ChangedAt", date))));
        var nav = new NestedNavigation("photos.aspx?id=42&phId=9");
        ctx.Services.AddSingleton<NavigationManager>(nav);
        ctx.JSInterop.Setup<bool>("clayFormWindow.open", _ => true).SetResult(true);
        var page = ctx.Render<Photos>();
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".users-photo-frame img")));
        var src = page.Find(".users-photo-frame img").GetAttribute("src");
        Assert.StartsWith("https://test.local/Users/photo.ashx?phId=9&", nav.ToAbsoluteUri(src!).AbsoluteUri);
        Assert.DoesNotContain("Добавить", page.Markup);
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Печать пропуска").Click();
        var call = Assert.Single(ctx.JSInterop.Invocations["clayFormWindow.open"]);
        Assert.Equal("https://test.local/Users/usercard.ashx?uId=42", call.Arguments[0]);
    }

    /// <summary>Пропуск отдаётся только авторизованному сотруднику и с совместимыми HTTP-заголовками.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BadgeHttpContract(bool allowed)
    {
        using var handler = new ReportHandler();
        using var client = new HttpClient(handler);
        var report = new EmployeeBadgeReport(client, new ConfigurationManager
        {
            ["URI_report_srv"] = "https://example.test/Service.asmx",
            ["URI_styles"] = "https://example.test/Styles"
        });
        var context = new DefaultHttpContext { User = (await new Operator().GetAuthenticationStateAsync()).User };
        context.Request.QueryString = new QueryString("?uId=284&phId=99&cnt=3");
        var commands = new Queue<ScriptEntry>();
        commands.Enqueue(allowed ? Script.Rows(Script.Row(("КодСотрудника", 7))) : Script.Rows());
        if (allowed) commands.Enqueue(Script.Rows(Script.Row(("Id", 284))));
        using var db = new DbManager("Server=test", new FakeSqlErrorHandler(),
            () => new ScriptedConnection(commands, emulateEquipmentIdentity: false));
        var result = await EmployeeBadgeReport.HandleAsync(context, db, report, default);
        if (!allowed)
        {
            Assert.Equal(403, Assert.IsType<StatusCodeHttpResult>(result).StatusCode);
            Assert.Empty(handler.Requests);
            return;
        }
        Assert.Equal("application/octet-stream", Assert.IsType<FileContentHttpResult>(result).ContentType);
        Assert.Equal("inline; filename=Report_284.pdf", context.Response.Headers.ContentDisposition.ToString());
        Assert.Equal("КодСотрудника284en-us", handler.Requests[1].Value);
    }

    /// <summary>Без оригинала нет ни изображения, ни команд печати, даже если в БД осталась миниатюра.</summary>
    [Fact]
    public async Task OrphanMiniIsNotDisplayed()
    {
        await using var ctx = Context(Script.Rows(Script.Row(("Id", 42), ("Name", "Сотрудник"),
            ("MiniChangedAt", new DateTime(2026, 12, 1)))), Script.Rows());
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/photos.aspx?id=42");
        var page = ctx.Render<Photos>();
        page.WaitForAssertion(() => Assert.Contains("Нет фотографий", page.Markup));
        Assert.Empty(page.FindAll("img[src*='photo.ashx']"));
        Assert.DoesNotContain("Печать пропуска", page.Markup);
        Assert.DoesNotContain("Печать фотографий", page.Markup);
        Assert.Contains("Код фотографии", page.Markup);
        Assert.Contains("Дата фотографирования", page.Markup);
    }

    /// <summary>R12. Обновление не отменяет чтение выбранной фотографии до ввода даты.</summary>
    [Fact]
    public async Task RefreshDuringPhotoRead()
    {
        await using var ctx=Context();
        var check=ctx.JSInterop.Setup<PhotoChecks>("clayUsersFields.checkPhoto",_=>true);
        var page=ctx.Render<PhotoUploadForm>(p=>p.Add(x=>x.EmployeeId,42));
        var input=page.FindComponent<InputFile>();
        var pending=Task.Run(()=>input.UploadFiles(InputFileContent.CreateFromBinary(UsersPhotoTests.Jpeg(300,400),"first.jpg")));
        page.WaitForAssertion(()=>Assert.Single(check.Invocations));
        try
        {
            await page.InvokeAsync(()=>page.FindAll(".clay-form-toolbar-button").Single(x=>x.TextContent.Trim()=="Обновить").ClickAsync());
        }
        finally { check.SetResult(new PhotoChecks()); await pending; }
        page.WaitForElement("img");
        await page.InvokeAsync(()=>page.FindComponent<ClayDatePicker>().Instance.ValueChanged.InvokeAsync(new DateTime(2020,3,5)));
        page.WaitForAssertion(()=>Assert.False(page.FindAll(".clay-form-toolbar-button")[1].HasAttribute("disabled")));
    }

    /// <summary>Загрузка использует верхнюю панель редактора, пять условий и выбор файла перед датой.</summary>
    [Fact]
    public async Task ApplyRefreshesParentWithoutClosingEditor()
    {
        await using var ctx = Context(Script.Rows(Script.Row(("Id", 42), ("CanAdd", true),
            ("OriginalAllowed", true))), Script.NonQuery());
        ctx.JSInterop.Setup<PhotoChecks>("clayUsersFields.checkPhoto", _ => true).SetResult(new PhotoChecks());
        var applied = 0;
        var closed = 0;
        var page = ctx.Render<PhotoUploadForm>(p => p.Add(x => x.EmployeeId, 42)
            .Add(x => x.Applied, () => applied++).Add(x => x.Saved, () => closed++));
        const string toolbar = ".clay-entity-form-toolbar button.clay-form-toolbar-button";
        Assert.Equal(new[] { "OK", "Применить", "Обновить", "Отмена" },
            page.FindAll(toolbar).Select(b => b.TextContent.Trim()));
        Assert.Equal(5, page.FindAll(".users-photo-requirements li").Count);
        Assert.Equal("file", page.Find(".users-photo-upload input").GetAttribute("type"));
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(UsersPhotoTests.Jpeg(300, 400), "first.jpg"));
        await page.InvokeAsync(() => page.FindComponent<ClayDatePicker>().Instance.ValueChanged.InvokeAsync(new DateTime(2020, 3, 5)));
        page.WaitForAssertion(() => Assert.False(page.FindAll(toolbar)[1].HasAttribute("disabled")));
        page.FindAll(toolbar)[1].Click();
        page.WaitForAssertion(() => Assert.Equal(1, applied));
        Assert.Equal(0, closed);
        Assert.True(page.FindAll(toolbar)[1].HasAttribute("disabled"));
        Assert.Empty(page.FindAll("img"));
    }
}
