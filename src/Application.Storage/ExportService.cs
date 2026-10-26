using System.Text;
using System.Text.Json;
using Application.Core.Models;

namespace Application.Storage;

public static class ExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static async Task ExportJsonAsync(IEnumerable<InstalledSoftware> items, string filePath, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(items, JsonOptions);
        await File.WriteAllTextAsync(filePath, json, Encoding.UTF8, ct);
    }

    public static async Task ExportCsvAsync(IEnumerable<InstalledSoftware> items, string filePath, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        // En-tête CSV
        sb.AppendLine("ID;Nom;Éditeur;Version;Date d'installation;Architecture;Taille déclarée (octets);Taille mesurée (octets);Type d'installation;Emplacement;Source;Désinstallation disponible;Composant système");

        foreach (var item in items)
        {
            sb.Append(EscapeCsv(item.Id)).Append(';')
              .Append(EscapeCsv(item.Name)).Append(';')
              .Append(EscapeCsv(item.Publisher)).Append(';')
              .Append(EscapeCsv(item.DisplayVersion)).Append(';')
              .Append(item.InstallDate?.ToString("yyyy-MM-dd") ?? "").Append(';')
              .Append(item.Architecture.ToString()).Append(';')
              .Append(item.DeclaredSizeBytes?.ToString() ?? "").Append(';')
              .Append(item.MeasuredSizeBytes?.ToString() ?? "").Append(';')
              .Append(item.InstallationKind.ToString()).Append(';')
              .Append(EscapeCsv(item.InstallLocation)).Append(';')
              .Append(EscapeCsv(item.Source)).Append(';')
              .Append(item.HasUninstaller ? "Oui" : "Non").Append(';')
              .Append(item.IsSystemComponent ? "Oui" : "Non")
              .AppendLine();
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), Encoding.UTF8, ct);
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(';') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }
}
