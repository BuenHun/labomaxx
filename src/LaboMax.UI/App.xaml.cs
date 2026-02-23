using LaboMax.UI.Services;
using LaboMax.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;

namespace LaboMax.UI;

/// <summary>
/// LaboMax UI Application.
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    public static IServiceProvider Services => ((App)Current)._serviceProvider!;

    public App()
    {
        ConfigureServices();
    }

    private void ConfigureServices()
    {
        var services = new ServiceCollection();

        // Services
        services.AddSingleton<ICoreServiceClient, CoreServiceClient>();
        services.AddSingleton<INotificationService, NotificationService>();

        // ViewModels
        services.AddTransient<MainViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<JobsViewModel>();
        services.AddTransient<PluginsViewModel>();
        services.AddTransient<SettingsViewModel>();

        _serviceProvider = services.BuildServiceProvider();
    }
}
