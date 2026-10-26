using System.Collections.ObjectModel;
using System.Diagnostics;
using Application.Core.Models;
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

    [ObservableProperty]
    private ObservableCollection<DevToolItemDetails> _dotNetSdks = new();

    [ObservableProperty]
    private ObservableCollection<DevToolItemDetails> _dotNetRuntimes = new();

    [ObservableProperty]
    private ObservableCollection<DevToolItemDetails> _visualStudioInstances = new();

    [ObservableProperty]
    private ObservableCollection<DevToolItemDetails> _compilersAndCli = new();

    [ObservableProperty]
    private DevToolItemDetails? _selectedDevTool;

    [ObservableProperty]
    private string _cliTestOutput = "";

    public DevToolsViewModel(IDialogService dialogService)
    {
        _dialogService = dialogService;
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
            var parts = SelectedDevTool.VerificationCommand.Split(' ', 2);
            var exe = parts[0];
            var args = parts.Length > 1 ? parts[1] : "";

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

            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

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
