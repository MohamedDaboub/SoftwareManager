using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using Application.Analysis.Health;
using Application.Core.Models;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class AppHealthViewModel : ObservableObject
{
    private readonly IApplicationHealthService _healthService;
    private readonly IDialogService? _dialogService;
    private IReadOnlyList<InstalledSoftware>? _cachedSoftwareList;
    private CancellationTokenSource? _cts;

    [ObservableProperty]
    private int _selectedTabIndex = 0; // 0 = Verrous, 1 = Processus & RAM, 2 = Stabilité

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = "Prêt.";

    [ObservableProperty]
    private string _searchText = string.Empty;

    // ──────────────────────── 0. KPI ────────────────────────
    [ObservableProperty]
    private int _runningSoftwareCount;

    [ObservableProperty]
    private string _totalMemoryFormatted = "0 Mo";

    [ObservableProperty]
    private int _ghostProcessCount;

    [ObservableProperty]
    private int _averageStabilityScore = 100;

    // ──────────────────────── 1. Verrous & Restart Manager ────────────────────────
    [ObservableProperty]
    private string _lockTargetPath = string.Empty;

    [ObservableProperty]
    private FileLockDiagnostic? _currentLockDiagnostic;

    [ObservableProperty]
    private ObservableCollection<LockingProcessInfo> _lockingProcesses = new();

    // ──────────────────────── 2. Empreinte Mémoire & Processus ────────────────────────
    [ObservableProperty]
    private ObservableCollection<SoftwareAggregatedFootprint> _softwareFootprints = new();

    public ICollectionView FilteredFootprints { get; private set; }

    [ObservableProperty]
    private SoftwareAggregatedFootprint? _selectedFootprint;

    [ObservableProperty]
    private bool _onlyGhostProcesses;

    // ──────────────────────── 3. Journal de Stabilité & Plantages ────────────────────────
    [ObservableProperty]
    private ObservableCollection<SoftwareCrashEvent> _recentCrashes = new();

    public ICollectionView FilteredCrashes { get; private set; }

    [ObservableProperty]
    private InstalledSoftware? _selectedSoftwareForReport;

    [ObservableProperty]
    private SoftwareStabilityReport? _currentStabilityReport;

    [ObservableProperty]
    private ObservableCollection<InstalledSoftware> _availableSoftware = new();

    public AppHealthViewModel(
        IApplicationHealthService healthService,
        IDialogService? dialogService = null)
    {
        _healthService = healthService;
        _dialogService = dialogService;

        FilteredFootprints = CollectionViewSource.GetDefaultView(_softwareFootprints);
        FilteredFootprints.Filter = FilterFootprint;

        FilteredCrashes = CollectionViewSource.GetDefaultView(_recentCrashes);
        FilteredCrashes.Filter = FilterCrash;
    }

    public void LoadFromSoftware(IReadOnlyList<InstalledSoftware>? softwareList)
    {
        _cachedSoftwareList = softwareList;
        AvailableSoftware.Clear();
        if (softwareList != null)
        {
            foreach (var s in softwareList.OrderBy(s => s.Name))
                AvailableSoftware.Add(s);
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        FilteredFootprints.Refresh();
        FilteredCrashes.Refresh();
    }

    partial void OnOnlyGhostProcessesChanged(bool value)
    {
        FilteredFootprints.Refresh();
    }

    private bool FilterFootprint(object obj)
    {
        if (obj is not SoftwareAggregatedFootprint foot) return false;

        if (OnlyGhostProcesses && !foot.HasGhostProcesses) return false;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string q = SearchText.Trim();
            bool matches = foot.SoftwareName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           foot.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           foot.Processes.Any(p => p.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (!matches) return false;
        }

        return true;
    }

    private bool FilterCrash(object obj)
    {
        if (obj is not SoftwareCrashEvent crash) return false;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string q = SearchText.Trim();
            bool matches = crash.ApplicationName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           crash.FaultingModuleName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           (crash.LinkedSoftwareName != null && crash.LinkedSoftwareName.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (!matches) return false;
        }

        return true;
    }

    [RelayCommand]
    public async Task LoadAllAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        StatusMessage = "Diagnostic de l'activité, mémoire et journal des plantages...";

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        try
        {
            // 1. Process Footprints
            var footprints = await _healthService.GetSoftwareFootprintsAsync(_cachedSoftwareList, ct);
            SoftwareFootprints.Clear();
            long totalMemBytes = 0;
            int totalGhosts = 0;

            foreach (var f in footprints)
            {
                SoftwareFootprints.Add(f);
                totalMemBytes += f.TotalWorkingSetBytes;
                totalGhosts += f.GhostProcessCount;
            }

            RunningSoftwareCount = SoftwareFootprints.Count;
            TotalMemoryFormatted = FormatBytes(totalMemBytes);
            GhostProcessCount = totalGhosts;

            // 2. Crash Events
            var crashes = await _healthService.GetRecentCrashHistoryAsync(_cachedSoftwareList, 14, ct);
            RecentCrashes.Clear();
            foreach (var c in crashes)
                RecentCrashes.Add(c);

            // 3. Average Stability Score
            if (AvailableSoftware.Count > 0)
            {
                int totalScore = 0;
                foreach (var s in AvailableSoftware)
                {
                    int cCount = crashes.Count(c => c.LinkedSoftwareId == s.Id);
                    int sScore = cCount == 0 ? 100 : cCount == 1 ? 85 : cCount <= 4 ? 65 : 40;
                    totalScore += sScore;
                }
                AverageStabilityScore = totalScore / AvailableSoftware.Count;
            }
            else if (crashes.Count > 0)
            {
                int linkedAppsCrashed = crashes
                    .Select(c => string.IsNullOrWhiteSpace(c.LinkedSoftwareName) ? c.ApplicationName : c.LinkedSoftwareName)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();
                AverageStabilityScore = Math.Max(40, 100 - linkedAppsCrashed * 5);
            }
            else
            {
                AverageStabilityScore = 100;
            }

            StatusMessage = $"Diagnostic à jour : {RunningSoftwareCount} logiciels actifs ({TotalMemoryFormatted}), {GhostProcessCount} processus fantômes, {RecentCrashes.Count} plantages récents.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Diagnostic annulé.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur : {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            FilteredFootprints.Refresh();
            FilteredCrashes.Refresh();
        }
    }

    [RelayCommand]
    public async Task DiagnoseLocksAsync(string? path)
    {
        string target = string.IsNullOrWhiteSpace(path) ? LockTargetPath : path;
        if (string.IsNullOrWhiteSpace(target))
        {
            _dialogService?.ShowMessage("Chemin requis", "Veuillez renseigner ou sélectionner le chemin d'un fichier ou d'un dossier applicatif.", isError: false);
            return;
        }

        LockTargetPath = target;
        IsLoading = true;
        StatusMessage = "Analyse des verrous avec le Windows Restart Manager...";

        try
        {
            var diag = await _healthService.DiagnoseLocksAsync(target, _cachedSoftwareList);
            CurrentLockDiagnostic = diag;
            LockingProcesses.Clear();
            foreach (var p in diag.LockingProcesses)
                LockingProcesses.Add(p);

            StatusMessage = diag.DiagnosticMessage;
        }
        catch (Exception ex)
        {
            _dialogService?.ShowMessage("Erreur d'analyse", ex.Message, isError: true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task BrowseLockPathAsync()
    {
        string? selected = _dialogService?.ShowOpenFileDialog("Sélectionner un fichier à diagnostiquer", "Tous les fichiers (*.*)|*.*");
        if (!string.IsNullOrEmpty(selected))
        {
            LockTargetPath = selected;
            await DiagnoseLocksAsync(selected);
        }
    }

    [RelayCommand]
    public async Task CloseLockingProcessAsync(LockingProcessInfo? process)
    {
        if (process == null) return;

        if (process.IsProtected)
        {
            _dialogService?.ShowMessage("Processus protégé", $"Le processus {process.ProcessName} est sanctuarisé par le système d'exploitation et ne peut pas être arrêté.", isError: true);
            return;
        }

        bool confirm = _dialogService?.ShowConfirmation(
            "Arrêt gracieux du processus",
            $"Une demande d'arrêt propre va être envoyée à {process.ProcessName} (PID {process.ProcessId}).\n\nATTENTION : Assurez-vous d'avoir sauvegardé tous vos documents ouverts afin d'éviter toute perte de données.\n\nSouhaitez-vous continuer ?") ?? true;

        if (!confirm) return;

        bool closed = await _healthService.CloseLockingProcessAsync(process.ProcessId, force: false);
        if (closed)
        {
            LockingProcesses.Remove(process);
            StatusMessage = $"Processus {process.ProcessName} fermé gracieusement.";
            await DiagnoseLocksAsync(LockTargetPath);
        }
        else
        {
            bool forceKill = _dialogService?.ShowConfirmation(
                "Processus non réactif",
                $"Le processus {process.ProcessName} n'a pas répondu à la demande de fermeture standard.\n\nSouhaitez-vous forcer son arrêt immédiat ?") ?? false;

            if (forceKill)
            {
                bool killed = await _healthService.CloseLockingProcessAsync(process.ProcessId, force: true);
                if (killed)
                {
                    LockingProcesses.Remove(process);
                    StatusMessage = $"Processus {process.ProcessName} arrêté de force.";
                    await DiagnoseLocksAsync(LockTargetPath);
                }
                else
                {
                    _dialogService?.ShowMessage("Échec de l'arrêt", $"Impossible d'arrêter le processus {process.ProcessName}.", isError: true);
                }
            }
        }
    }

    [RelayCommand]
    public async Task TerminateGhostProcessAsync(SoftwareProcessFootprint? process)
    {
        if (process == null) return;

        bool confirm = _dialogService?.ShowConfirmation(
            "Arrêt du processus fantôme",
            $"Arrêter le processus d'arrière-plan {process.ProcessName} (PID {process.ProcessId}) ?\n\nMotif : {process.GhostReason ?? "Processus orphelin sans fenêtre"}") ?? true;

        if (!confirm) return;

        bool stopped = await _healthService.TerminateGhostProcessAsync(process.ProcessId);
        if (stopped)
        {
            StatusMessage = $"Processus fantôme {process.ProcessName} arrêté avec succès.";
            await LoadAllAsync();
        }
        else
        {
            _dialogService?.ShowMessage("Erreur", $"Impossible d'arrêter le processus {process.ProcessName}.", isError: true);
        }
    }

    [RelayCommand]
    public async Task GenerateStabilityReportAsync(InstalledSoftware? software)
    {
        if (software == null) return;

        SelectedSoftwareForReport = software;
        IsLoading = true;
        StatusMessage = $"Génération du rapport de stabilité pour {software.Name}...";

        try
        {
            CurrentStabilityReport = await _healthService.GenerateStabilityReportAsync(software);
            StatusMessage = $"Rapport généré pour {software.Name} : Indice {CurrentStabilityReport.StabilityScore}/100 ({CurrentStabilityReport.StabilityVerdict}).";
        }
        catch (Exception ex)
        {
            _dialogService?.ShowMessage("Erreur de rapport", ex.Message, isError: true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} o";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} Ko";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} Mo";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} Go";
    }
}
