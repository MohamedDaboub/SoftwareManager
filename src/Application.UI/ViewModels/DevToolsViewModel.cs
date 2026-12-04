using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Application.Analysis.Caches;
using Application.Core.Models;
using Application.Scanner;
using Application.UI.Services;
using Application.Uninstaller;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public sealed record DevToolItemDetails
{
    public required InstalledSoftware Software { get; init; }
    public required string VerificationCommand { get; init; }
    public required string RecommendedUninstallMethod { get; init; }
    public required string KnownDependencies { get; init; }
}

public partial class DevToolsViewModel : ObservableObject
{
    private readonly IDialogService _dialogService;
    private readonly DevCacheCleaner _cacheCleaner;
    private readonly Application.Core.Services.IAiSoftwareAssistant? _aiAssistant;

    [ObservableProperty]
    private ObservableCollection<DevToolItemDetails> _dotNetSdks = new();

    [ObservableProperty]
    private ObservableCollection<DevToolItemDetails> _dotNetRuntimes = new();

    [ObservableProperty]
    private ObservableCollection<DevToolItemDetails> _visualStudioInstances = new();

    [ObservableProperty]
    private ObservableCollection<DevToolItemDetails> _compilersAndCli = new();

    [ObservableProperty]
    private ObservableCollection<DevCacheItem> _devCaches = new();

    [ObservableProperty]
    private ObservableCollection<StartupProgramItem> _startupPrograms = new();

    [ObservableProperty]
    private DevToolItemDetails? _selectedDevTool;

    [ObservableProperty]
    private DevCacheItem? _selectedCache;

    [ObservableProperty]
    private string _cacheAiAdvice = "";

    [ObservableProperty]
    private bool _isAiLoadingCacheAdvice;

    [ObservableProperty]
    private string _cliTestOutput = "";

    [ObservableProperty]
    private string _totalCacheSizeFormatted = "0 o";

    [ObservableProperty]
    private bool _isScanningCaches;

    public DevToolsViewModel(
        IDialogService dialogService, 
        DevCacheCleaner? cacheCleaner = null,
        Application.Core.Services.IAiSoftwareAssistant? aiAssistant = null)
    {
        _dialogService = dialogService;
        _cacheCleaner = cacheCleaner ?? new DevCacheCleaner();
        _aiAssistant = aiAssistant;
    }

    public bool HasSelection => SelectedDevTool != null || SelectedCache != null;

    partial void OnSelectedCacheChanged(DevCacheItem? value)
    {
        if (value != null)
        {
            SelectedDevTool = null;
            CacheAiAdvice = "Chargement des conseils de l'Agent IA...";
            _ = LoadCacheAdviceAsync(value);
        }
        OnPropertyChanged(nameof(HasSelection));
    }

    partial void OnSelectedDevToolChanged(DevToolItemDetails? value)
    {
        if (value != null)
        {
            SelectedCache = null;
        }
        OnPropertyChanged(nameof(HasSelection));
    }

    [RelayCommand]
    public void CloseDetails()
    {
        SelectedDevTool = null;
        SelectedCache = null;
        OnPropertyChanged(nameof(HasSelection));
    }

    [RelayCommand]
    public async Task LoadCacheAdviceAsync(DevCacheItem? item)
    {
        var cache = item ?? SelectedCache;
        if (cache == null) return;

        IsAiLoadingCacheAdvice = true;
        try
        {
            if (_aiAssistant != null)
            {
                CacheAiAdvice = await _aiAssistant.AnalyzeCacheRisksAsync(
                    cache.Name,
                    cache.ToolName,
                    cache.SizeBytes,
                    cache.Path);
            }
            else
            {
                CacheAiAdvice = $"ℹ️ Cache {cache.Name} ({cache.ToolName}) :\nCe cache conserve les paquets et fichiers temporaires téléchargés. Sa suppression est 100% sans danger pour vos codes sources et vos projets personnels.";
            }
        }
        catch (Exception ex)
        {
            CacheAiAdvice = $"Analyse indisponible : {ex.Message}";
        }
        finally
        {
            IsAiLoadingCacheAdvice = false;
        }
    }

