using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using Application.Analysis.Security;
using Application.Core.Models;
using Application.Security.Pua;
using Application.Security.Reputation;
using Application.Security.Signatures;
using Application.Storage;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class SecurityAuditViewModel : ObservableObject
{
    private readonly ISoftwareSecurityService _securityService;
    private readonly ISoftwareStorage _storage;
    private readonly IDialogService _dialogService;
    private List<SoftwareSecurityReport> _allReports = new();
    private CancellationTokenSource? _scanCts;

    [ObservableProperty]
    private ObservableCollection<SoftwareSecurityReport> _filteredReports = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private SoftwareSecurityReport? _selectedReport;

    public bool HasSelection => SelectedReport != null;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _progressText = "Prêt pour l'audit de sécurité.";

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _selectedFilter = "all";

    // Métriques de synthèse
    [ObservableProperty]
    private int _totalAudited;

    [ObservableProperty]
    private int _validCount;

    [ObservableProperty]
    private int _unsignedCount;

    [ObservableProperty]
    private int _invalidCount;

    [ObservableProperty]
    private int _puaCount;

    [ObservableProperty]
    private int _reputationFlaggedCount;

    [ObservableProperty]
    private bool _isReputationLoading;

    [ObservableProperty]
    private string? _reputationQueryMessage;

    public const string LegalDisclaimer = ReputationReport.LegalDisclaimer;

    public SecurityAuditViewModel(
        ISoftwareSecurityService securityService,
        ISoftwareStorage storage,
        IDialogService dialogService)
    {
        _securityService = securityService;
        _storage = storage;
        _dialogService = dialogService;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnSelectedFilterChanged(string value) => ApplyFilter();

    /// <summary>
    /// Synchronise la vue avec la liste actuelle des logiciels tout en préservant les rapports déjà analysés.
    /// </summary>
    public void LoadInitialSoftware(IEnumerable<InstalledSoftware> softwareList)
    {
        var existingById = _allReports
            .Where(r => r.IsAnalyzed)
            .ToDictionary(r => r.Software.Id, StringComparer.OrdinalIgnoreCase);

        var list = softwareList.ToList();
        _allReports = list.Select(s =>
        {
            if (existingById.TryGetValue(s.Id, out var analyzed))
            {
                return analyzed;
            }
            return new SoftwareSecurityReport
            {
                Software = s,
                MainExecutablePath = _securityService.FindMainExecutable(s),
                IsAnalyzed = false
            };
        }).ToList();

        UpdateCounts();
        ApplyFilter();
    }

    [RelayCommand]
    public async Task StartFullAuditAsync(IEnumerable<InstalledSoftware>? softwareList = null)
    {
        if (IsScanning) return;

        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        IsScanning = true;
        ProgressPercent = 0;
        ProgressText = "Démarrage de l'audit de sécurité...";

        try
        {
            var targets = softwareList?.ToList() ?? _allReports.Select(r => r.Software).ToList();
            if (targets.Count == 0)
            {
                ProgressText = "Aucun logiciel à auditer.";
                return;
            }

            var progress = new Progress<(int Current, int Total, string CurrentName)>(p =>
            {
                ProgressPercent = (double)p.Current / p.Total * 100.0;
                ProgressText = $"Analyse ({p.Current}/{p.Total}) : {p.CurrentName}";
            });

            var results = await _securityService.AuditBatchAsync(targets, progress, ct);
            _allReports = results.ToList();

            UpdateCounts();
            ApplyFilter();

            ProgressText = $"Audit terminé : {_allReports.Count} logiciels inspectés.";
        }
        catch (OperationCanceledException)
        {
            ProgressText = "Audit de sécurité interrompu.";
        }
        catch (Exception ex)
        {
            ProgressText = $"Erreur lors de l'audit : {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    public void CancelAudit()
    {
        _scanCts?.Cancel();
    }

    [RelayCommand]
    public void SelectReport(SoftwareSecurityReport? report)
    {
        SelectedReport = report;
    }

    [RelayCommand]
    public void CloseInspector()
    {
        SelectedReport = null;
    }

    [RelayCommand]
    public void SetFilter(string filter)
    {
        SelectedFilter = filter;
    }

    [RelayCommand]
    public async Task QueryVirusTotalAsync()
    {
        if (SelectedReport == null || string.IsNullOrWhiteSpace(SelectedReport.Sha256))
        {
            _dialogService.ShowMessage("Calcul requis", "Veuillez d'abord sélectionner un exécutable dont l'empreinte SHA-256 est calculée.");
            return;
        }

        var settings = await _storage.LoadSettingsAsync();

        // 1. Vérification du consentement préalable
        if (!settings.VirusTotalConsentGiven)
        {
            bool accept = _dialogService.ShowConfirmation(
                "Protection de la vie privée — Consultation VirusTotal",
                "L'interrogation du service de réputation en ligne transmet STRICTEMENT l'empreinte de hachage SHA-256 du fichier sélectionné.\n\n" +
                "• Aucun binaire exécutable n'est téléversé.\n" +
                "• Aucune donnée nominative n'est envoyée.\n" +
                "• Seul l'indicateur de réputation public sera retourné.\n\n" +
                "Consentez-vous à interroger le service VirusTotal pour cette empreinte ?");

            if (!accept) return;

            settings.VirusTotalConsentGiven = true;
            await _storage.SaveSettingsAsync(settings);
        }

        // 2. Vérification de la clé API
        if (string.IsNullOrWhiteSpace(settings.VirusTotalApiKey))
        {
            _dialogService.ShowMessage(
                "Clé API VirusTotal manquante",
                "Pour interroger l'API VirusTotal, veuillez renseigner votre clé gratuite dans l'onglet Paramètres.\n\n" +
                "Vous pouvez créer un compte gratuitement sur virustotal.com pour obtenir votre clé personnelle.");
            return;
        }

        IsReputationLoading = true;
        ReputationQueryMessage = "Interrogation de l'API VirusTotal en cours...";

        try
        {
            var repReport = await _securityService.VirusTotalClient.CheckHashAsync(
                SelectedReport.Sha256,
                settings.VirusTotalApiKey,
                settings.VirusTotalConsentGiven);

            // Mettre à jour le rapport sélectionné
            var updated = SelectedReport with { Reputation = repReport };
            int idx = _allReports.FindIndex(r => r.Software.Id == updated.Software.Id);
            if (idx >= 0)
            {
                _allReports[idx] = updated;
            }

            SelectedReport = updated;
            UpdateCounts();
            ApplyFilter();

            ReputationQueryMessage = repReport.VerdictLabel;
        }
        catch (Exception ex)
        {
            ReputationQueryMessage = $"Erreur : {ex.Message}";
        }
        finally
        {
            IsReputationLoading = false;
        }
    }

    [RelayCommand]
    public void ToggleFalsePositive(SoftwareSecurityReport? report)
    {
        var target = report ?? SelectedReport;
        if (target?.Software == null) return;

        bool currentlyWhitelisted = _securityService.PuaDetector.IsMarkedAsFalsePositive(target.Software.Id);
        if (currentlyWhitelisted)
        {
            _securityService.PuaDetector.UnmarkFalsePositive(target.Software.Id);
        }
        else
        {
            _securityService.PuaDetector.MarkAsFalsePositive(target.Software.Id);
        }

        // Ré-analyser la règle PUA pour ce logiciel
        var newPua = _securityService.PuaDetector.Analyze(target.Software);
        var updated = target with { PuaAlert = newPua };

        int idx = _allReports.FindIndex(r => r.Software.Id == updated.Software.Id);
        if (idx >= 0)
        {
            _allReports[idx] = updated;
        }

        if (SelectedReport?.Software.Id == updated.Software.Id)
        {
            SelectedReport = updated;
        }

        UpdateCounts();
        ApplyFilter();
    }

    [RelayCommand]
    public void CopyToClipboard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
        }
        catch { }
    }

    [RelayCommand]
    public void OpenVirusTotalWeb(string? sha256)
    {
        var hash = sha256 ?? SelectedReport?.Sha256;
        if (string.IsNullOrWhiteSpace(hash)) return;

        try
        {
            Process.Start(new ProcessStartInfo($"https://www.virustotal.com/gui/file/{hash}") { UseShellExecute = true });
        }
        catch { }
    }

    private void UpdateCounts()
    {
        TotalAudited = _allReports.Count(r => r.IsAnalyzed);
        ValidCount = _allReports.Count(r => r.Signature?.Status == AuthenticodeStatus.Valid);
        UnsignedCount = _allReports.Count(r => r.Signature?.Status == AuthenticodeStatus.Unsigned);
        InvalidCount = _allReports.Count(r => r.Signature?.Status == AuthenticodeStatus.Invalid);
        PuaCount = _allReports.Count(r => r.PuaAlert != null && !r.PuaAlert.IsWhitelisted);
        ReputationFlaggedCount = _allReports.Count(r => r.Reputation?.Verdict == ReputationVerdict.Suspicious || r.Reputation?.Verdict == ReputationVerdict.Malicious);
    }

    private void ApplyFilter()
    {
        IEnumerable<SoftwareSecurityReport> query = _allReports;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var q = SearchText.Trim().ToLowerInvariant();
            query = query.Where(r =>
                (r.Software.Name?.ToLowerInvariant().Contains(q) == true) ||
                (r.Software.Publisher?.ToLowerInvariant().Contains(q) == true) ||
                (r.Signature?.Publisher?.ToLowerInvariant().Contains(q) == true) ||
                (r.Sha256?.ToLowerInvariant().Contains(q) == true));
        }

        query = SelectedFilter switch
        {
            "valid" => query.Where(r => r.Signature?.Status == AuthenticodeStatus.Valid),
            "unsigned" => query.Where(r => r.Signature?.Status == AuthenticodeStatus.Unsigned),
            "invalid" => query.Where(r => r.Signature?.Status == AuthenticodeStatus.Invalid),
            "pua" => query.Where(r => r.PuaAlert != null && !r.PuaAlert.IsWhitelisted),
            "reputation" => query.Where(r => r.Reputation?.Verdict == ReputationVerdict.Suspicious || r.Reputation?.Verdict == ReputationVerdict.Malicious),
            _ => query
        };

        FilteredReports = new ObservableCollection<SoftwareSecurityReport>(query);
    }
}
