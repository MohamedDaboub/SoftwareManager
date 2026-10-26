using System.Runtime.InteropServices;
using Application.Storage;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISoftwareStorage _storage;
    private readonly IDialogService _dialogService;

    [ObservableProperty]
    private bool _autoCalculateSize;

    [ObservableProperty]
    private bool _confirmSensitiveActions;

    [ObservableProperty]
    private bool _checkUpdatesOnStartup;

    [ObservableProperty]
    private string _defaultExportDir = "";

    public string OsVersion => Environment.OSVersion.ToString();
    public string DotNetVersion => RuntimeInformation.FrameworkDescription;
    public string Architecture => RuntimeInformation.OSArchitecture.ToString();
    public string MachineName => Environment.MachineName;

    public SettingsViewModel(ISoftwareStorage storage, IDialogService dialogService)
    {
        _storage = storage;
        _dialogService = dialogService;
    }

    public async Task LoadSettingsAsync()
    {
        var settings = await _storage.LoadSettingsAsync();
        AutoCalculateSize = settings.AutoCalculateSizeOnSelection;
        ConfirmSensitiveActions = settings.ConfirmSensitiveActions;
        CheckUpdatesOnStartup = settings.CheckUpdatesOnStartup;
        DefaultExportDir = settings.DefaultExportDirectory;
    }

    [RelayCommand]
    public async Task SaveSettingsAsync()
    {
        var settings = new AppSettings
        {
            AutoCalculateSizeOnSelection = AutoCalculateSize,
            ConfirmSensitiveActions = ConfirmSensitiveActions,
            CheckUpdatesOnStartup = CheckUpdatesOnStartup,
            DefaultExportDirectory = DefaultExportDir
        };
        await _storage.SaveSettingsAsync(settings);
        _dialogService.ShowMessage("Paramètres enregistrés", "Vos préférences ont été sauvegardées avec succès.");
    }
}
