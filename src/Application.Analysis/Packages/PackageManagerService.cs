using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Application.Core.Models;

namespace Application.Analysis.Packages;

public class PackageManagerService : IPackageManagerService
{
    private static readonly TimeSpan DefaultCliTimeout = TimeSpan.FromSeconds(30);

    // Injection possible d'un exécutant pour tests unitaires complets
    private readonly Func<string, string, CancellationToken, Task<string?>> _runCliFunc;

    public PackageManagerService(Func<string, string, CancellationToken, Task<string?>>? runCliFunc = null)
    {
        _runCliFunc = runCliFunc ?? RunProcessAndGetOutputAsync;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PackageManagerStatus>> GetManagersStatusAsync(CancellationToken ct = default)
    {
        var list = new List<PackageManagerStatus>();

        // 1. WinGet
        var wingetPath = ResolveWingetPath();
        var wingetVer = await TryGetVersionAsync(wingetPath, "--version", ct);
        list.Add(new PackageManagerStatus(
            Kind: PackageManagerKind.WinGet,
            DisplayName: "Windows Package Manager (WinGet)",
            IsInstalled: !string.IsNullOrWhiteSpace(wingetVer),
            Version: wingetVer,
            ExecutablePath: wingetPath));

        // 2. Scoop
        var scoopPath = ResolveScoopPath();
        var scoopVerRaw = await TryGetVersionAsync(scoopPath, "--version", ct);
        var scoopVer = ExtractScoopVersion(scoopVerRaw);
        list.Add(new PackageManagerStatus(
            Kind: PackageManagerKind.Scoop,
            DisplayName: "Scoop Package Installer",
            IsInstalled: !string.IsNullOrWhiteSpace(scoopVer),
            Version: scoopVer,
            ExecutablePath: scoopPath));

        // 3. Chocolatey
        var chocoPath = ResolveChocoPath();
        var chocoVer = await TryGetVersionAsync(chocoPath, "--version", ct);
        list.Add(new PackageManagerStatus(
            Kind: PackageManagerKind.Chocolatey,
            DisplayName: "Chocolatey",
            IsInstalled: !string.IsNullOrWhiteSpace(chocoVer),
            Version: chocoVer,
            ExecutablePath: chocoPath));

        return list;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PackageSourceItem>> GetConfiguredSourcesAsync(CancellationToken ct = default)
    {
        var sources = new List<PackageSourceItem>();

        // 1. WinGet Sources
        var wingetPath = ResolveWingetPath();
        var wingetOut = await _runCliFunc(wingetPath, "source list", ct);
        if (!string.IsNullOrWhiteSpace(wingetOut))
        {
            sources.AddRange(ParseWingetSources(wingetOut));
        }

        // 2. Scoop Buckets
        var scoopPath = ResolveScoopPath();
        var scoopOut = await _runCliFunc(scoopPath, "bucket list", ct);
        if (!string.IsNullOrWhiteSpace(scoopOut))
        {
            sources.AddRange(ParseScoopBuckets(scoopOut));
        }

        // 3. Chocolatey Sources
        var chocoPath = ResolveChocoPath();
        var chocoOut = await _runCliFunc(chocoPath, "source list --limit-output", ct);
        if (!string.IsNullOrWhiteSpace(chocoOut))
        {
            sources.AddRange(ParseChocoSources(chocoOut));
        }

        return sources;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PackageUpdateItem>> CheckForUpdatesAsync(
        IReadOnlyList<InstalledSoftware>? installedSoftware = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var updates = new List<PackageUpdateItem>();

        // 1. WinGet Upgrades
        progress?.Report("Recherche des mises à jour via WinGet...");
        var wingetPath = ResolveWingetPath();
        var wingetOut = await _runCliFunc(wingetPath, "upgrade --accept-source-agreements", ct);
        if (!string.IsNullOrWhiteSpace(wingetOut))
        {
            updates.AddRange(ParseWingetUpgrades(wingetOut, installedSoftware));
        }

        // 2. Chocolatey Outdated
        progress?.Report("Recherche des mises à jour via Chocolatey...");
        var chocoPath = ResolveChocoPath();
        var chocoOut = await _runCliFunc(chocoPath, "outdated --limit-output", ct);
        if (!string.IsNullOrWhiteSpace(chocoOut))
        {
            updates.AddRange(ParseChocoOutdated(chocoOut, installedSoftware));
        }

        // 3. Scoop Status
        progress?.Report("Recherche des mises à jour via Scoop...");
        var scoopPath = ResolveScoopPath();
        var scoopOut = await _runCliFunc(scoopPath, "status", ct);
        if (!string.IsNullOrWhiteSpace(scoopOut))
        {
            updates.AddRange(ParseScoopStatus(scoopOut, installedSoftware));
        }

        return updates;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PackageSearchResult>> SearchPackagesAsync(
        string query,
        PackageManagerKind? manager = null,
        IReadOnlyList<InstalledSoftware>? installedSoftware = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Array.Empty<PackageSearchResult>();

        var results = new List<PackageSearchResult>();
        var cleanQuery = query.Trim();

        // 1. WinGet Search
        if (manager == null || manager == PackageManagerKind.WinGet)
        {
            progress?.Report($"Recherche de « {cleanQuery} » dans le catalogue WinGet...");
            var wingetPath = ResolveWingetPath();
            var outText = await _runCliFunc(wingetPath, $"search \"{cleanQuery}\" --accept-source-agreements", ct);
            if (!string.IsNullOrWhiteSpace(outText))
            {
                results.AddRange(ParseWingetSearchResults(outText, installedSoftware));
            }
        }

        // 2. Scoop Search
        if (manager == null || manager == PackageManagerKind.Scoop)
        {
            progress?.Report($"Recherche de « {cleanQuery} » dans les dépôts Scoop...");
            var scoopPath = ResolveScoopPath();
            var outText = await _runCliFunc(scoopPath, $"search \"{cleanQuery}\"", ct);
            if (!string.IsNullOrWhiteSpace(outText))
            {
                results.AddRange(ParseScoopSearchResults(outText, installedSoftware));
            }
        }

        // 3. Chocolatey Search
        if (manager == null || manager == PackageManagerKind.Chocolatey)
        {
            progress?.Report($"Recherche de « {cleanQuery} » dans Chocolatey...");
            var chocoPath = ResolveChocoPath();
            var outText = await _runCliFunc(chocoPath, $"search \"{cleanQuery}\" --limit-output", ct);
            if (!string.IsNullOrWhiteSpace(outText))
            {
                results.AddRange(ParseChocoSearchResults(outText, installedSoftware));
            }
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<PackageDetails?> GetPackageDetailsAsync(
        string packageId,
        PackageManagerKind manager = PackageManagerKind.WinGet,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(packageId)) return null;

        if (manager == PackageManagerKind.WinGet)
        {
            var wingetPath = ResolveWingetPath();
            var output = await _runCliFunc(wingetPath, $"show --id \"{packageId}\" --exact --accept-source-agreements", ct);
            if (string.IsNullOrWhiteSpace(output))
            {
                // Essai sans --exact si identifiant contient des spécificités
                output = await _runCliFunc(wingetPath, $"show \"{packageId}\" --accept-source-agreements", ct);
            }

            if (!string.IsNullOrWhiteSpace(output))
            {
                return ParseWingetDetails(packageId, output);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public PackageOperationPlan PlanInstall(string packageId, PackageManagerKind manager, bool hasConflict = false)
    {
        var steps = new List<string>
        {
            "Validation de l'identifiant du paquet et de la disponibilité du manifeste",
            "Téléchargement du package officiel depuis le dépôt vérifié",
            "Contrôle de l'empreinte de sécurité (SHA-256) si spécifiée",
            "Exécution de l'installeur officiel avec respect du contrôle de compte utilisateur (UAC)"
        };

        var safetyNotes = new List<string>
        {
            "L'installation s'appuie sur le gestionnaire de paquets officiel de Windows.",
            "Toute demande d'élévation UAC apparaîtra dans une boîte de dialogue officielle Microsoft."
        };

        if (hasConflict)
        {
            safetyNotes.Insert(0, "⚠️ Avertissement de conflit : Une version classique non gérée a été détectée. Vérifiez que l'ancienne version est désinstallée pour éviter les doublons de chemins.");
        }

        var (fileName, args, elev) = manager switch
        {
            PackageManagerKind.WinGet => (ResolveWingetPath(), $"install --id \"{packageId}\" --exact --accept-package-agreements --accept-source-agreements", true),
            PackageManagerKind.Scoop => (ResolveScoopPath(), $"install \"{packageId}\"", false),
            PackageManagerKind.Chocolatey => (ResolveChocoPath(), $"install \"{packageId}\" -y", true),
            _ => (ResolveWingetPath(), $"install --id \"{packageId}\"", true)
        };

        return new PackageOperationPlan(
            Title: $"Installation de « {packageId} » via {manager}",
            ManagerKind: manager,
            Type: PackageOperationType.Install,
            FileName: fileName,
            Arguments: args,
            PackageId: packageId,
            RequiresElevation: elev,
            PlannedSteps: steps,
            SafetyNotes: safetyNotes);
    }

    /// <inheritdoc />
    public PackageOperationPlan PlanUpgrade(PackageUpdateItem update)
    {
        var steps = new List<string>
        {
            $"Téléchargement de la nouvelle version {update.AvailableVersion}",
            "Remplacement ordonné des composants par l'installeur officiel de l'éditeur",
            "Mise à jour des métadonnées de registre et de paquets"
        };

        var safetyNotes = new List<string>
        {
            "Les données personnelles de l'application (AppData, documents) sont conservées par l'installeur officiel.",
            "En cas de besoin de redémarrage système (code 3010), un avertissement sera affiché."
        };

        if (update.HasConflictRisk)
        {
            safetyNotes.Insert(0, $"⚠️ Risque de conflit détecté : {update.ConflictWarning}");
        }

        var (fileName, args, elev) = update.ManagerKind switch
        {
            PackageManagerKind.WinGet => (ResolveWingetPath(), $"upgrade --id \"{update.PackageId}\" --exact --accept-package-agreements --accept-source-agreements", true),
            PackageManagerKind.Scoop => (ResolveScoopPath(), $"update \"{update.PackageId}\"", false),
            PackageManagerKind.Chocolatey => (ResolveChocoPath(), $"upgrade \"{update.PackageId}\" -y", true),
            _ => (ResolveWingetPath(), $"upgrade --id \"{update.PackageId}\"", true)
        };

        return new PackageOperationPlan(
            Title: $"Mise à jour de « {update.SoftwareName} » ({update.VersionTransition})",
            ManagerKind: update.ManagerKind,
            Type: PackageOperationType.Upgrade,
            FileName: fileName,
            Arguments: args,
            PackageId: update.PackageId,
            RequiresElevation: elev,
            PlannedSteps: steps,
            SafetyNotes: safetyNotes);
    }

    /// <inheritdoc />
    public PackageOperationPlan PlanUninstall(string packageId, PackageManagerKind manager)
    {
        var (fileName, args, elev) = manager switch
        {
            PackageManagerKind.WinGet => (ResolveWingetPath(), $"uninstall --id \"{packageId}\" --exact --accept-source-agreements", true),
            PackageManagerKind.Scoop => (ResolveScoopPath(), $"uninstall \"{packageId}\"", false),
            PackageManagerKind.Chocolatey => (ResolveChocoPath(), $"uninstall \"{packageId}\" -y", true),
            _ => (ResolveWingetPath(), $"uninstall --id \"{packageId}\"", true)
        };

        return new PackageOperationPlan(
            Title: $"Désinstallation de « {packageId} » via {manager}",
            ManagerKind: manager,
            Type: PackageOperationType.Uninstall,
            FileName: fileName,
            Arguments: args,
            PackageId: packageId,
            RequiresElevation: elev,
            PlannedSteps: new[]
            {
                "Appel de la procédure officielle de désinstallation du gestionnaire",
                "Arrêt des services éventuels déclarés dans le manifeste",
                "Suppression des binaires et nettoyage du registre"
            },
            SafetyNotes: new[]
            {
                "La désinstallation est déléguée au gestionnaire officiel de paquets."
            });
    }

    /// <inheritdoc />
    public async Task<PackageExecutionResult> ExecutePlanAsync(
        PackageOperationPlan plan,
        IProgress<string>? logProgress = null,
        CancellationToken ct = default)
    {
        var sbOutput = new StringBuilder();
        logProgress?.Report($"[Commande] {plan.FullCommandLine}");

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = plan.FileName,
                Arguments = plan.Arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null)
                {
                    sbOutput.AppendLine(e.Data);
                    logProgress?.Report(e.Data);
                }
            };

            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                {
                    sbOutput.AppendLine($"[ERR] {e.Data}");
                    logProgress?.Report($"[ERR] {e.Data}");
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(ct);

            int exitCode = process.ExitCode;
            string fullOut = sbOutput.ToString();

            bool rebootRequired = exitCode == 3010 || fullOut.Contains("3010") ||
                                  fullOut.Contains("reboot", StringComparison.OrdinalIgnoreCase) ||
                                  fullOut.Contains("redémarrage", StringComparison.OrdinalIgnoreCase);

            // WinGet return code 0 ou 3010 = succès
            bool success = exitCode == 0 || exitCode == 3010;

            string? errorMsg = success ? null : $"La commande s'est terminée avec le code de sortie {exitCode}.";

            return new PackageExecutionResult(
                Success: success,
                ExitCode: exitCode,
                Output: fullOut,
                ErrorMessage: errorMsg,
                RebootRequired: rebootRequired);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new PackageExecutionResult(false, 1223, sbOutput.ToString(), "Demande d'élévation UAC refusée par l'utilisateur.", ElevationDenied: true);
        }
        catch (Exception ex)
        {
            return new PackageExecutionResult(false, null, sbOutput.ToString(), ex.Message);
        }
    }

    #region Parsers (Publics pour tests unitaires complets)

    public static IReadOnlyList<PackageSourceItem> ParseWingetSources(string output)
    {
        var list = new List<PackageSourceItem>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        int sepIdx = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("---") || lines[i].Contains("------"))
            {
                sepIdx = i;
                break;
            }
        }

        if (sepIdx < 0) return list;

        for (int i = sepIdx + 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var name = parts[0];
                bool isExp = false;
                string arg;

                if (parts.Length >= 3 && (parts[^1].Equals("true", StringComparison.OrdinalIgnoreCase) || parts[^1].Equals("false", StringComparison.OrdinalIgnoreCase)))
                {
                    bool.TryParse(parts[^1], out isExp);
                    arg = string.Join(" ", parts.Skip(1).Take(parts.Length - 2));
                }
                else
                {
                    arg = string.Join(" ", parts.Skip(1));
                }

                bool isOfficial = arg.Contains("microsoft.com", StringComparison.OrdinalIgnoreCase) ||
                                  name.Equals("winget", StringComparison.OrdinalIgnoreCase) ||
                                  name.Equals("msstore", StringComparison.OrdinalIgnoreCase);

                var trustDesc = isOfficial
                    ? "Dépôt officiel Microsoft Windows Package Manager / Microsoft Store vérifié."
                    : "Dépôt tiers ou source personnalisée.";

                list.Add(new PackageSourceItem(PackageManagerKind.WinGet, name, arg, isOfficial, isExp, trustDesc));
            }
        }

        return list;
    }

    public static IReadOnlyList<PackageSourceItem> ParseScoopBuckets(string output)
    {
        var list = new List<PackageSourceItem>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        int sepIdx = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("---") || lines[i].Contains("------"))
            {
                sepIdx = i;
                break;
            }
        }

        int start = sepIdx >= 0 ? sepIdx + 1 : 0;
        for (int i = start; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("Name", StringComparison.OrdinalIgnoreCase)) continue;

            var parts = Regex.Split(line, @"\s+");
            if (parts.Length >= 2)
            {
                var name = parts[0];
                var url = parts[1];
                bool isOfficial = url.Contains("github.com/ScoopInstaller", StringComparison.OrdinalIgnoreCase) ||
                                  name.Equals("main", StringComparison.OrdinalIgnoreCase) ||
                                  name.Equals("extras", StringComparison.OrdinalIgnoreCase);

                list.Add(new PackageSourceItem(
                    PackageManagerKind.Scoop,
                    name,
                    url,
                    isOfficial,
                    false,
                    isOfficial ? "Bucket officiel du projet Scoop." : "Bucket communautaire ou tiers."));
            }
        }

        return list;
    }

