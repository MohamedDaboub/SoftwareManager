using System.Collections.Concurrent;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Application.Core.Models;

namespace Application.UI.Services;

public interface IIconExtractorService
{
    ImageSource GetSoftwareIcon(InstalledSoftware software);
}

/// <summary>
/// Service d'extraction et de mise en cache mémoire des icônes réelles des applications Windows.
/// Recherche intelligente : DisplayIcon, raccourcis Menu Démarrer (.lnk), répertoires d'installation,
/// dossiers Program Files standard, et générateur d'avatars vectoriels stylisés en fallback (aucun carré vide).
/// </summary>
public sealed class IconExtractorService : IIconExtractorService
{
    private readonly ConcurrentDictionary<string, ImageSource> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource GetSoftwareIcon(InstalledSoftware software)
    {
        if (string.IsNullOrWhiteSpace(software.Id))
        {
            return CreateFallbackAvatar(software.Name, software.InstallationKind);
        }

        return _cache.GetOrAdd(software.Id, _ => ExtractIcon(software));
    }

    private static ImageSource ExtractIcon(InstalledSoftware s)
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

        // 2. Si un InstallLocation est valide sur disque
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

        // 3. Tenter d'extraire depuis le désinstalleur si c'est un .exe existant
        if (!string.IsNullOrWhiteSpace(s.UninstallString))
        {
            var uninstExe = ExtractExeFromCommand(s.UninstallString);
            if (!string.IsNullOrEmpty(uninstExe) && File.Exists(uninstExe))
            {
                var img = TryExtractFromFile(uninstExe);
                if (img != null) return img;
            }
        }

        // 4. Rechercher un raccourci dans le menu Démarrer (.lnk)
        var lnkPath = FindStartMenuShortcut(s.Name, s.Publisher);
        if (!string.IsNullOrEmpty(lnkPath) && File.Exists(lnkPath))
        {
            var img = TryExtractFromFile(lnkPath);
            if (img != null) return img;
        }

        // 5. Rechercher dans Program Files et Program Files (x86)
        var pfImg = SearchProgramFiles(s.Name, s.Publisher);
        if (pfImg != null) return pfImg;

        // 6. Fallback dynamique : avatar vectoriel moderne avec initiales et dégradé soigné
        return CreateFallbackAvatar(s.Name, s.InstallationKind);
    }

    private static string CleanIconPath(string rawPath)
    {
        var p = rawPath.Trim().Trim('"');
        var commaIdx = p.IndexOf(',');
        if (commaIdx > 0)
        {
            p = p[..commaIdx].Trim().Trim('"');
        }
        return p;
    }

    private static string? ExtractExeFromCommand(string raw)
    {
        var s = raw.Trim().Trim('"');
        var commaIdx = s.IndexOf(',');
        if (commaIdx > 0) s = s[..commaIdx].Trim().Trim('"');

        var exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            return s[..(exeIdx + 4)].Trim('"');
        }
        return null;
    }

    private static string? FindStartMenuShortcut(string softwareName, string? publisher)
    {
        var dirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs))
        };

        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                var lnkFiles = Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories);
                foreach (var lnk in lnkFiles)
                {
                    var fileTitle = Path.GetFileNameWithoutExtension(lnk);
                    if (fileTitle.Equals(softwareName, StringComparison.OrdinalIgnoreCase) ||
                        fileTitle.Contains(softwareName, StringComparison.OrdinalIgnoreCase))
                    {
                        return lnk;
                    }
                }
            }
            catch { }
        }

        return null;
    }

    private static ImageSource? SearchProgramFiles(string name, string? publisher)
    {
        var programRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        };

        foreach (var root in programRoots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

            // Essayer root\Publisher\Name\*.exe
            if (!string.IsNullOrWhiteSpace(publisher))
            {
                var path1 = Path.Combine(root, publisher, name);
                var img1 = TryFindExeInDir(path1);
                if (img1 != null) return img1;
            }

            // Essayer root\Name\*.exe
            var path2 = Path.Combine(root, name);
            var img2 = TryFindExeInDir(path2);
            if (img2 != null) return img2;
        }

        return null;
    }

    private static ImageSource? TryFindExeInDir(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        try
        {
            var exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
            foreach (var exe in exes)
            {
                // Ignorer les unins*.exe ou crashpad
                var fn = Path.GetFileName(exe);
                if (fn.StartsWith("unin", StringComparison.OrdinalIgnoreCase) || fn.Contains("crash", StringComparison.OrdinalIgnoreCase))
                    continue;

                var img = TryExtractFromFile(exe);
                if (img != null) return img;
            }
        }
        catch { }
        return null;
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

            if (ext == ".exe" || ext == ".dll" || ext == ".lnk")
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

    /// <summary>
    /// Génère un avatar vectoriel ultra-moderne avec les initiales et un dégradé élégant basé sur le nom.
    /// Garantit qu'aucun logiciel n'a de carré noir ou vide dans l'interface.
    /// </summary>
    public static ImageSource CreateFallbackAvatar(string name, InstallationKind kind)
    {
        string initials = GetInitials(name);
        var (color1, color2) = GetGradientColors(name);

        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var brush = new LinearGradientBrush(color1, color2, new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
            brush.Freeze();

            // Rectangle à coins arrondis (CornerRadius="5")
            dc.DrawRoundedRectangle(brush, null, new Rect(0, 0, 48, 48), 5, 5);

            // Initiales en blanc centré
            var typeface = new Typeface(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var formattedText = new FormattedText(
                initials,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                initials.Length > 2 ? 16 : 20,
                System.Windows.Media.Brushes.White,
                pixelsPerDip: 1.25);

            double textX = (48.0 - formattedText.Width) / 2.0;
            double textY = (48.0 - formattedText.Height) / 2.0;
            dc.DrawText(formattedText, new System.Windows.Point(textX, textY));
        }

        var drawingImage = new DrawingImage(group);
        drawingImage.Freeze();
        return drawingImage;
    }

    private static string GetInitials(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "APP";
        var parts = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[0].Length > 0 && parts[1].Length > 0)
        {
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
        }
        if (name.Length >= 2)
        {
            return name[..2].ToUpperInvariant();
        }
        return name.ToUpperInvariant();
    }

    private static (System.Windows.Media.Color, System.Windows.Media.Color) GetGradientColors(string name)
    {
        int hash = Math.Abs(name.GetHashCode());
        var palettes = new (string, string)[]
        {
            ("#1E3A8A", "#0284C7"), // Bleu Royal -> Cyan
            ("#581C87", "#9333EA"), // Violet Foncé -> Violet Vif
            ("#064E3B", "#0D9488"), // Émeraude -> Sarcelle
            ("#881337", "#E11D48"), // Rose Sombre -> Rouge Vif
            ("#78350F", "#EA580C"), // Ambre -> Orange
            ("#312E81", "#4F46E5"), // Indigo Profond -> Bleu Indigo
            ("#1E293B", "#475569"), // Ardoise -> Gris Anthracite
            ("#0F766E", "#14B8A6")  // Cyan Sombre -> Vert Menthe
        };

        var (hex1, hex2) = palettes[hash % palettes.Length];
        return (
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex1),
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex2)
        );
    }
}
