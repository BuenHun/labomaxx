using LaboMax.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Controls;

namespace LaboMax.UI.Views;

/// <summary>
/// Main application window.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = App.Services.GetRequiredService<MainViewModel>();

        // Set default page
        NavigateToPage("Dashboard");
    }

    private void NavButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string tag)
        {
            NavigateToPage(tag);
        }
    }

    private void NavigateToPage(string pageTag)
    {
        var pageType = pageTag switch
        {
            "Dashboard" => typeof(DashboardPage),
            "Jobs" => typeof(JobsPage),
            "Plugins" => typeof(PluginsPage),
            "Logs" => typeof(LogsPage),
            "Safety" => typeof(SafetyBudgetPage),
            "Health" => typeof(HealthPage),
            "Settings" => typeof(SettingsPage),
            _ => typeof(DashboardPage)
        };

        MainFrame.Navigate(Activator.CreateInstance(pageType));
    }
}