    public static IReadOnlyList<PackageSourceItem> ParseChocoSources(string output)
    {
        var list = new List<PackageSourceItem>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split('|');
            if (parts.Length >= 2)
            {
                var name = parts[0].Trim();
                var url = parts[1].Trim();
                bool isOfficial = url.Contains("chocolatey.org", StringComparison.OrdinalIgnoreCase);

                list.Add(new PackageSourceItem(
                    PackageManagerKind.Chocolatey,
                    name,
                    url,
                    isOfficial,
                    false,
                    isOfficial ? "Référentiel officiel de la communauté Chocolatey." : "Source personnalisée."));
            }
        }

        return list;
    }

    public static IReadOnlyList<PackageUpdateItem> ParseWingetUpgrades(
        string output,
        IReadOnlyList<InstalledSoftware>? installedSoftware)
    {
        var list = new List<PackageUpdateItem>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        int sepIdx = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("---") || lines[i].Contains("------"))
            {
                sepIdx = i;
                break;
            }
        }

        if (sepIdx < 0) return list;

        string headerLine = sepIdx > 0 ? lines[sepIdx - 1] : string.Empty;
        int idCol = headerLine.IndexOf("ID", StringComparison.OrdinalIgnoreCase);
        int verCol = headerLine.IndexOf("Version", StringComparison.OrdinalIgnoreCase);
        int dispCol = headerLine.IndexOf("Disponible", StringComparison.OrdinalIgnoreCase);
        if (dispCol < 0) dispCol = headerLine.IndexOf("Available", StringComparison.OrdinalIgnoreCase);
        int srcCol = headerLine.IndexOf("Source", StringComparison.OrdinalIgnoreCase);

        for (int i = sepIdx + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Contains("mise", StringComparison.OrdinalIgnoreCase) && line.Contains("disponible", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Contains("package(s) a(ont)", StringComparison.OrdinalIgnoreCase)) continue;

            string name, id, installed, available, src = "winget";

            if (idCol > 0 && verCol > idCol && dispCol > verCol)
            {
                name = line[..Math.Min(line.Length, idCol)].Trim();
                id = line[idCol..Math.Min(line.Length, verCol)].Trim();
                installed = line[verCol..Math.Min(line.Length, dispCol)].Trim();

                if (srcCol > dispCol && line.Length > srcCol)
                {
                    available = line[dispCol..srcCol].Trim();
                    src = line[srcCol..].Trim();
                }
                else if (line.Length > dispCol)
                {
                    available = line[dispCol..].Trim();
                }
                else
                {
                    continue;
                }
            }
            else
            {
                var tokens = Regex.Split(line.Trim(), @"\s{2,}");
                if (tokens.Length < 4) continue;
                name = tokens[0].Trim();
                id = tokens[1].Trim();
                installed = tokens[2].Trim();
                available = tokens[3].Trim();
                if (tokens.Length >= 5) src = tokens[4].Trim();
            }

            if (string.IsNullOrWhiteSpace(id) || id.StartsWith("ARP\\", StringComparison.OrdinalIgnoreCase))
                continue;

            string? conflict = null;
            if (installedSoftware != null)
            {
                var existingUnmanaged = installedSoftware.FirstOrDefault(s =>
                    s.InstallationKind != InstallationKind.Winget &&
                    (s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                     (name.Length > 5 && s.Name.Contains(name, StringComparison.OrdinalIgnoreCase))));

                if (existingUnmanaged != null)
                {
                    conflict = $"Une installation classique de « {existingUnmanaged.Name} » a été détectée sur la machine. Mettre à jour via WinGet peut créer une double entrée si les emplacements diffèrent.";
                }
            }

            list.Add(new PackageUpdateItem
            {
                SoftwareName = name,
                PackageId = id,
                ManagerKind = PackageManagerKind.WinGet,
                InstalledVersion = installed,
                AvailableVersion = available,
                Source = src,
                ConflictWarning = conflict
            });
        }

        return list;
    }

    public static IReadOnlyList<PackageUpdateItem> ParseChocoOutdated(
        string output,
        IReadOnlyList<InstalledSoftware>? installedSoftware)
    {
        var list = new List<PackageUpdateItem>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var parts = line.Split('|');
            if (parts.Length >= 3)
            {
                var id = parts[0].Trim();
                var current = parts[1].Trim();
                var avail = parts[2].Trim();

                if (string.IsNullOrEmpty(id) || id.Equals("chocolatey", StringComparison.OrdinalIgnoreCase)) continue;

                list.Add(new PackageUpdateItem
                {
                    SoftwareName = id,
                    PackageId = id,
                    ManagerKind = PackageManagerKind.Chocolatey,
                    InstalledVersion = current,
                    AvailableVersion = avail,
                    Source = "chocolatey"
                });
            }
        }

        return list;
    }

    public static IReadOnlyList<PackageUpdateItem> ParseScoopStatus(
        string output,
        IReadOnlyList<InstalledSoftware>? installedSoftware)
    {
        var list = new List<PackageUpdateItem>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            // Format typique: git: 2.44.0 -> 2.45.0
            var match = Regex.Match(line, @"^(\S+):\s+(\S+)\s+->\s+(\S+)");
            if (match.Success)
            {
                var name = match.Groups[1].Value;
                var current = match.Groups[2].Value;
                var avail = match.Groups[3].Value;

                list.Add(new PackageUpdateItem
                {
                    SoftwareName = name,
                    PackageId = name,
                    ManagerKind = PackageManagerKind.Scoop,
                    InstalledVersion = current,
                    AvailableVersion = avail,
                    Source = "scoop"
                });
            }
        }

        return list;
    }

    public static IReadOnlyList<PackageSearchResult> ParseWingetSearchResults(
        string output,
        IReadOnlyList<InstalledSoftware>? installedSoftware)
    {
        var list = new List<PackageSearchResult>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        int sepIdx = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("---") || lines[i].Contains("------"))
            {
                sepIdx = i;
                break;
            }
        }

        if (sepIdx < 0) return list;

        string headerLine = sepIdx > 0 ? lines[sepIdx - 1] : string.Empty;
        int idCol = headerLine.IndexOf("ID", StringComparison.OrdinalIgnoreCase);
        int verCol = headerLine.IndexOf("Version", StringComparison.OrdinalIgnoreCase);
        int matchCol = headerLine.IndexOf("Correspondance", StringComparison.OrdinalIgnoreCase);
        if (matchCol < 0) matchCol = headerLine.IndexOf("Match", StringComparison.OrdinalIgnoreCase);
        int srcCol = headerLine.IndexOf("Source", StringComparison.OrdinalIgnoreCase);

        for (int i = sepIdx + 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (string.IsNullOrWhiteSpace(line)) continue;

            string name, id, ver, src = "winget";
            string? match = null;

            if (idCol > 0 && verCol > idCol)
            {
                name = line[..Math.Min(line.Length, idCol)].Trim();
                id = line[idCol..Math.Min(line.Length, verCol)].Trim();

                if (matchCol > verCol && line.Length > matchCol)
                {
                    ver = line[verCol..matchCol].Trim();
                    if (srcCol > matchCol && line.Length > srcCol)
                    {
                        match = line[matchCol..srcCol].Trim();
                        src = line[srcCol..].Trim();
                    }
                    else
                    {
                        match = line[matchCol..].Trim();
                    }
                }
                else if (line.Length > verCol)
                {
                    ver = line[verCol..].Trim();
                }
                else
                {
                    continue;
                }
            }
            else
            {
                var tokens = Regex.Split(line.Trim(), @"\s{2,}");
                if (tokens.Length < 3) continue;
                name = tokens[0].Trim();
                id = tokens[1].Trim();
                ver = tokens[2].Trim();
                if (tokens.Length >= 4) match = tokens[3].Trim();
                if (tokens.Length >= 5) src = tokens[4].Trim();
            }

            if (string.IsNullOrWhiteSpace(id)) continue;

            bool isInstalled = false;
            string? installedVer = null;

            if (installedSoftware != null)
            {
                var matchSw = installedSoftware.FirstOrDefault(s =>
                    (s.PackageId != null && s.PackageId.Equals(id, StringComparison.OrdinalIgnoreCase)) ||
                    s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

                if (matchSw != null)
                {
                    isInstalled = true;
                    installedVer = matchSw.DisplayVersion;
                }
            }

            list.Add(new PackageSearchResult(
                Name: name,
                PackageId: id,
                LatestVersion: ver,
                ManagerKind: PackageManagerKind.WinGet,
                Source: src,
                MatchReason: match,
                IsInstalled: isInstalled,
                InstalledVersion: installedVer));
        }

        return list;
    }

    public static IReadOnlyList<PackageSearchResult> ParseScoopSearchResults(
        string output,
        IReadOnlyList<InstalledSoftware>? installedSoftware)
    {
        var list = new List<PackageSearchResult>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var parts = Regex.Split(line.Trim(), @"\s+");
            if (parts.Length >= 2 && !line.StartsWith("---") && !line.StartsWith("Name"))
            {
                var name = parts[0];
                var ver = parts[1];

                list.Add(new PackageSearchResult(
                    Name: name,
                    PackageId: name,
                    LatestVersion: ver,
                    ManagerKind: PackageManagerKind.Scoop,
                    Source: "scoop",
                    MatchReason: null,
                    IsInstalled: false,
                    InstalledVersion: null));
            }
        }

        return list;
    }

    public static IReadOnlyList<PackageSearchResult> ParseChocoSearchResults(
        string output,
        IReadOnlyList<InstalledSoftware>? installedSoftware)
    {
        var list = new List<PackageSearchResult>();
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var parts = line.Split('|');
            if (parts.Length >= 2)
            {
                var id = parts[0].Trim();
                var ver = parts[1].Trim();

                list.Add(new PackageSearchResult(
                    Name: id,
                    PackageId: id,
                    LatestVersion: ver,
                    ManagerKind: PackageManagerKind.Chocolatey,
                    Source: "chocolatey",
                    MatchReason: null,
                    IsInstalled: false,
                    InstalledVersion: null));
            }
        }

        return list;
    }

    public static PackageDetails ParseWingetDetails(string packageId, string output)
    {
        string name = packageId;
        string version = "Inconnue";
        string? publisher = null;
        string? description = null;
        string? homepage = null;
        string? license = null;
        string? licenseUrl = null;
        string? installerUrl = null;
        string? installerSha256 = null;
        string? installerType = null;
        var tags = new List<string>();

        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var descSb = new StringBuilder();
        bool inDesc = false;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();

            if (trimmed.StartsWith("Trouvé", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("Found", StringComparison.OrdinalIgnoreCase))
            {
                var match = Regex.Match(trimmed, @"(?:Trouvé|Found)\s+(.+?)\s+\[");
                if (match.Success) name = match.Groups[1].Value.Trim();
                continue;
            }

            if (trimmed.StartsWith("Version", StringComparison.OrdinalIgnoreCase) && trimmed.Contains(':'))
            {
                version = ExtractValue(trimmed);
                inDesc = false;
            }
            else if ((trimmed.StartsWith("Publisher", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("Éditeur", StringComparison.OrdinalIgnoreCase)) && trimmed.Contains(':'))
            {
                publisher = ExtractValue(trimmed);
                inDesc = false;
            }
            else if ((trimmed.StartsWith("Description", StringComparison.OrdinalIgnoreCase)) && trimmed.EndsWith(':'))
            {
                inDesc = true;
            }
            else if ((trimmed.StartsWith("Page d’accueil", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("Page d'accueil", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("Homepage", StringComparison.OrdinalIgnoreCase)) && trimmed.Contains(':'))
            {
                homepage = ExtractValue(trimmed);
                inDesc = false;
            }
            else if ((trimmed.StartsWith("Licence", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("License", StringComparison.OrdinalIgnoreCase)) && trimmed.Contains(':') && !trimmed.Contains("URL", StringComparison.OrdinalIgnoreCase))
            {
                license = ExtractValue(trimmed);
                inDesc = false;
            }
            else if (trimmed.Contains("URL de la licence", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("License Url", StringComparison.OrdinalIgnoreCase))
            {
                licenseUrl = ExtractValue(trimmed);
                inDesc = false;
            }
            else if (trimmed.Contains("SHA256", StringComparison.OrdinalIgnoreCase) && trimmed.Contains(':'))
            {
                installerSha256 = ExtractValue(trimmed);
                inDesc = false;
            }
            else if (trimmed.Contains("URL du programme d’installation", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("Installer Url", StringComparison.OrdinalIgnoreCase))
            {
                installerUrl = ExtractValue(trimmed);
                inDesc = false;
            }
            else if (trimmed.Contains("Type du programme d’installation", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("Installer Type", StringComparison.OrdinalIgnoreCase))
            {
                installerType = ExtractValue(trimmed);
                inDesc = false;
            }
            else if (inDesc)
            {
                if (trimmed.Contains(':') && !trimmed.StartsWith("Plays", StringComparison.OrdinalIgnoreCase) && !trimmed.StartsWith("Completely", StringComparison.OrdinalIgnoreCase))
                {
                    inDesc = false;
                }
                else
                {
                    descSb.AppendLine(trimmed);
                }
            }
        }

        description = descSb.Length > 0 ? descSb.ToString().Trim() : null;

        var isOfficial = !string.IsNullOrWhiteSpace(installerSha256);
        var trust = isOfficial
            ? "Empreinte SHA-256 certifiée par le catalogue officiel Microsoft WinGet."
            : "Empreinte non signée explicitement dans le manifeste public.";

        return new PackageDetails(
            PackageId: packageId,
            Name: name,
            Version: version,
            Publisher: publisher,
            Description: description,
            HomepageUrl: homepage,
            License: license,
            LicenseUrl: licenseUrl,
            Tags: tags,
            InstallerUrl: installerUrl,
            InstallerSha256: installerSha256,
            InstallerType: installerType,
            IsOfficialSource: isOfficial,
            TrustDescription: trust);
    }

    private static string ExtractValue(string line)
    {
        int idx = line.IndexOf(':');
        return idx >= 0 && idx + 1 < line.Length ? line[(idx + 1)..].Trim() : string.Empty;
    }

    #endregion

    #region Exécuteurs et résolutions de chemins

    private static string ResolveWingetPath()
    {
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var standard = Path.Combine(localApp, @"Microsoft\WindowsApps\winget.exe");
        return File.Exists(standard) ? standard : "winget.exe";
    }

    private static string ResolveChocoPath()
    {
        var progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var standard = Path.Combine(progData, @"chocolatey\bin\choco.exe");
        return File.Exists(standard) ? standard : "choco.exe";
    }

    private static string ResolveScoopPath()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cmd = Path.Combine(userProfile, @"scoop\shims\scoop.cmd");
        if (File.Exists(cmd)) return cmd;
        var ps1 = Path.Combine(userProfile, @"scoop\shims\scoop.ps1");
        if (File.Exists(ps1)) return ps1;
        return "scoop.cmd";
    }

    private static async Task<string?> TryGetVersionAsync(string fileName, string args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return null;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));

            var stdout = await p.StandardOutput.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);

            return string.IsNullOrWhiteSpace(stdout) ? null : stdout.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractScoopVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var match = Regex.Match(raw, @"version\s+([0-9\.]+)");
        return match.Success ? match.Groups[1].Value : raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
    }

    private static async Task<string?> RunProcessAndGetOutputAsync(string fileName, string args, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(DefaultCliTimeout);

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return null;

            var stdout = await process.StandardOutput.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token);
            return stdout;
        }
        catch
        {
            return null;
        }
    }

    #endregion
}
