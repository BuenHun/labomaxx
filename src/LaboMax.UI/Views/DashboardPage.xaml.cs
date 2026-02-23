using LaboMax.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Controls;

namespace LaboMax.UI.Views;

/// <summary>
/// Dashboard page showing system overview.
/// </summary>
public partial class DashboardPage : Page
{
    private readonly DashboardViewModel _viewModel;

    public DashboardPage()
    {
        InitializeComponent();
        _viewModel = App.Services.GetRequiredService<DashboardViewModel>();
        DataContext = _viewModel;

        Loaded += async (s, e) => await _viewModel.LoadAsync();
    }

    private async void SubmitGoal_Click(object sender, RoutedEventArgs e)
    {
        var goalText = GoalInput.Text?.Trim();
        if (string.IsNullOrEmpty(goalText))
        {
            return;
        }

        await _viewModel.SubmitGoalAsync(goalText);
        GoalInput.Text = string.Empty;
    }
}