    [RelayCommand]
    public void OpenSelectedCacheFolder()
    {
        if (SelectedCache == null || string.IsNullOrWhiteSpace(SelectedCache.Path)) return;
        try
        {
            if (Directory.Exists(SelectedCache.Path))
            {
                Process.Start("explorer.exe", SelectedCache.Path);
            }
            else
            {
                _dialogService.ShowMessage("Dossier introuvable", "Le répertoire du cache n'existe pas ou a déjà été vidé.");
            }
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
    }

    [RelayCommand]
    public void ExplainAllCaches()
    {
        long totalShared = DevCaches.Sum(c => c.SharedHardlinkBytes ?? 0L);
        string hardlinkNote = totalShared > 0
            ? $"\n• Liens durs NTFS exclus ({UninstallPlanner.FormatSize(totalShared)}) : les fichiers liés (ex: pnpm -> node_modules) sont déjà exclus de l'espace libérable tant que vos projets existent."
            : "";

        _dialogService.ShowMessage(
            "Conseil IA — Purge globale des caches",
            "🤖 Que se passe-t-il si vous videz TOUS les caches de dev ?\n\n" +
            $"• Espace réellement libérable sur SSD : {TotalCacheSizeFormatted}.{hardlinkNote}\n" +
            "• Préservation des données : 100% sûr. AUCUN projet, code source, dépôt Git ni configuration locale ne sera supprimé.\n" +
            "• Comportement ultérieur : Lorsque vous ouvrirez ou compilerez à nouveau un projet (Node.js, C#, Android, Python, Rust), l'outil téléchargera automatiquement uniquement ce dont il a besoin.\n\n" +
            "Recommandation : Une excellente opération de maintenance pour assainir Windows !");
    }

    public void LoadFromSoftware(IEnumerable<InstalledSoftware> allSoftware)
    {
        var sdks = new List<DevToolItemDetails>();
        var runtimes = new List<DevToolItemDetails>();
        var vsList = new List<DevToolItemDetails>();
        var cliList = new List<DevToolItemDetails>();

        foreach (var s in allSoftware.Where(x => x.DevTool != DevToolKind.None || x.InstallationKind == InstallationKind.DevTool))
        {
            var details = CreateDetails(s);
            switch (s.DevTool)
            {
                case DevToolKind.DotNetSdk:
                    sdks.Add(details);
                    break;
                case DevToolKind.DotNetRuntime:
                case DevToolKind.DotNetFramework:
                    runtimes.Add(details);
                    break;
                case DevToolKind.VisualStudio:
                case DevToolKind.VisualStudioBuildTools:
                case DevToolKind.MSBuild:
                    vsList.Add(details);
                    break;
                default:
                    cliList.Add(details);
                    break;
            }
        }

        DotNetSdks = new ObservableCollection<DevToolItemDetails>(sdks.OrderByDescending(x => x.Software.DisplayVersion));
        DotNetRuntimes = new ObservableCollection<DevToolItemDetails>(runtimes.OrderByDescending(x => x.Software.DisplayVersion));
        VisualStudioInstances = new ObservableCollection<DevToolItemDetails>(vsList);
        CompilersAndCli = new ObservableCollection<DevToolItemDetails>(cliList.OrderBy(x => x.Software.Name));

        // Lancer également le scan des caches et des programmes au démarrage
        _ = ScanDevCachesAsync();
        _ = ScanStartupProgramsAsync();
    }

    [RelayCommand]
    public async Task ScanDevCachesAsync()
    {
        IsScanningCaches = true;
        try
        {
            var res = await _cacheCleaner.ScanCachesAsync();
            DevCaches = new ObservableCollection<DevCacheItem>(res.Items.OrderByDescending(x => x.SizeBytes ?? 0));
            TotalCacheSizeFormatted = UninstallPlanner.FormatSize(res.TotalSizeBytes);
        }
        catch { }
        finally
        {
            IsScanningCaches = false;
        }
    }

    [RelayCommand]
    public async Task CleanSelectedCacheAsync()
    {
        if (SelectedCache == null) return;

        var sizeStr = SelectedCache.SizeBytes.HasValue ? UninstallPlanner.FormatSize(SelectedCache.SizeBytes.Value) : "taille inconnue";
        if (!_dialogService.ShowConfirmation(
            "Nettoyage du cache",
            $"Voulez-vous vider le {SelectedCache.Name} ({sizeStr}) ?\nEmplacement : {SelectedCache.Path}\n\nLes paquets seront re-téléchargés automatiquement si vos projets en ont à nouveau besoin."))
        {
            return;
        }

        bool ok = await _cacheCleaner.CleanCacheAsync(SelectedCache);
        if (ok)
        {
            _dialogService.ShowMessage("Nettoyage effectué", $"{SelectedCache.Name} a été purgé avec succès.");
            await ScanDevCachesAsync();
        }
        else
        {
            _dialogService.ShowMessage("Erreur", "Impossible de vider entièrement ce cache (certains fichiers peuvent être verrouillés).", isError: true);
        }
    }

    [RelayCommand]
    public async Task CleanAllCachesAsync()
    {
        if (DevCaches.Count == 0) return;

        if (!_dialogService.ShowConfirmation(
            "Purge globale des caches de développement",
            $"Attention : Vous êtes sur le point de vider tous les caches détectés ({TotalCacheSizeFormatted}).\n\nSouhaitez-vous continuer ?"))
        {
            return;
        }

        int success = 0;
        foreach (var c in DevCaches)
        {
            if (await _cacheCleaner.CleanCacheAsync(c)) success++;
        }

        _dialogService.ShowMessage("Nettoyage terminé", $"{success} cache(s) purgé(s).");
        await ScanDevCachesAsync();
    }

    [RelayCommand]
    public Task ScanStartupProgramsAsync()
    {
        return Task.Run(() =>
        {
            var items = StartupSoftwareScanner.ScanStartupItems();
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                StartupPrograms = new ObservableCollection<StartupProgramItem>(items);
            });
        });
    }

    private static DevToolItemDetails CreateDetails(InstalledSoftware s)
    {
        string cmd = s.DevTool switch
        {
            DevToolKind.DotNetSdk => "dotnet --version",
            DevToolKind.DotNetRuntime => "dotnet --list-runtimes",
            DevToolKind.DotNetFramework => "reg query \"HKLM\\SOFTWARE\\Microsoft\\NET Framework Setup\\NDP\\v4\\Full\" /v Release",
            DevToolKind.VisualStudio => "vswhere -all",
            DevToolKind.Git => "git --version",
            DevToolKind.NodeJs => "node --version",
            DevToolKind.Python => "python --version",
            DevToolKind.Rust => "rustc --version",
            DevToolKind.Go => "go version",
            DevToolKind.CMake => "cmake --version",
            DevToolKind.Ninja => "ninja --version",
            DevToolKind.Java => "java -version",
            _ => $"{s.Name.ToLowerInvariant()} --version"
        };

        string uninstallMethod = s.DevTool switch
        {
            DevToolKind.DotNetFramework => "Composant système protégé Windows (désinstallation impossible et proscrite).",
            DevToolKind.VisualStudio or DevToolKind.VisualStudioBuildTools => "Visual Studio Installer officiel (vs_installer.exe).",
            DevToolKind.DotNetSdk or DevToolKind.DotNetRuntime => "Désinstalleur officiel ou Paramètres Windows > Applications installées.",
            _ => s.HasUninstaller ? "Désinstalleur officiel enregistré." : "Gestionnaire de paquets ou suppression du répertoire d'installation."
        };

        string deps = s.DevTool switch
        {
            DevToolKind.DotNetSdk => "Requis pour compiler des projets C#, F#, VB.NET et solutions .NET modernes.",
            DevToolKind.DotNetRuntime => "Requis pour exécuter les applications et services ciblant cette version du framework.",
            DevToolKind.DotNetFramework => "Partagé par des milliers d'applications Windows traditionnelles.",
            DevToolKind.VcRedistributable => "Requis pour exécuter de multiples jeux et exécutables C++ (MSVCR / MSVCP).",
            DevToolKind.Python => "Utilisé par des scripts locaux, IA, pip et outils de build.",
            DevToolKind.NodeJs => "Requis pour npm, yarn, pnpm et développement web / TypeScript.",
            DevToolKind.Git => "Outil de contrôle de version essentiel.",
            _ => "Outil de compilation ou environnement d'exécution autonome."
        };

        return new DevToolItemDetails
        {
            Software = s,
            VerificationCommand = cmd,
            RecommendedUninstallMethod = uninstallMethod,
            KnownDependencies = deps
        };
    }

    [RelayCommand]
    private async Task TestCliCommandAsync()
    {
        if (SelectedDevTool == null) return;

        CliTestOutput = $"Exécution de : {SelectedDevTool.VerificationCommand}…";

        try
        {
            if (!Application.Uninstaller.CommandLineParser.TryParse(SelectedDevTool.VerificationCommand, out var exe, out var args))
            {
                CliTestOutput = "Commande invalide.";
                return;
            }

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                CliTestOutput = "Impossible de lancer le processus.";
                return;
            }

            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();
            await Task.WhenAll(outTask, errTask, process.WaitForExitAsync());

            var stdout = await outTask;
            var stderr = await errTask;

            var combined = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
            CliTestOutput = string.IsNullOrWhiteSpace(combined)
                ? $"Commande terminée avec le code de sortie {process.ExitCode} (aucune sortie texte)."
                : combined.Trim();
        }
        catch (Exception ex)
        {
            CliTestOutput = $"Erreur lors de l'exécution de la commande : {ex.Message}";
        }
    }
}
