using System;
using System.IO;
using System.Text.RegularExpressions;
using MaterialDesignThemes.Wpf;
using Xunit;

namespace Application.Tests;

public class XamlPackIconValidationTests
{
    [Fact]
    public void AllPackIconKindsInXamlFiles_MustBeValidEnumValues()
    {
        // Traverse to src/Application.UI
        var currentDir = AppDomain.CurrentDomain.BaseDirectory;
        var srcDir = Path.GetFullPath(Path.Combine(currentDir, "..", "..", "..", "..", "..", "src", "Application.UI"));
        
        Assert.True(Directory.Exists(srcDir), $"Path does not exist: {srcDir}");

        var xamlFiles = Directory.GetFiles(srcDir, "*.xaml", SearchOption.AllDirectories);
        var regex = new Regex(@"<materialDesign:PackIcon[^>]*?Kind=""([^""]+)""", RegexOptions.Compiled);

        var invalidEntries = new System.Collections.Generic.List<string>();

        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            var matches = regex.Matches(content);
            foreach (Match match in matches)
            {
                var kindName = match.Groups[1].Value;
                if (!Enum.TryParse<PackIconKind>(kindName, out _))
                {
                    invalidEntries.Add($"{Path.GetFileName(file)}: '{kindName}' is not a valid PackIconKind");
                }
            }
        }

        Assert.Empty(invalidEntries);
    }
}
