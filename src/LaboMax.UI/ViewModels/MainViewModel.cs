using CommunityToolkit.Mvvm.ComponentModel;
using LaboMax.UI.Services;

namespace LaboMax.UI.ViewModels;

/// <summary>
/// Main ViewModel for application-wide state.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly ICoreServiceClient _coreClient;

    [ObservableProperty]
    private string _systemStatus = "Running";

    [ObservableProperty]
    private bool _isConnected = true;

    public MainViewModel(ICoreServiceClient coreClient)
    {
        _coreClient = coreClient;
    }
}

/// <summary>
/// Jobs page ViewModel.
/// </summary>
public partial class JobsViewModel : ObservableObject
{
    private readonly ICoreServiceClient _coreClient;

    public JobsViewModel(ICoreServiceClient coreClient)
    {
        _coreClient = coreClient;
    }
}

/// <summary>
/// Plugins page ViewModel.
/// </summary>
public partial class PluginsViewModel : ObservableObject
{
    private readonly ICoreServiceClient _coreClient;

    public PluginsViewModel(ICoreServiceClient coreClient)
    {
        _coreClient = coreClient;
    }
}

/// <summary>
/// Settings page ViewModel.
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    public SettingsViewModel()
    {
    }
}
