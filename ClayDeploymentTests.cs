using Clayzor.Lib.Web.Controls.Assets;
using Clayzor.Lib.Web.Settings;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки общей конфигурации и выбора версии ресурсов без обращения к SQL и IIS.</summary>
public sealed class ClayDeploymentTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ClayDeployment-").FullName;

    /// <summary>Локальные параметры и последний поставщик важнее общих значений.</summary>
    [Fact]
    public void DeploymentBindsSharedConnectionsAndExplicitOverrides()
    {
        Write("Connections.config", """<connectionStrings><add name="DS_user" connectionString="local"/><add name="DS_doc" connectionString="remote"/></connectionStrings>""");
        Write("Settings.config", """<appSettings><add key="ClayDraft:Enabled" value="false"/><add key="Sql:CommandTimeout" value="42"/></appSettings>""");
        Write("URI.config", """<appSettings><add key="URI_user_form" value="https://example.org/Users/user"/></appSettings>""");
        Write("web.config", """<appSettings><add key="Sql:CommandTimeout" value="51"/></appSettings>""");
        var config = new ConfigurationBuilder().AddClayDeployment(_root, _root)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ClayGrid:Dynamic:ConnectionStringName"] = "DS_user" })
            .Build();
        Assert.Equal("local", config.BindClaySettings().ConnectionString);
        Assert.Equal("remote", config.RequireConnection("DS_doc"));
        Assert.Equal(51, config.BindClaySettings().CommandTimeout);
        Assert.False(config.BindClayDraftSettings().Enabled);
        Assert.Equal("https://example.org/Users/user", config["URI_user_form"]);
        Assert.Throws<InvalidOperationException>(() => config.RequireConnection("Missing"));
    }

    /// <summary>Проверяет активацию и откат версии, автономный режим и запрет выхода из каталога.</summary>
    [Fact]
    public void NewPageFollowsStylesPointer()
    {
        var config = new ConfigurationManager();
        Assert.Equal("_content/Clayzor", ClayAssetPath.Resolve(config));
        var file = Path.Combine(_root, "active");
        config["ClayStyles:ActiveFile"] = file;
        config["URI_styles"] = "https://example.org/Styles/";
        foreach (var version in new[] { "r01", "r02", "r01" })
        {
            File.WriteAllText(file, version);
            Assert.Equal($"https://example.org/Styles/Clayzor/releases/{version}", ClayAssetPath.Resolve(config));
        }
        File.WriteAllText(file, "../outside");
        Assert.Throws<InvalidDataException>(() => ClayAssetPath.Resolve(config));
    }

    private void Write(string name, string section) =>
        File.WriteAllText(Path.Combine(_root, name), $"<configuration>{section}</configuration>");

    /// <summary>Удаляет временные файлы текущего теста.</summary>
    public void Dispose() => Directory.Delete(_root, true);
}
