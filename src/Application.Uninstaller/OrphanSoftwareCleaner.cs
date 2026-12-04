using System.Diagnostics;
using System.IO;
using System.Security;
using Application.Core.Models;
using Microsoft.Win32;

namespace Application.Uninstaller;

public interface IOrphanSoftwareCleaner
{
    Task<bool> CleanOrphanSoftwareAsync(InstalledSoftware software, CancellationToken ct = default);
}

/// <summary>
/// Service de nettoyage et de suppression forcée des entrées logicielles orphelines du registre Windows.
/// Utilisé lorsqu'une application ou un jeu a été supprimé manuellement, qu'un disque externe (ex: D:\) n'est plus branché,
/// ou que le désinstalleur officiel est introuvable.
/// </summary>
public sealed class OrphanSoftwareCleaner : IOrphanSoftwareCleaner
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public async Task<bool> CleanOrphanSoftwareAsync(InstalledSoftware software, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (software.IsSystemComponent)
            return false;

        bool registryCleaned = await CleanRegistryKeyAsync(software, ct).ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();
        // Nettoyage des raccourcis résiduels dans le menu Démarrer
        CleanStartMenuShortcuts(software.Name, software.Publisher);

        return registryCleaned;
    }

    private static async Task<bool> CleanRegistryKeyAsync(InstalledSoftware s, CancellationToken ct)
    {
        // Format strict attendu : "HKLM-32:<subKey>", "HKLM-64:<subKey>", "HKCU-32:<subKey>", "HKCU-64:<subKey>"
        if (string.IsNullOrWhiteSpace(s.Id)) return false;

        string id = s.Id.Trim();
        int colonIdx = id.IndexOf(':');
        if (colonIdx <= 0) return false;

        string label = id[..colonIdx].Trim();
        string subKeyName = id[(colonIdx + 1)..].Trim();

        if (!label.Equals("HKLM-64", StringComparison.OrdinalIgnoreCase) &&
            !label.Equals("HKLM-32", StringComparison.OrdinalIgnoreCase) &&
            !label.Equals("HKCU-64", StringComparison.OrdinalIgnoreCase) &&
            !label.Equals("HKCU-32", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Refuser une sous-clé vide, un chemin relatif (..) ou multi-segments pour ne jamais viser la clé racine Uninstall
        if (string.IsNullOrWhiteSpace(subKeyName) ||
            subKeyName.Contains('\\') ||
            subKeyName.Contains('/') ||
            subKeyName is "." or "..")
        {
            return false;
        }

        var hive = label.StartsWith("HKCU", StringComparison.OrdinalIgnoreCase)
            ? RegistryHive.CurrentUser
            : RegistryHive.LocalMachine;

        var view = label.EndsWith("-32", StringComparison.OrdinalIgnoreCase)
            ? RegistryView.Registry32
            : RegistryView.Registry64;

        // 1. Tenter la suppression directe via les API .NET RegistryKey
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var rootKey = baseKey.OpenSubKey(UninstallPath, writable: true);
            if (rootKey == null)
                return false;

            using var target = rootKey.OpenSubKey(subKeyName);
            if (target == null)
                return false;

            target.Dispose();
            rootKey.DeleteSubKeyTree(subKeyName, throwOnMissingSubKey: false);
            return true;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            // Droits administrateurs requis pour HKLM : délégation via reg.exe avec UAC
            return await DeleteRegistryViaRegExeAsync(hive, view, subKeyName, ct).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> DeleteRegistryViaRegExeAsync(RegistryHive hive, RegistryView view, string subKeyName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string rootStr = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";
        string fullRegPath = view == RegistryView.Registry32
            ? $@"{rootStr}\Software\Wow6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{subKeyName}"
            : $@"{rootStr}\Software\Microsoft\Windows\CurrentVersion\Uninstall\{subKeyName}";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "reg.exe",
                Arguments = $"delete \"{fullRegPath}\" /f",
                UseShellExecute = true,
                Verb = "runas", // Déclenche le prompt UAC Windows
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(psi);
            if (process == null) return false;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(10000);
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                return process.ExitCode == 0;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return false;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private static void CleanStartMenuShortcuts(string softwareName, string? publisher)
    {
        var dirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs))
        };

        foreach (var baseDir in dirs)
        {
            if (!Directory.Exists(baseDir)) continue;
            try
            {
                // Chercher un dossier dédié au jeu / logiciel dans le menu Démarrer
                var subDirs = Directory.GetDirectories(baseDir);
                foreach (var d in subDirs)
                {
                    var dirName = Path.GetFileName(d);
                    if (dirName.Equals(softwareName, StringComparison.OrdinalIgnoreCase))
                    {
                        try { Directory.Delete(d, recursive: true); } catch { }
                    }
                    else if (!string.IsNullOrEmpty(publisher) && dirName.Equals(publisher, StringComparison.OrdinalIgnoreCase))
                    {
                        // Dans le dossier éditeur, vérifier si un sous-dossier correspond au logiciel
                        try
                        {
                            var pubSubDirs = Directory.GetDirectories(d);
                            foreach (var psd in pubSubDirs)
                            {
                                if (Path.GetFileName(psd).Equals(softwareName, StringComparison.OrdinalIgnoreCase))
                                {
                                    Directory.Delete(psd, recursive: true);
                                }
                            }
                        }
                        catch { }
                    }
                }

                // Chercher les raccourcis .lnk isolés
                var lnkFiles = Directory.GetFiles(baseDir, "*.lnk", SearchOption.TopDirectoryOnly);
                foreach (var lnk in lnkFiles)
                {
                    var fileName = Path.GetFileNameWithoutExtension(lnk);
                    if (fileName.Equals(softwareName, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(lnk); } catch { }
                    }
                }
            }
            catch { }
        }
    }
}
