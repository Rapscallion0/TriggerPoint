using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace TriggerPoint.Tests;

public class XamlResourceIntegrityTests
{
    private static readonly Regex KeyDefinitionRegex = new(@"x:Key=""([^""]+)""", RegexOptions.Compiled);
    private static readonly Regex StaticResourceRegex = new(@"\{StaticResource\s+([^\}\s,]+)", RegexOptions.Compiled);

    private static string LocateUiRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            string uiDir = Path.Combine(dir, "src", "TriggerPoint.UI");
            if (File.Exists(Path.Combine(uiDir, "Theme", "ThemeResources.xaml")))
            {
                return uiDir;
            }
            dir = Path.GetDirectoryName(dir);
        }

        throw new DirectoryNotFoundException("Could not locate src/TriggerPoint.UI from test base directory.");
    }

    [Fact]
    public void AllXamlStaticResourceReferences_ExistInGlobalOrLocalResources()
    {
        string uiDir = LocateUiRoot();
        var globalKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (string relPath in new[] { Path.Combine("Theme", "ThemeResources.xaml"), "App.xaml" })
        {
            string fullPath = Path.Combine(uiDir, relPath);
            if (!File.Exists(fullPath)) continue;

            string content = File.ReadAllText(fullPath);
            foreach (Match match in KeyDefinitionRegex.Matches(content))
            {
                globalKeys.Add(match.Groups[1].Value);
            }
        }

        Assert.NotEmpty(globalKeys);

        var xamlFiles = Directory.EnumerateFiles(uiDir, "*.xaml", SearchOption.AllDirectories)
            .Where(path =>
                !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(xamlFiles);

        var missing = new List<string>();

        foreach (string file in xamlFiles)
        {
            string text = File.ReadAllText(file);
            var localKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in KeyDefinitionRegex.Matches(text))
            {
                localKeys.Add(match.Groups[1].Value);
            }

            foreach (Match match in StaticResourceRegex.Matches(text))
            {
                string key = match.Groups[1].Value;
                if (key.StartsWith("{x:Type", StringComparison.Ordinal)) continue;

                if (!globalKeys.Contains(key) && !localKeys.Contains(key))
                {
                    int lineNumber = text[..match.Index].Count(c => c == '\n') + 1;
                    string relativePath = Path.GetRelativePath(uiDir, file);
                    missing.Add($"{relativePath}:{lineNumber} -> StaticResource '{key}'");
                }
            }
        }

        Assert.True(missing.Count == 0, $"Undefined StaticResource references found:\n{string.Join("\n", missing)}");
    }
}
