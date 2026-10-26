using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Application.Core.Models;

namespace Application.UI.Services;

public interface IIconExtractorService
{
    ImageSource? GetSoftwareIcon(InstalledSoftware software);
}

/// <summary>
/// Service d'extraction et de mise en cache mémoire des icônes réelles des applications Windows.
/// Utilise les icônes d'exécutables, fichiers .ico et chemins DisplayIcon enregistrés dans le registre.
/// </summary>
public sealed class IconExtractorService : IIconExtractorService
{
    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? GetSoftwareIcon(InstalledSoftware software)
    {
        if (string.IsNullOrWhiteSpace(software.Id)) return null;

        return _cache.GetOrAdd(software.Id, _ => ExtractIcon(software));
    }

    private static ImageSource? ExtractIcon(InstalledSoftware s)
    {
        // 1. Essayer DisplayIcon du registre
        if (!string.IsNullOrWhiteSpace(s.DisplayIcon))
        {
            var iconPath = CleanIconPath(s.DisplayIcon);
            if (File.Exists(iconPath))
            {
                var img = TryExtractFromFile(iconPath);
                if (img != null) return img;
            }
        }

        // 2. Si c'est une application portable avec InstallLocation
        if (!string.IsNullOrWhiteSpace(s.InstallLocation) && Directory.Exists(s.InstallLocation))
        {
            try
            {
                var exeFiles = Directory.GetFiles(s.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly);
                foreach (var exe in exeFiles)
                {
                    var img = TryExtractFromFile(exe);
                    if (img != null) return img;
                }
            }
            catch { }
        }

        return null;
    }

    private static string CleanIconPath(string rawPath)
    {
        var p = rawPath.Trim().Trim('"');
        // Si le chemin contient une virgule pour l'index de ressource (ex: "C:\App\app.exe,0")
        var commaIdx = p.IndexOf(',');
        if (commaIdx > 0)
        {
            p = p[..commaIdx].Trim().Trim('"');
        }
        return p;
    }

    private static ImageSource? TryExtractFromFile(string filePath)
    {
        try
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".ico")
            {
                using var stream = File.OpenRead(filePath);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }

            if (ext == ".exe" || ext == ".dll")
            {
                using var icon = Icon.ExtractAssociatedIcon(filePath);
                if (icon != null)
                {
                    var bmpSource = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    bmpSource.Freeze();
                    return bmpSource;
                }
            }
        }
        catch { }

        return null;
    }
}
