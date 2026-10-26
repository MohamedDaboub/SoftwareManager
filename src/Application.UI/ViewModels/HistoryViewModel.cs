using System.Collections.ObjectModel;
using Application.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class HistoryViewModel : ObservableObject
{
    private readonly ISoftwareStorage _storage;

    [ObservableProperty]
    private ObservableCollection<ScanHistoryRecord> _scanHistory = new();

    [ObservableProperty]
    private ObservableCollection<UninstallLogRecord> _uninstallLogs = new();

    public HistoryViewModel(ISoftwareStorage storage)
    {
        _storage = storage;
    }

    [RelayCommand]
    public async Task RefreshLogsAsync()
    {
        var scans = await _storage.GetScanHistoryAsync();
        var logs = await _storage.GetUninstallLogsAsync();

        ScanHistory = new ObservableCollection<ScanHistoryRecord>(scans.OrderByDescending(s => s.Timestamp));
        UninstallLogs = new ObservableCollection<UninstallLogRecord>(logs.OrderByDescending(l => l.Timestamp));
    }
}
