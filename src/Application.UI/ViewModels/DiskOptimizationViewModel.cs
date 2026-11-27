using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Application.Analysis.Compression;
using Application.Analysis.Duplicates;
using Application.Core.Models;
using Application.Storage;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class DiskOptimizationViewModel : ObservableObject
{
    private readonly IDuplicateFinderService _duplicateService;
    private readonly IFolderCompressionService _compressionService;
    private readonly IDialogService _dialogService;
    private CancellationTokenSource? _duplicateCts;
    private CancellationTokenSource? _compressionCts;

    [ObservableProperty]
    private string _activeSection = "duplicates"; // "duplicates" ou "compression"

    // ───────────────────────── 1. Détection de Doublons ─────────────────────────
    [ObservableProperty]
    private ObservableCollection<DuplicateGroup> _duplicateGroups = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private DuplicateGroup? _selectedGroup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private DuplicateFileItem? _selectedFile;

    public bool HasSelection => SelectedGroup != null || SelectedFile != null;

    [ObservableProperty]
    private bool _isScanningDuplicates;

    [ObservableProperty]
    private string _duplicateScanStatus = "Prêt à scanner les doublons.";

    [ObservableProperty]
    private double _duplicateScanProgress;

    [ObservableProperty]
    private int _scannedFilesCount;

    [ObservableProperty]
    private int _duplicateGroupsCount;

    [ObservableProperty]
    private int _totalDuplicateFilesCount;

    [ObservableProperty]
    private string _totalWastedSpaceFormatted = "0 o";

    [ObservableProperty]
    private int _differentFilesWithSameNameCount;

    [ObservableProperty]
    private ObservableCollection<string> _targetScanFolders = new();

    [ObservableProperty]
    private string _customFolderInput = "";

    // ───────────────────────── 2. Compression NTFS / CompactOS ─────────────────────────
    [ObservableProperty]
    private ObservableCollection<CompressibleFolderTarget> _compressibleFolders = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompressibleSelection))]
    private CompressibleFolderTarget? _selectedCompressibleFolder;

    public bool HasCompressibleSelection => SelectedCompressibleFolder != null;

    [ObservableProperty]
    private IReadOnlyList<CompressionAlgorithmInfo> _supportedAlgorithms = Array.Empty<CompressionAlgorithmInfo>();

    [ObservableProperty]
    private CompressionAlgorithmInfo? _selectedAlgorithm;

    [ObservableProperty]
    private bool _isCompressing;

    [ObservableProperty]
    private string _compressionStatusMessage = "Prêt pour la compression.";

    [ObservableProperty]
    private string _totalSavedBytesFormatted = "0 o";

    private List<InstalledSoftware> _cachedSoftware = new();

    public DiskOptimizationViewModel(
        IDuplicateFinderService duplicateService,
        IFolderCompressionService compressionService,
        IDialogService dialogService)
    {
        _duplicateService = duplicateService;
        _compressionService = compressionService;
        _dialogService = dialogService;

        SupportedAlgorithms = _compressionService.GetSupportedAlgorithms();
        SelectedAlgorithm = SupportedAlgorithms.FirstOrDefault(a => a.Algorithm == CompressionAlgorithm.Xpress8K)
                            ?? SupportedAlgorithms.FirstOrDefault();

        InitializeDefaultScanFolders();
    }

    private void InitializeDefaultScanFolders()
    {
        void AddIfExists(string path)
        {
            if (Directory.Exists(path) && !TargetScanFolders.Contains(path, StringComparer.OrdinalIgnoreCase))
                TargetScanFolders.Add(path);
        }

        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        AddIfExists(Path.Combine(user, "Downloads"));
        AddIfExists(Path.Combine(user, "Documents"));
        AddIfExists(Path.Combine(user, "Desktop"));
        AddIfExists(Path.Combine(user, "Videos"));
        AddIfExists(Path.Combine(user, "Music"));
    }

    public void LoadFromSoftware(IEnumerable<InstalledSoftware> softwareList)
    {
        _cachedSoftware = softwareList.ToList();
        PopulateCompressibleCandidates();
    }

    private void PopulateCompressibleCandidates()
    {
        if (IsCompressing) return;

        CompressibleFolders.Clear();
        var candidates = new List<string>();

        foreach (var sw in _cachedSoftware
                     .OrderByDescending(s => s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes ?? 0L))
        {
            if (!string.IsNullOrWhiteSpace(sw.InstallLocation) && Directory.Exists(sw.InstallLocation))
            {
                candidates.Add(sw.InstallLocation);
            }
        }

        // Ajouter les dossiers distincts
        foreach (var folder in candidates.Distinct(StringComparer.OrdinalIgnoreCase).Take(20))
        {
            var sw = _cachedSoftware.FirstOrDefault(s => string.Equals(s.InstallLocation, folder, StringComparison.OrdinalIgnoreCase));
            long sizeBytes = sw?.TotalEstimatedSpaceBytes ?? sw?.EstimatedSizeBytes ?? 0L;
            CompressibleFolders.Add(new CompressibleFolderTarget
            {
                FolderPath = folder,
                OriginalSizeBytes = sizeBytes,
                CompressedSizeBytes = sizeBytes,
                AssociatedSoftware = sw,
                IsProtected = false
            });
        }
    }

    // ───────────────────────── Commandes Doublons ─────────────────────────

    [RelayCommand]
    public void SwitchSection(string section)
    {
        ActiveSection = section;
    }

    [RelayCommand]
    public void AddCustomFolder()
    {
        if (string.IsNullOrWhiteSpace(CustomFolderInput)) return;

        var path = CustomFolderInput.Trim().Trim('"');
        if (Directory.Exists(path) && !TargetScanFolders.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            TargetScanFolders.Add(path);
            CustomFolderInput = "";
        }
        else
        {
            _dialogService.ShowMessage("Dossier introuvable", "Le chemin spécifié n'existe pas ou est déjà dans la liste.");
        }
    }

    [RelayCommand]
    public void RemoveTargetFolder(string? folder)
    {
        if (!string.IsNullOrWhiteSpace(folder))
            TargetScanFolders.Remove(folder);
    }

    [RelayCommand]
    public async Task StartDuplicateScanAsync()
    {
        if (IsScanningDuplicates) return;

        if (TargetScanFolders.Count == 0)
        {
            _dialogService.ShowMessage("Aucun dossier cible", "Veuillez ajouter au moins un dossier à analyser.");
            return;
        }

        _duplicateCts?.Cancel();
        _duplicateCts = new CancellationTokenSource();
        var ct = _duplicateCts.Token;

        IsScanningDuplicates = true;
        DuplicateScanProgress = 0;
        DuplicateScanStatus = "Démarrage de l'analyse des doublons...";

        try
        {
            var progress = new Progress<(int Scanned, int Found, string CurrentPath)>(p =>
            {
                ScannedFilesCount = p.Scanned;
                DuplicateScanStatus = $"Analyse ({p.Scanned} fichiers) : {Path.GetFileName(p.CurrentPath)}";
            });

            var result = await _duplicateService.FindDuplicatesAsync(
                TargetScanFolders,
                _cachedSoftware,
                progress,
                ct);

            DuplicateGroups = new ObservableCollection<DuplicateGroup>(result.Groups);
            ScannedFilesCount = result.ScannedFilesCount;
            DuplicateGroupsCount = result.DuplicateGroupsCount;
            TotalDuplicateFilesCount = result.TotalDuplicateFilesCount;
            TotalWastedSpaceFormatted = result.TotalWastedFormatted;
            DifferentFilesWithSameNameCount = result.DifferentFilesWithSameNameCount;

            DuplicateScanStatus = $"Scan terminé : {DuplicateGroupsCount} groupes de doublons identifiés ({TotalWastedSpaceFormatted} gaspillés).";
        }
        catch (OperationCanceledException)
        {
            DuplicateScanStatus = "Scan des doublons interrompu par l'utilisateur.";
        }
        catch (Exception ex)
        {
            DuplicateScanStatus = $"Erreur lors du scan : {ex.Message}";
        }
        finally
        {
            IsScanningDuplicates = false;
        }
    }

    [RelayCommand]
    public void CancelDuplicateScan()
    {
        _duplicateCts?.Cancel();
    }

    [RelayCommand]
    public void SelectGroup(DuplicateGroup? group)
    {
        SelectedGroup = group;
        SelectedFile = group?.Files.FirstOrDefault();
    }

    [RelayCommand]
    public void SelectFile(DuplicateFileItem? file)
    {
        SelectedFile = file;
    }

    [RelayCommand]
    public void CloseInspector()
    {
        SelectedGroup = null;
        SelectedFile = null;
        SelectedCompressibleFolder = null;
    }

    [RelayCommand]
    public void KeepNewestAll()
    {
        foreach (var g in DuplicateGroups)
        {
            g.KeepNewest();
        }
    }

    [RelayCommand]
    public void KeepOldestAll()
    {
        foreach (var g in DuplicateGroups)
        {
            g.KeepOldest();
        }
    }

    [RelayCommand]
    public void ClearSelectionsAll()
    {
        foreach (var g in DuplicateGroups)
        {
            g.ClearSelections();
        }
    }

    [RelayCommand]
    public async Task DeleteSelectedDuplicatesAsync()
    {
        var allSelected = DuplicateGroups
            .SelectMany(g => g.Files)
            .Where(f => f.IsSelectedForDeletion)
            .ToList();

        if (allSelected.Count == 0)
        {
            _dialogService.ShowMessage("Aucune sélection", "Veuillez cocher au moins un exemplaire de doublon à supprimer.");
            return;
        }

        long totalBytes = allSelected.Sum(f => f.SizeBytes);
        string formattedBytes = DuplicateFileItem.FormatBytes(totalBytes);

        bool confirmed = _dialogService.ShowConfirmation(
            "Confirmation de suppression des doublons",
            $"Vous êtes sur le point de supprimer {allSelected.Count} fichier(s) en double pour libérer environ {formattedBytes}.\n\n" +
            "Garanties de sécurité :\n" +
            "• Aucune DLL, pilote ou exécutable système ne sera touché.\n" +
            "• Les fichiers protégés par Windows sont exclus automatiquement.\n\n" +
            "Confirmez-vous la suppression définitive de ces fichiers ?");

        if (!confirmed) return;

        var result = await _duplicateService.DeleteSelectedDuplicatesAsync(allSelected);

        _dialogService.ShowMessage(
            "Nettoyage des doublons terminé",
            $"Résultat de l'opération :\n" +
            $"• Fichiers supprimés : {result.DeletedCount}\n" +
            $"• Espace libéré : {result.FreedFormatted}\n" +
            $"• Fichiers protégés ignorés : {result.SkippedProtectedCount}\n" +
            (result.FailedPaths.Count > 0 ? $"• Échecs : {result.FailedPaths.Count} fichier(s) verrouillé(s)." : ""));

        // Nettoyer les éléments supprimés de la liste
        foreach (var group in DuplicateGroups.ToList())
        {
            var remaining = group.Files.Where(f => File.Exists(f.FilePath)).ToList();
            if (remaining.Count <= 1)
            {
                DuplicateGroups.Remove(group);
            }
            else
            {
                group.Files.Clear();
                foreach (var r in remaining) group.Files.Add(r);
            }
        }

        DuplicateGroupsCount = DuplicateGroups.Count;
        TotalDuplicateFilesCount = DuplicateGroups.Sum(g => g.FileCount);
        TotalWastedSpaceFormatted = DuplicateFileItem.FormatBytes(DuplicateGroups.Sum(g => g.WastedSizeBytes));
    }

    // ───────────────────────── Commandes Compression ─────────────────────────

    [RelayCommand]
    public async Task AnalyzeSelectedFolderAsync(CompressibleFolderTarget? target)
    {
        var item = target ?? SelectedCompressibleFolder;
        if (item == null) return;

        CompressionStatusMessage = $"Mesure de l'espace pour {item.FolderName}...";

        try
        {
            var result = await _compressionService.AnalyzeFolderAsync(item.FolderPath, item.AssociatedSoftware);
            int idx = CompressibleFolders.IndexOf(item);
            if (idx >= 0)
            {
                CompressibleFolders[idx] = result;
            }
            SelectedCompressibleFolder = result;
            CompressionStatusMessage = $"Analyse terminée : {result.OriginalSizeFormatted} (Taille sur disque : {result.CompressedSizeFormatted}).";
        }
        catch (Exception ex)
        {
            CompressionStatusMessage = $"Erreur : {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task CompressSelectedFolderAsync(CompressibleFolderTarget? target)
    {
        var item = target ?? SelectedCompressibleFolder;
        if (item == null || SelectedAlgorithm == null) return;

        if (item.IsProtected)
        {
            _dialogService.ShowMessage("Dossier protégé", item.ProtectionReason ?? "Ce dossier ne peut pas être compressé.");
            return;
        }

        bool confirm = _dialogService.ShowConfirmation(
            "Confirmation de compression NTFS / CompactOS",
            $"Dossier cible : {item.FolderPath}\n" +
            $"Algorithme : {SelectedAlgorithm.DisplayName}\n\n" +
            $"Compromis : {SelectedAlgorithm.TradeoffNotice}\n\n" +
            "Les fichiers resteront immédiatement accessibles et exécutables en toute transparence par Windows.\n" +
            "Souhaitez-vous lancer la compression ?");

        if (!confirm) return;

        _compressionCts?.Cancel();
        _compressionCts = new CancellationTokenSource();

        IsCompressing = true;
        CompressionStatusMessage = $"Compression en cours avec {SelectedAlgorithm.DisplayName}...";

        try
        {
            var progress = new Progress<string>(msg => CompressionStatusMessage = msg);
            var result = await _compressionService.CompressFolderAsync(
                item.FolderPath,
                SelectedAlgorithm.Algorithm,
                progress,
                _compressionCts.Token);

            _dialogService.ShowMessage(
                result.Success ? "Compression terminée" : "Avertissement",
                result.Message ?? "Opération effectuée.");

            // Ré-analyser le dossier pour mesurer les chiffres exacts
            await AnalyzeSelectedFolderAsync(item);
        }
        catch (OperationCanceledException)
        {
            CompressionStatusMessage = "Compression interrompue.";
        }
        catch (Exception ex)
        {
            CompressionStatusMessage = $"Erreur : {ex.Message}";
        }
        finally
        {
            IsCompressing = false;
        }
    }

    [RelayCommand]
    public async Task DecompressSelectedFolderAsync(CompressibleFolderTarget? target)
    {
        var item = target ?? SelectedCompressibleFolder;
        if (item == null) return;

        bool confirm = _dialogService.ShowConfirmation(
            "Confirmation de décompression",
            $"Voulez-vous restaurer l'état non compressé standard du dossier suivant ?\n\n{item.FolderPath}");

        if (!confirm) return;

        IsCompressing = true;
        CompressionStatusMessage = "Décompression en cours...";

        try
        {
            var progress = new Progress<string>(msg => CompressionStatusMessage = msg);
            var result = await _compressionService.DecompressFolderAsync(item.FolderPath, progress);

            _dialogService.ShowMessage("Décompression", result.Message ?? "Opération effectuée.");
            await AnalyzeSelectedFolderAsync(item);
        }
        catch (Exception ex)
        {
            CompressionStatusMessage = $"Erreur : {ex.Message}";
        }
        finally
        {
            IsCompressing = false;
        }
    }

    [RelayCommand]
    public void CopyToClipboard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch { }
    }

    [RelayCommand]
    public void OpenInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var target = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(target) && Directory.Exists(target))
            {
                Process.Start("explorer.exe", target);
            }
        }
        catch { }
    }
}
