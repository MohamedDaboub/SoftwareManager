using Microsoft.Win32;

namespace Application.Scanner;

public sealed record StartupProgramItem
{
    public required string Name { get; init; }
    public required string Command { get; init; }
    public string? Publisher { get; init; }
    public required string Location { get; init; }
    public bool IsUserScope { get; init; }
}

/// <summary>
/// Détecte les programmes configurés pour démarrer automatiquement avec Windows.
/// </summary>
public static class StartupSoftwareScanner
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static IReadOnlyList<StartupProgramItem> ScanStartupItems()
    {
        var items = new List<StartupProgramItem>();

        // 1. HKCU Run
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (key != null)
            {
                foreach (var name in key.GetValueNames())
                {
                    var cmd = key.GetValue(name) as string;
                    if (!string.IsNullOrWhiteSpace(cmd))
                    {
                        items.Add(new StartupProgramItem
                        {
                            Name = name,
                            Command = cmd,
                            Location = "HKCU\\...\\Run",
                            IsUserScope = true
                        });
                    }
                }
            }
        }
        catch { }

        // 2. HKLM Run
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RunKeyPath);
            if (key != null)
            {
                foreach (var name in key.GetValueNames())
                {
                    var cmd = key.GetValue(name) as string;
                    if (!string.IsNullOrWhiteSpace(cmd))
                    {
                        items.Add(new StartupProgramItem
                        {
                            Name = name,
                            Command = cmd,
                            Location = "HKLM\\...\\Run",
                            IsUserScope = false
                        });
                    }
                }
            }
        }
        catch { }

        return items;
    }
}
