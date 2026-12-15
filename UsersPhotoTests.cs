using System.Security.Claims;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Kesco.App.Web.Users.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using SkiaSharp;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки обработчика фотографий C01 с управляемыми ответами БД.</summary>
public class UsersPhotoTests
{
    private static byte[] Portrait(SKColor color)
    {
        using var bitmap = new SKBitmap(300, 400);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static async Task<(IResult Result, HttpResponse Response, ScriptedConnection Sql)> RequestAsync(
        string query, byte[]? bytes, string? tag = null, bool group = false, bool allowed = true)
    {
        DapperColumnMapper.Initialize();
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "test")], "Windows"))
        };
        context.Request.QueryString = new QueryString(query);
        context.Request.PathBase = "/Users";
        if (tag != null) context.Request.Headers.IfNoneMatch = tag;
        var entries = new Queue<ScriptEntry>();
        entries.Enqueue(allowed ? Script.Rows(Script.Row(("КодСотрудника", 7))) : Script.Rows());
        entries.Enqueue(Script.Rows(Script.Row(("EmployeeId", 42), ("IsGroup", group),
            ("Bytes", (object?)bytes ?? DBNull.Value), ("Modified", new DateTime(2026, 12, 1)))));
        var sql = new ScriptedConnection(entries, emulateEquipmentIdentity: false);
        using var db = new DbManager("Server=test", new FakeSqlErrorHandler(), () => sql);
        var config = new ConfigurationManager { ["URI_styles"] = "https://example.org/Styles/" };
        var result = await EmployeePhotoEndpoint.HandleAsync(context, db, config, default);
        return (result, context.Response, sql);
    }

    /// <summary>Все комбинации ключей и размера, включая приоритет id.</summary>
    [Theory]
    [InlineData("?id=42&phId=9&w=128", true, false, 128)]
    [InlineData("?id=42&mini=1", true, true, 300)]
    [InlineData("?phId=9&w=300", false, false, 300)]
    [InlineData("?phId=9&mini=1&w=128", false, true, 128)]
    public async Task KeysAndSize(string query, bool employee, bool mini, int width)
    {
        var (result, response, sql) = await RequestAsync(query, Portrait(SKColors.Red));
        var file = Assert.IsType<FileContentHttpResult>(result);
        Assert.Equal("image/jpeg", file.ContentType);
        using var image = SKBitmap.Decode(file.FileContents.ToArray());
        Assert.Equal(width, image.Width);
        Assert.Equal(width * 400 / 300, image.Height);
        Assert.Equal(employee ? 42 : 9, sql.ParameterLog.Last()[employee ? "EmployeeId" : "PhotoId"]);
        Assert.Equal(mini, sql.ParameterLog.Last()["Mini"]);
        Assert.Contains("private", response.Headers.CacheControl.ToString());
        Assert.NotEmpty(response.Headers.LastModified.ToString());
    }

    /// <summary>Проверка прав опережает 304, смена содержимого, режима или ширины сбрасывает кеш.</summary>
    [Fact]
    public async Task ConditionalRequestChecksIdentity()
    {
        var red = Portrait(SKColors.Red);
        var tag = (await RequestAsync("?id=42&mini=1", red)).Response.Headers.ETag.ToString();
        Assert.NotEmpty(tag);
        var same = await RequestAsync("?id=42&mini=1&dt=2", red, tag);
        Assert.Equal(304, Assert.IsType<StatusCodeHttpResult>(same.Result).StatusCode);
        var denied = await RequestAsync("?id=42&mini=1", red, tag, allowed: false);
        Assert.Equal(403, Assert.IsType<StatusCodeHttpResult>(denied.Result).StatusCode);
        Assert.Single(denied.Sql.CommandLog);
        Assert.IsType<FileContentHttpResult>((await RequestAsync("?id=42&mini=1", Portrait(SKColors.Blue), tag)).Result);
        Assert.IsType<FileContentHttpResult>((await RequestAsync("?id=42&mini=1&w=128", red, tag)).Result);
        Assert.IsType<FileContentHttpResult>((await RequestAsync("?id=42", red, tag)).Result);
    }

    /// <summary>Раздельные заглушки при отсутствии данных и ошибочном изображении.</summary>
    [Theory]
    [InlineData("", false, false, "AlfNoPhoto.jpg")]
    [InlineData("?id=bad&phId=1", false, false, "AlfNoPhoto.jpg")]
    [InlineData("?id=42", true, false, "CommonEmployeeNoPhoto.jpg")]
    [InlineData("?id=42", false, false, "AlfNoPhoto.jpg")]
    [InlineData("?id=42&mini=1", true, false, "Empty.gif")]
    [InlineData("?phId=9", false, true, "AlfNoPhoto.jpg")]
    [InlineData("?id=42&w=999999", false, true, "AlfNoPhoto.jpg")]
    public async Task Placeholders(string query, bool group, bool damaged, string file)
    {
        var (result, _, _) = await RequestAsync(query, damaged ? [1, 2, 3] : null, group: group);
        Assert.Equal("https://example.org/Styles/" + file, Assert.IsType<RedirectHttpResult>(result).Url);
    }

    internal static byte[] Jpeg(int width, int height, int dpi = 300)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Red);
        using var paint = new SKPaint { Color = SKColors.Blue };
        canvas.DrawRect(0, 0, width / 2, height / 2, paint);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var bytes = data.ToArray();
        bytes[13] = 1;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(14), (ushort)dpi);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(16), 300);
        return bytes;
    }

    /// <summary>Ограничение V4 применяется к фактическому размеру и обеим осям.</summary>
    [Theory]
    [InlineData(65535, true)]
    [InlineData(65536, true)]
    [InlineData(65537, false)]
    public void ValidatePhoto(int length, bool valid)
    {
        var today = new DateTime(2026, 12, 15);
        var bytes = Jpeg(531, 709);
        Array.Resize(ref bytes, length);
        Assert.Equal(valid, PhotoUpload.Validate(bytes, today, today, false).Valid);
        Assert.Equal(valid, PhotoUpload.Validate(bytes, null, today, true).Valid);
        Assert.NotNull(PhotoUpload.Validate(bytes, null, today, false).Date);
        Assert.NotNull(PhotoUpload.Validate(bytes, today.AddDays(1), today, false).Date);
        Assert.True(PhotoUpload.Validate(Jpeg(300, 400), today.AddDays(-1), today, false).Valid);
        Assert.NotNull(PhotoUpload.Validate(Jpeg(300, 400, 299), today, today, false).Resolution);
        Assert.NotNull(PhotoUpload.Validate(Jpeg(300, 300), today, today, false).Resolution);
        Assert.NotNull(PhotoUpload.Validate([1, 2, 3], today, today, false).AdditionalInfo);
    }

    /// <summary>Одинаковое выделение при разных масштабах и контроль результата.</summary>
    [Fact]
    public void SquareCrop()
    {
        var original = Jpeg(600, 800);
        var mini = new EmployeePhotoCrop(300, 400, 20, 20, 100).Create(original);
        Assert.Equal(mini, new EmployeePhotoCrop(150, 200, 10, 10, 50).Create(original));
        using var image = SKBitmap.Decode(mini);
        Assert.Equal(128, image.Width);
        Assert.Equal(128, image.Height);
        Assert.True(image.GetPixel(64, 64).Blue > 200);
        Assert.Equal(new byte[] { 1, 1, 44, 1, 44 }, mini[13..18]);
        Assert.Throws<InvalidDataException>(() => new EmployeePhotoCrop(300, 400, 250, 0, 100).Create(original));
        Assert.Throws<InvalidDataException>(() => new EmployeePhotoCrop(300, 0, 0, 0, 10).Create(original));
    }

    /// <summary>Отчёт получает фактически выбранную фотографию и независимый код сотрудника.</summary>
    [Theory]
    [InlineData("Photo3x4Color", 1)]
    [InlineData("Photo45x6Color", 7)]
    public void PrintSelection(string format, int count)
    {
        var url = Kesco.App.Web.Users.Components.Pages.PhotoPrintDialog.ReportUrl(
            "https://example.org/reports", format, 284, 92, count, new DateTime(2026, 12, 15, 15, 1, 2));
        Assert.Equal($"https://example.org/reports?/INVENTORY/{format}&rc:parameters=false&rs:ClearSession=true&Id=284&phId=92&cnt={count}&DT=20261215150102", url);
    }

    /// <summary>Commit передаёт исходные байты, дату и целевой ключ один раз. Отказ не вызывает процедуру.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task OriginalCommitRequiresBothChecks(bool allowed, bool hasDate)
    {
        DapperColumnMapper.Initialize();
        var commands = new Queue<ScriptEntry>();
        if (hasDate)
        {
            commands.Enqueue(Script.Rows(Script.Row(("КодСотрудника", 7))));
            commands.Enqueue(Script.Rows(Script.Row(("Id", 42), ("CanAdd", true), ("OriginalAllowed", allowed))));
            if (allowed) commands.Enqueue(Script.NonQuery());
        }
        var sql = new ScriptedConnection(commands, emulateEquipmentIdentity: false);
        using var db = new DbManager("Server=test", new FakeSqlErrorHandler(), () => sql);
        var bytes = Jpeg(300, 400);
        DateTime? taken = hasDate ? new DateTime(2020, 3, 5) : null;
        Task<PhotoChecks> Commit() => PhotoUpload.CommitAsync(db, "operator", 42, bytes, taken, TimeProvider.System);
        if (!allowed) await Assert.ThrowsAsync<UnauthorizedAccessException>(Commit);
        else Assert.Equal(hasDate, (await Commit()).Valid);
        Assert.Empty(commands);
        Assert.Equal(allowed && hasDate ? 1 : 0, sql.CommandLog.Count(q => q == "dbo.sp_ФотографииСотрудников_Ins"));
        if (allowed && hasDate)
        {
            Assert.Equal(42, sql.ParameterLog.Last()["КодСотрудника"]);
            Assert.Equal(taken, sql.ParameterLog.Last()["ДатаФотографирования"]);
            Assert.Equal(bytes, Assert.IsType<byte[]>(sql.ParameterLog.Last()["Фотография"]));
        }
    }

    /// <summary>Подмена расширения и некорректные данные не проходят как JPEG.</summary>
    [Fact]
    public void NonJpegAndGrayscaleAreRejected()
    {
        var today = new DateTime(2026, 12, 15);
        using var gray = new SKBitmap(300, 400, SKColorType.Gray8, SKAlphaType.Opaque);
        gray.Erase(SKColors.Gray);
        using var jpeg = gray.Encode(SKEncodedImageFormat.Jpeg, 90);
        var errors = PhotoUpload.Validate(jpeg.ToArray(), today.AddDays(1), today, false);
        Assert.NotNull(errors.Date);
        Assert.NotNull(errors.PixelFormat);
        Assert.NotNull(errors.Resolution);
        using var png = gray.Encode(SKEncodedImageFormat.Png, 90);
        Assert.Equal("Формат не JPEG!", PhotoUpload.Validate(png.ToArray(), today, today, false).Format);
    }
}
