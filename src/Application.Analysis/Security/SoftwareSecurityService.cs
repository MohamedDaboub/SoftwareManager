using System.IO;
using Application.Core.Models;
using Application.Security.Pua;
using Application.Security.Reputation;
using Application.Security.Signatures;

namespace Application.Analysis.Security;

public sealed class SoftwareSecurityService : ISoftwareSecurityService
{
    public IAuthenticodeVerifier AuthenticodeVerifier { get; }
    public IFileHashCalculator HashCalculator { get; }
    public IVirusTotalClient VirusTotalClient { get; }
    public IPuaDetector PuaDetector { get; }

    public SoftwareSecurityService(
        IAuthenticodeVerifier authenticodeVerifier,
        IFileHashCalculator hashCalculator,
        IVirusTotalClient virusTotalClient,
        IPuaDetector puaDetector)
    {
        AuthenticodeVerifier = authenticodeVerifier;
        HashCalculator = hashCalculator;
        VirusTotalClient = virusTotalClient;
        PuaDetector = puaDetector;
    }

    public string? FindMainExecutable(InstalledSoftware software)
    {
        if (software == null) return null;

        // 1. Depuis DisplayIcon si c'est un .exe réel existant
        if (!string.IsNullOrWhiteSpace(software.DisplayIcon))
        {
            var raw = software.DisplayIcon.Trim().Trim('"');
            int commaIdx = raw.IndexOf(',');
            if (commaIdx > 0) raw = raw[..commaIdx].Trim().Trim('"');

            if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (File.Exists(raw))
                        return raw;
                }
                catch { }
            }
        }

        // 2. Depuis InstallLocation
        if (!string.IsNullOrWhiteSpace(software.InstallLocation))
        {
            try
            {
                if (Directory.Exists(software.InstallLocation))
                {
                    var exeFiles = Directory.GetFiles(software.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly);
                    if (exeFiles.Length > 0)
                    {
                        // Priorité à un .exe dont le nom correspond au logiciel
                        var name = software.Name.Replace(" ", "").ToLowerInvariant();
                        var matched = exeFiles.FirstOrDefault(e =>
                        {
                            var fn = Path.GetFileNameWithoutExtension(e).ToLowerInvariant();
                            return name.Contains(fn) || fn.Contains(name);
                        });

                        if (matched != null) return matched;

                        // Éviter les désinstalleurs "unins000.exe" ou "uninstall.exe" comme exécutable principal
                        var mainCandidates = exeFiles.Where(e =>
                        {
                            var fn = Path.GetFileName(e).ToLowerInvariant();
                            return !fn.StartsWith("unins") && !fn.StartsWith("setup") && !fn.StartsWith("install");
                        }).ToArray();

                        if (mainCandidates.Length > 0)
                        {
                            // Prendre le plus volumineux (généralement le binaire de l'application)
                            return mainCandidates.OrderByDescending(f =>
                            {
                                try { return new FileInfo(f).Length; } catch { return 0L; }
                            }).First();
                        }

                        return exeFiles[0];
                    }
                }
            }
            catch { }
        }

        // 3. Depuis UninstallString
        if (!string.IsNullOrWhiteSpace(software.UninstallString))
        {
            var raw = software.UninstallString.Trim().Trim('"');
            int exeIdx = raw.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                var candidate = raw[..(exeIdx + 4)].Trim('"');
                try
                {
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch { }
            }
        }

        return null;
    }

    public async Task<SoftwareSecurityReport> AuditSoftwareAsync(
        InstalledSoftware software,
        string? apiKey = null,
        bool consentGiven = false,
        bool queryReputation = false,
        CancellationToken ct = default)
    {
        var exePath = FindMainExecutable(software);
        AuthenticodeSignatureInfo? sigInfo = null;
        string? sha256 = null;

        if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
        {
            sigInfo = AuthenticodeVerifier.Verify(exePath);
            sha256 = await HashCalculator.ComputeSha256Async(exePath, ct).ConfigureAwait(false);
        }

        var puaAlert = PuaDetector.Analyze(software);

        ReputationReport? reputation = null;
        if (queryReputation && !string.IsNullOrWhiteSpace(sha256))
        {
            reputation = await VirusTotalClient.CheckHashAsync(sha256, apiKey, consentGiven, ct).ConfigureAwait(false);
        }

        return new SoftwareSecurityReport
        {
            Software = software,
            MainExecutablePath = exePath,
            Signature = sigInfo,
            Sha256 = sha256,
            PuaAlert = puaAlert,
            Reputation = reputation,
            IsAnalyzed = true
        };
    }

    public async Task<IReadOnlyList<SoftwareSecurityReport>> AuditBatchAsync(
        IEnumerable<InstalledSoftware> softwareList,
        IProgress<(int Current, int Total, string CurrentName)>? progress = null,
        CancellationToken ct = default)
    {
        var list = softwareList.ToList();
        var reports = new List<SoftwareSecurityReport>(list.Count);
        int current = 0;
        int total = list.Count;

        foreach (var sw in list)
        {
            ct.ThrowIfCancellationRequested();
            current++;
            progress?.Report((current, total, sw.Name));

            // Audit local (sans requête réseau externe par lot pour préserver la vie privée et les quotas)
            var report = await AuditSoftwareAsync(sw, apiKey: null, consentGiven: false, queryReputation: false, ct).ConfigureAwait(false);
            reports.Add(report);
        }

        return reports;
    }
}
