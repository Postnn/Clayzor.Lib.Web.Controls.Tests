namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверка области видимости постоянно показанного меню выбранного узла.</summary>
public sealed class ClayTreeSelectedMenuStyleTests
{
    [Fact]
    public void SelectedMenu_DoesNotIncludeDescendantNodes()
    {
        var root = FindRoot();
        var css = File.ReadAllText(Path.Combine(root, "src", "Clayzor.Lib.Web.Controls", "wwwroot", "css", "clay.css"));

        Assert.Contains(".clay-tree-node--selected > .clay-tree-node-row .clay-tree-node-menu", css);
        Assert.DoesNotContain(".clay-tree-node--selected .clay-tree-node-menu {", css);
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Clayzor.sln")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Clayzor.sln");
    }
}
