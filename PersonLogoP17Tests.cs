using System.Security.Claims;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Kesco.App.Web.Persons.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SkiaSharp;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки P17: владелец, последняя фотография, GIF, размеры и приватный условный кэш.</summary>
public sealed class PersonLogoP17Tests
{
    /// <summary>P17-A: высота определяет пропорции, ETag зависит от обеих размерностей и фотографии, 304 только после доступа.</summary>
    [Fact]
    public async Task ConditionalGifUsesCurrentPhotoAndBothDimensions()
    {
        var first = await RequestAsync("?id=7&w=300&h=100", Gif(Color.Red));
        var file = Assert.IsType<FileContentHttpResult>(first.Result);
        Assert.Equal("image/gif", file.ContentType);
        using var image = SKBitmap.Decode(file.FileContents.ToArray());
        Assert.Equal(75, image.Width);
        Assert.Equal(100, image.Height);
        Assert.Contains("private", first.Response.Headers.CacheControl.ToString());
        var tag = first.Response.Headers.ETag.ToString();
        Assert.Contains("w300", tag, StringComparison.Ordinal);
        Assert.Contains("h100", tag, StringComparison.Ordinal);

        var same = await RequestAsync("?id=7&w=300&h=100", Gif(Color.Red), tag);
        Assert.Equal(304, Assert.IsType<StatusCodeHttpResult>(same.Result).StatusCode);
        var otherHeight = await RequestAsync("?id=7&w=300&h=200", Gif(Color.Red), tag);
        Assert.IsType<FileContentHttpResult>(otherHeight.Result);
        var otherPhoto = await RequestAsync("?id=7&w=300&h=100", Gif(Color.Blue), tag);
        Assert.IsType<FileContentHttpResult>(otherPhoto.Result);
        var denied = await RequestAsync("?id=7&w=300&h=100", Gif(Color.Red), tag, allowed: false);
        Assert.Equal("https://example.org/Styles/AlfNoPhoto.jpg", Assert.IsType<RedirectHttpResult>(denied.Result).Url);
    }

    /// <summary>P17-A/B: phId и id пересекаются, последняя запись выбирается по дате, повреждение и отсутствие дают заглушку.</summary>
    [Theory]
    [InlineData("?phId=9&id=7&w=100", true, true)]
    [InlineData("?phId=8", true, false)]
    [InlineData("?phId=9", false, false)]
    public async Task PhotoOwnerAndPresenceAreChecked(string query, bool allowed, bool found)
    {
        var result = await RequestAsync(query, Gif(Color.Green), allowed: allowed, photoId: 9);
        if (found)
        {
            var file = Assert.IsType<FileContentHttpResult>(result.Result);
            using var image = SKBitmap.Decode(file.FileContents.ToArray());
            Assert.Equal(100, image.Width);
            Assert.Equal(133, image.Height);
            var logotypeQuery = result.Sql.CommandLog.IndexOf(SQLQueries.SELECT_PersonLogotypeEntry);
            Assert.Equal(9, result.Sql.ParameterLog[logotypeQuery]["PhotoId"]);
            Assert.Equal(7, result.Sql.ParameterLog[logotypeQuery]["PersonId"]);
        }
        else Assert.Equal("https://example.org/Styles/AlfNoPhoto.jpg", Assert.IsType<RedirectHttpResult>(result.Result).Url);
        var damaged = await RequestAsync("?phId=9", [1, 2, 3], photoId: 9);
        Assert.IsType<RedirectHttpResult>(damaged.Result);
        var missing = await RequestAsync("?phId=9", null, photoId: 9);
        Assert.IsType<RedirectHttpResult>(missing.Result);
    }

    /// <summary>P17-A/B: сегмент маршрута используется как id без query.</summary>
    [Fact]
    public async Task RouteIdWorksWithoutQuery()
    {
        var result = await RequestAsync("", Gif(Color.Red), routePersonId: 7);
        Assert.IsType<FileContentHttpResult>(result.Result);
    }

    private static async Task<(IResult Result, HttpResponse Response, ScriptedConnection Sql)> RequestAsync(
        string query, byte[]? bytes, string? tag = null, bool allowed = true, int photoId = 0, int? routePersonId = null)
    {
        DapperColumnMapper.Initialize();
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "test")], "Windows"))
        };
        context.Request.QueryString = new QueryString(query);
        if (routePersonId.HasValue) context.Request.RouteValues["id"] = routePersonId.Value;
        if (tag is not null) context.Request.Headers.IfNoneMatch = tag;
        var modified = new DateTime(2026, 12, 1);
        var sql = new ScriptedConnection(new(), false)
        {
            Respond = command =>
            {
                if (command.CommandText == SQLQueries.SELECT_PersonLogotypeEntry)
                {
                    var requestedPhoto = Convert.ToInt32(command.Parameters.Cast<System.Data.Common.DbParameter>()
                        .Single(parameter => parameter.ParameterName == "PhotoId").Value is DBNull ? 0 :
                        command.Parameters.Cast<System.Data.Common.DbParameter>().Single(parameter => parameter.ParameterName == "PhotoId").Value);
                    return bytes is not null && (requestedPhoto == 0 || requestedPhoto == photoId)
                        ? Script.Rows(Script.Row(("PersonId", 7), ("PhotoId", photoId == 0 ? 9 : photoId),
                            ("Bytes", bytes), ("ChangedAt", modified)))
                        : Script.Rows();
                }
                if (command.CommandText == SQLQueries.SELECT_PersonAccessSnapshot)
                    return Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", allowed ? 1 : 0), ("Verified", true)));
                return Script.Rows();
            }
        };
        using var db = new DbManager("Server=fixture", null, () => sql);
        var config = new ConfigurationManager { ["URI_styles"] = "https://example.org/Styles/" };
        var result = await PersonLogoEndpoint.HandleAsync(context, db, config, default);
        return (result, context.Response, sql);
    }

    private static byte[] Gif(Color color)
    {
        using var image = new Image<Rgba32>(300, 400);
        image.Mutate(operation => operation.BackgroundColor(color));
        using var output = new MemoryStream();
        image.SaveAsGif(output);
        return output.ToArray();
    }

    /// <summary>Лишнее противоречивое значение id не заменяется маршрутом.</summary>
    [Theory]
    [InlineData("?id=bad")]
    [InlineData("?id=7&id=8")]
    public async Task Pe061InvalidOwner(string query)
    {
        var response = await RequestAsync(query, Gif(Color.Red), routePersonId: 7);
        Assert.Empty(response.Sql.CommandLog);
        var invalidRoute = await RequestAsync("?id=7", Gif(Color.Red), routePersonId: 0);
        Assert.Empty(invalidRoute.Sql.CommandLog);
        Assert.Null(response.Response.Headers.ETag.FirstOrDefault());
    }
}
