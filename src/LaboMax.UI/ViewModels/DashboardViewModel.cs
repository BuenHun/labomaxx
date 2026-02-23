using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaboMax.UI.Services;
using System.Collections.ObjectModel;

namespace LaboMax.UI.ViewModels;

/// <summary>
/// ViewModel for the Dashboard page.
/// </summary>
public partial class DashboardViewModel : ObservableObject
{
    private readonly ICoreServiceClient _coreClient;
    private readonly INotificationService _notifications;

    [ObservableProperty]
    private int _activeJobsCount;

    [ObservableProperty]
    private int _completedTodayCount;

    [ObservableProperty]
    private string _budgetPercent = "100%";

    [ObservableProperty]
    private int _pluginsActiveCount;

    [ObservableProperty]
    private bool _isLoading;

    public ObservableCollection<RecentJobItem> RecentJobs { get; } = new();

    public DashboardViewModel(
        ICoreServiceClient coreClient,
        INotificationService notifications)
    {
        _coreClient = coreClient;
        _notifications = notifications;
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            // Load dashboard data
            var stats = await _coreClient.GetDashboardStatsAsync();
            if (stats is not null)
            {
                ActiveJobsCount = stats.ActiveJobs;
                CompletedTodayCount = stats.CompletedToday;
                BudgetPercent = $"{stats.BudgetRemaining}%";
                PluginsActiveCount = stats.ActivePlugins;
            }

            // Load recent jobs
            var jobs = await _coreClient.GetRecentJobsAsync(10);
            RecentJobs.Clear();
            foreach (var job in jobs)
            {
                RecentJobs.Add(job);
            }
        }
        catch (Exception ex)
        {
            _notifications.ShowError($"Failed to load dashboard: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SubmitGoalAsync(string goalText)
    {
        try
        {
            var result = await _coreClient.SubmitGoalAsync(goalText);
            if (result.IsSuccess)
            {
                _notifications.ShowSuccess("Goal submitted successfully");
                await LoadAsync();
            }
            else
            {
                _notifications.ShowError($"Failed to submit goal: {result.Error}");
            }
        }
        catch (Exception ex)
        {
            _notifications.ShowError($"Failed to submit goal: {ex.Message}");
        }
    }
}

/// <summary>
/// Recent job display item.
/// </summary>
public class RecentJobItem
{
    public required string Id { get; init; }
    public required string Description { get; init; }
    public required string Status { get; init; }
    public required string Duration { get; init; }
    public required string StatusColor { get; init; }
}
