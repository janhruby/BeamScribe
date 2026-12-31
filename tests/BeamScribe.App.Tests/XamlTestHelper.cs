using System.IO;
using System.Xml.Linq;

namespace BeamScribe.App.Tests;

internal static class XamlTestHelper
{
    public static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BeamScribe.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate BeamScribe repository root.");
    }

    public static string FindRepoFile(params string[] relativeParts)
    {
        string path = Path.Combine([FindRepoRoot(), .. relativeParts]);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Could not locate file '{path}'.", path);
        }
        return path;
    }

    public static XDocument LoadMergedDarkTheme() =>
        LoadMergedResourceDictionary(FindRepoFile("src", "BeamScribe.App", "Theme", "DarkTheme.xaml"));

    public static XDocument LoadMergedResourceDictionary(string filePath)
    {
        var mergedRoot = new XElement(WpfNs + "ResourceDictionary");
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AppendResourceDictionaryEntries(filePath, mergedRoot, visited);
        return new XDocument(mergedRoot);
    }

    public static IReadOnlyList<string> GetAllViewXamlPaths()
    {
        string appDir = Path.Combine(FindRepoRoot(), "src", "BeamScribe.App");
        var paths = new List<string> { Path.Combine(appDir, "MainWindow.xaml") };

        string viewsDir = Path.Combine(appDir, "Views");
        if (Directory.Exists(viewsDir))
        {
            paths.AddRange(Directory.GetFiles(viewsDir, "*.xaml", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        }

        return paths;
    }

    public static XDocument LoadShellAndMainWindowXaml()
    {
        string appDir = Path.Combine(FindRepoRoot(), "src", "BeamScribe.App");
        var mainDoc = XDocument.Load(Path.Combine(appDir, "MainWindow.xaml"));
        var combined = new XElement(mainDoc.Root!.Name, mainDoc.Root.Attributes(), mainDoc.Root.Elements());

        string shellDir = Path.Combine(appDir, "Views", "Shell");
        if (Directory.Exists(shellDir))
        {
            foreach (string file in Directory.GetFiles(shellDir, "*.xaml", SearchOption.TopDirectoryOnly)
                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var doc = XDocument.Load(file);
                if (doc.Root != null)
                {
                    combined.Add(doc.Root.Elements());
                }
            }
        }

        return new XDocument(combined);
    }

    private static void AppendResourceDictionaryEntries(string filePath, XElement targetRoot, HashSet<string> visited)
    {
        string fullPath = Path.GetFullPath(filePath);
        if (!visited.Add(fullPath)) return;

        var doc = XDocument.Load(fullPath);
        var root = doc.Root;
        if (root == null) return;

        string dir = Path.GetDirectoryName(fullPath)!;
        var merged = root.Element(WpfNs + "ResourceDictionary.MergedDictionaries");
        if (merged != null)
        {
            foreach (var rd in merged.Elements(WpfNs + "ResourceDictionary"))
            {
                string? source = rd.Attribute("Source")?.Value;
                if (!string.IsNullOrWhiteSpace(source))
                {
                    string childPath = Path.Combine(dir, source.Replace('/', Path.DirectorySeparatorChar));
                    AppendResourceDictionaryEntries(childPath, targetRoot, visited);
                }
            }
        }

        foreach (var el in root.Elements())
        {
            if (el.Name == WpfNs + "ResourceDictionary.MergedDictionaries") continue;
            targetRoot.Add(new XElement(el));
        }
    }
}
