using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Application.Core.Models;
using Application.Core.Services;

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

        // BOM UTF-8 pour ouverture correcte dans Microsoft Excel
        var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        await File.WriteAllTextAsync(filePath, sb.ToString(), utf8Bom, ct);
    }

    public static string FormatSize(long bytes)
    {
        string[] units = { "o", "Ko", "Mo", "Go", "To" };
        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }
        return $"{size:0.##} {units[unitIndex]}";
    }

    public static async Task GenerateHtmlAuditReportAsync(
        IEnumerable<InstalledSoftware> items,
        IEnumerable<UninstallLogRecord>? logs,
        string machineName,
        string osDescription,
        string filePath,
        CancellationToken ct = default)
    {
        var list = items.ToList();
        var logsList = logs?.OrderByDescending(l => l.Timestamp).ToList() ?? new List<UninstallLogRecord>();

        long totalBytes = NtfsDiskMetrics.ConsolidateSoftwareTotalBytes(list);
        int devToolsCount = list.Count(s => s.DevTool != DevToolKind.None || s.InstallationKind == InstallationKind.DevTool);
        int systemAppsCount = list.Count(s => s.IsSystemComponent);
        int updatesCount = list.Count(s => s.HasUpdate == true);
        var orphanIds = list.Where(s => s.IsOrphanEntry).Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int orphansCount = orphanIds.Count;
        int unknownSizeCount = list.Count(s => s.EstimatedSizeBytes == null);

        var top10 = list.Where(s => (s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes ?? 0) > 0)
                        .OrderByDescending(s => s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes ?? 0)
                        .Take(10)
                        .ToList();
        long maxTopSize = top10.Count > 0 ? (top10[0].TotalEstimatedSpaceBytes ?? top10[0].EstimatedSizeBytes ?? 1) : 1;

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"fr\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"UTF-8\">");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">");
        sb.AppendLine($"  <title>Rapport d'Audit Logiciel — {EscapeHtml(machineName)} — SoftwareManager</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine(@"
    :root {
      --bg: #0d1117;
      --card-bg: #161b22;
      --card-border: #30363d;
      --text: #c9d1d9;
      --text-bold: #f0f6fc;
      --text-muted: #8b949e;
      --accent: #3b82f6;
      --accent-hover: #2563eb;
      --success: #10b981;
      --warning: #f59e0b;
      --danger: #ef4444;
      --badge-bg: #1f293d;
    }
    * { box-sizing: border-box; margin: 0; padding: 0; }
    body {
      font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif;
      background: var(--bg);
      color: var(--text);
      line-height: 1.5;
      padding: 24px;
    }
    .container { max-width: 1200px; margin: 0 auto; }
    header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding-bottom: 20px;
      border-bottom: 1px solid var(--card-border);
      margin-bottom: 24px;
    }
    .header-title { display: flex; align-items: center; gap: 14px; }
    .logo-badge {
      width: 48px; height: 48px; border-radius: 10px;
      background: linear-gradient(135deg, #1e3a8a, #3b82f6);
      display: flex; align-items: center; justify-content: center;
      font-size: 24px; box-shadow: 0 4px 12px rgba(59, 130, 246, 0.3);
    }
    h1 { font-size: 22px; color: var(--text-bold); font-weight: 700; }
    .meta-sub { font-size: 13px; color: var(--text-muted); margin-top: 2px; }
    .btn-print {
      background: var(--accent);
      color: white;
      border: none;
      padding: 10px 18px;
      border-radius: 6px;
      font-size: 13px;
      font-weight: 600;
      cursor: pointer;
      transition: background 0.2s;
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .btn-print:hover { background: var(--accent-hover); }
    .kpi-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
      gap: 16px;
      margin-bottom: 28px;
    }
    .kpi-card {
      background: var(--card-bg);
      border: 1px solid var(--card-border);
      border-radius: 8px;
      padding: 16px;
      position: relative;
    }
    .kpi-val { font-size: 24px; font-weight: 700; color: var(--text-bold); }
    .kpi-val.highlight { color: #60a5fa; }
    .kpi-val.success { color: var(--success); }
    .kpi-val.warning { color: var(--warning); }
    .kpi-lbl { font-size: 12px; color: var(--text-muted); margin-top: 4px; font-weight: 500; }
    
    .section-card {
      background: var(--card-bg);
      border: 1px solid var(--card-border);
      border-radius: 8px;
      padding: 20px;
      margin-bottom: 28px;
    }
    .section-title {
      font-size: 16px;
      color: var(--text-bold);
      font-weight: 600;
      margin-bottom: 16px;
      display: flex;
      align-items: center;
      gap: 8px;
    }

    /* Top 10 barres */
    .bar-row { margin-bottom: 12px; }
    .bar-header { display: flex; justify-content: space-between; font-size: 13px; margin-bottom: 4px; }
    .bar-name { font-weight: 600; color: var(--text-bold); }
    .bar-size { color: var(--success); font-weight: 600; }
    .bar-track {
      background: #21262d;
      border-radius: 4px;
      height: 8px;
      overflow: hidden;
    }
    .bar-fill {
      background: linear-gradient(90deg, #2563eb, #38bdf8);
      height: 100%;
      border-radius: 4px;
    }

    /* Toolbar recherche */
    .table-toolbar {
      display: flex;
      gap: 12px;
      margin-bottom: 16px;
      align-items: center;
    }
    .search-input {
      flex: 1;
      background: #0d1117;
      border: 1px solid var(--card-border);
      border-radius: 6px;
      padding: 9px 14px;
      color: var(--text);
      font-size: 13px;
    }
    .search-input:focus { outline: none; border-color: var(--accent); }

    /* Tableau */
    table {
      width: 100%;
      border-collapse: collapse;
      font-size: 13px;
    }
    th {
      text-align: left;
      padding: 10px 12px;
      background: #0d1117;
      color: var(--text-muted);
      border-bottom: 1px solid var(--card-border);
      font-weight: 600;
      position: sticky;
      top: 0;
    }
    td {
      padding: 10px 12px;
      border-bottom: 1px solid #21262d;
      vertical-align: middle;
    }
    tr:hover td { background: #1c2128; }
    .badge {
      display: inline-block;
      padding: 2px 8px;
      border-radius: 4px;
      font-size: 11px;
      font-weight: 600;
    }
    .badge-win32 { background: #1e293b; color: #94a3b8; }
    .badge-dev { background: #2e1065; color: #c084fc; }
    .badge-appx { background: #143047; color: #38bdf8; }
    .badge-update { background: #064e3b; color: #34d399; }
    .badge-orphan { background: #451a03; color: #fbbf24; }
    .badge-size { color: var(--success); font-weight: 600; }

    footer {
      text-align: center;
      font-size: 12px;
      color: var(--text-muted);
      padding: 20px 0;
      border-top: 1px solid var(--card-border);
      margin-top: 32px;
    }

    @media print {
      body { background: white; color: black; padding: 10px; }
      .btn-print, .table-toolbar { display: none !important; }
      .section-card, .kpi-card { border: 1px solid #ccc; background: white; color: black; }
      .kpi-val, h1, .section-title, .bar-name { color: black !important; }
      th { background: #f3f4f6; color: black; }
      td { border-bottom: 1px solid #ddd; color: black; }
      .bar-track { background: #e5e7eb; }
      .bar-fill { background: #2563eb; }
      tr { page-break-inside: avoid; }
    }
");
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<div class=\"container\">");

        // Header
        sb.AppendLine("  <header>");
        sb.AppendLine("    <div class=\"header-title\">");
        sb.AppendLine("      <div class=\"logo-badge\">⚡</div>");
        sb.AppendLine("      <div>");
        sb.AppendLine("        <h1>Rapport d'Audit Système & Logiciels</h1>");
        sb.AppendLine($"        <div class=\"meta-sub\">Poste : <strong>{EscapeHtml(machineName)}</strong> • Système : {EscapeHtml(osDescription)} • Généré le {DateTime.Now:dd/MM/yyyy à HH:mm:ss}</div>");
        sb.AppendLine("      </div>");
        sb.AppendLine("    </div>");
        sb.AppendLine("    <button class=\"btn-print\" onclick=\"window.print()\">🖨️ Imprimer / PDF</button>");
        sb.AppendLine("  </header>");

        // KPI Cards
        sb.AppendLine("  <div class=\"kpi-grid\">");
        sb.AppendLine($"    <div class=\"kpi-card\"><div class=\"kpi-val highlight\">{list.Count}</div><div class=\"kpi-lbl\">LOGICIELS DÉTECTÉS</div></div>");
        sb.AppendLine($"    <div class=\"kpi-card\"><div class=\"kpi-val success\">{(totalBytes > 0 ? FormatSize(totalBytes) : "0 o")}</div><div class=\"kpi-lbl\">ESPACE TOTAL OCCUPÉ</div></div>");
        sb.AppendLine($"    <div class=\"kpi-card\"><div class=\"kpi-val\">{devToolsCount}</div><div class=\"kpi-lbl\">OUTILS DE DÉVELOPPEMENT</div></div>");
        sb.AppendLine($"    <div class=\"kpi-card\"><div class=\"kpi-val success\">{updatesCount}</div><div class=\"kpi-lbl\">MISES À JOUR DISPONIBLES</div></div>");
        sb.AppendLine($"    <div class=\"kpi-card\"><div class=\"kpi-val\">{systemAppsCount}</div><div class=\"kpi-lbl\">COMPOSANTS SYSTÈME</div></div>");
        sb.AppendLine($"    <div class=\"kpi-card\"><div class=\"kpi-val warning\">{orphansCount}</div><div class=\"kpi-lbl\">ENTRÉES ORPHELINES</div></div>");
        sb.AppendLine("  </div>");

        // Top 10 space consumers
        if (top10.Count > 0)
        {
            sb.AppendLine("  <div class=\"section-card\">");
            sb.AppendLine("    <div class=\"section-title\">📊 Top 10 des applications les plus volumineuses</div>");
            foreach (var item in top10)
            {
                long sz = item.TotalEstimatedSpaceBytes ?? item.EstimatedSizeBytes ?? 0;
                double pct = Math.Clamp((double)sz / maxTopSize * 100, 2, 100);
                sb.AppendLine("    <div class=\"bar-row\">");
                sb.AppendLine("      <div class=\"bar-header\">");
                sb.AppendLine($"        <span class=\"bar-name\">{EscapeHtml(item.Name)} <span style=\"font-size:11px;color:var(--text-muted);font-weight:normal\">({EscapeHtml(item.Publisher ?? "Éditeur inconnu")})</span></span>");
                sb.AppendLine($"        <span class=\"bar-size\">{FormatSize(sz)}</span>");
                sb.AppendLine("      </div>");
                sb.AppendLine("      <div class=\"bar-track\">");
                sb.AppendLine($"        <div class=\"bar-fill\" style=\"width: {pct.ToString("0.#", CultureInfo.InvariantCulture)}%\"></div>");
                sb.AppendLine("      </div>");
                sb.AppendLine("    </div>");
            }
            sb.AppendLine("  </div>");
        }

        // Full software inventory table
        sb.AppendLine("  <div class=\"section-card\">");
        sb.AppendLine($"    <div class=\"section-title\">📋 Inventaire Exhaustif des Logiciels ({list.Count})</div>");
        sb.AppendLine("    <div class=\"table-toolbar\">");
        sb.AppendLine("      <input type=\"text\" id=\"searchBox\" class=\"search-input\" placeholder=\"🔍 Filtrer en direct par nom, éditeur ou version...\" onkeyup=\"filterTable()\">");
        sb.AppendLine("    </div>");
        sb.AppendLine("    <table id=\"softwareTable\">");
        sb.AppendLine("      <thead>");
        sb.AppendLine("        <tr>");
        sb.AppendLine("          <th>Nom du logiciel</th>");
        sb.AppendLine("          <th>Éditeur</th>");
        sb.AppendLine("          <th>Version</th>");
        sb.AppendLine("          <th>Type</th>");
        sb.AppendLine("          <th>Arch.</th>");
        sb.AppendLine("          <th>Taille</th>");
        sb.AppendLine("          <th>Statut</th>");
        sb.AppendLine("        </tr>");
        sb.AppendLine("      </thead>");
        sb.AppendLine("      <tbody>");

        foreach (var s in list.OrderBy(x => x.Name))
        {
            long? sz = s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes;
            string szFormatted = sz.HasValue ? FormatSize(sz.Value) : "<span style=\"color:var(--text-muted)\">Inconnue</span>";
            string typeBadgeClass = s.InstallationKind switch
            {
                InstallationKind.DevTool => "badge-dev",
                InstallationKind.Appx => "badge-appx",
                _ => "badge-win32"
            };

            sb.AppendLine("        <tr>");
            sb.AppendLine($"          <td><strong>{EscapeHtml(s.Name)}</strong></td>");
            sb.AppendLine($"          <td>{EscapeHtml(s.Publisher ?? "—")}</td>");
            sb.AppendLine($"          <td>{EscapeHtml(s.DisplayVersion ?? "—")}</td>");
            sb.AppendLine($"          <td><span class=\"badge {typeBadgeClass}\">{s.InstallationKind}</span></td>");
            sb.AppendLine($"          <td>{s.Architecture}</td>");
            sb.AppendLine($"          <td class=\"badge-size\">{szFormatted}</td>");
            sb.AppendLine("          <td>");
            if (orphanIds.Contains(s.Id))
                sb.AppendLine("            <span class=\"badge badge-orphan\" title=\"Entrée orpheline\">Orphelin</span>");
            else if (s.HasUpdate == true)
                sb.AppendLine($"            <span class=\"badge badge-update\">MàJ v{EscapeHtml(s.AvailableVersion ?? "")}</span>");
            else if (s.HasUninstaller)
                sb.AppendLine("            <span style=\"color:var(--text-muted);font-size:11px\">Désinstallable</span>");
            else
                sb.AppendLine("            <span style=\"color:var(--text-muted);font-size:11px\">Composant</span>");
            sb.AppendLine("          </td>");
            sb.AppendLine("        </tr>");
        }

        sb.AppendLine("      </tbody>");
        sb.AppendLine("    </table>");
        sb.AppendLine("  </div>");

        // Audit Trail (Uninstall Logs)
        if (logsList.Count > 0)
        {
            sb.AppendLine("  <div class=\"section-card\">");
            sb.AppendLine($"    <div class=\"section-title\">🛡️ Journal d'Audit des Désinstallations ({logsList.Count})</div>");
            sb.AppendLine("    <table>");
            sb.AppendLine("      <thead>");
            sb.AppendLine("        <tr>");
            sb.AppendLine("          <th>Date & Heure</th>");
            sb.AppendLine("          <th>Logiciel</th>");
            sb.AppendLine("          <th>Statut</th>");
            sb.AppendLine("          <th>Code</th>");
            sb.AppendLine("          <th>Espace libéré</th>");
            sb.AppendLine("          <th>Message</th>");
            sb.AppendLine("        </tr>");
            sb.AppendLine("      </thead>");
            sb.AppendLine("      <tbody>");

            foreach (var log in logsList)
            {
                string statusColor = log.Status == "Succeeded" || log.Status == "SucceededRebootRequired" ? "var(--success)" : "var(--danger)";
                sb.AppendLine("        <tr>");
                sb.AppendLine($"          <td>{log.Timestamp.ToLocalTime():dd/MM/yyyy HH:mm}</td>");
                sb.AppendLine($"          <td><strong>{EscapeHtml(log.SoftwareName)}</strong></td>");
                sb.AppendLine($"          <td style=\"color:{statusColor};font-weight:600\">{EscapeHtml(log.Status)}</td>");
                sb.AppendLine($"          <td>{log.ExitCode?.ToString() ?? "—"}</td>");
                sb.AppendLine($"          <td style=\"color:var(--success);font-weight:600\">{(log.FreedBytes.HasValue ? FormatSize(log.FreedBytes.Value) : "—")}</td>");
                sb.AppendLine($"          <td style=\"color:var(--text-muted)\">{EscapeHtml(log.Message)}</td>");
                sb.AppendLine("        </tr>");
            }

            sb.AppendLine("      </tbody>");
            sb.AppendLine("    </table>");
            sb.AppendLine("  </div>");
        }

        // Footer
        var appVersion = (Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly()).GetName().Version;
        string verLabel = appVersion != null ? $"v{appVersion.Major}.{appVersion.Minor}.{appVersion.Build}" : "v0.0.3";
        sb.AppendLine("  <footer>");
        sb.AppendLine($"    SoftwareManager {EscapeHtml(verLabel)} • Rapport d'audit généré automatiquement pour {EscapeHtml(machineName)} • {DateTime.Now:yyyy}");
        sb.AppendLine("  </footer>");

        // Script JS pour filtrage en direct
        sb.AppendLine("  <script>");
        sb.AppendLine(@"
    function filterTable() {
      const q = document.getElementById('searchBox').value.toLowerCase();
      const rows = document.querySelectorAll('#softwareTable tbody tr');
      rows.forEach(r => {
        const text = r.innerText.toLowerCase();
        r.style.display = text.includes(q) ? '' : 'none';
      });
    }
");
        sb.AppendLine("  </script>");

        sb.AppendLine("</div>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");

        await File.WriteAllTextAsync(filePath, sb.ToString(), Encoding.UTF8, ct);
    }

    private static string EscapeHtml(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return System.Net.WebUtility.HtmlEncode(text);
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        // Neutraliser l'injection de formules tableur (=, +, -, @, tabulation)
        string safe = value;
        if (safe[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            safe = "'" + safe;

        if (safe.Contains(';') || safe.Contains('"') || safe.Contains('\n') || safe.Contains('\r'))
        {
            return $"\"{safe.Replace("\"", "\"\"")}\"";
        }
        return safe;
    }
}
