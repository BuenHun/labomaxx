using System.Net.Http;
using System.Net.Http.Json;
using LaboMax.Shared;
using LaboMax.UI.ViewModels;
using System.Linq;

namespace LaboMax.UI.Services;

/// <summary>
/// Client for communicating with Core service.
/// </summary>
public interface ICoreServiceClient
{
    Task<DashboardStats?> GetDashboardStatsAsync();
    Task<List<RecentJobItem>> GetRecentJobsAsync(int count);
    Task<Result<string>> SubmitGoalAsync(string goalText);
}

/// <summary>
/// HTTP client for Core service.
/// </summary>
public class CoreServiceClient : ICoreServiceClient
{
    private readonly HttpClient _httpClient;

    public CoreServiceClient()
    {
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:5001"),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public async Task<DashboardStats?> GetDashboardStatsAsync()
    {
        try
        {
            var response = await _httpClient.GetAsync("/api/dashboard/stats");
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<DashboardStats>();
            }
        }
        catch
        {
            // Return mock data for now
        }

        return new DashboardStats
        {
            ActiveJobs = 0,
            CompletedToday = 0,
            BudgetRemaining = 100,
            ActivePlugins = 0
        };
    }

    public async Task<List<RecentJobItem>> GetRecentJobsAsync(int count)
    {
        try
        {
            var response = await _httpClient.GetAsync($"/api/jobs/recent?count={count}");
            if (response.IsSuccessStatusCode)
            {
                var items = await response.Content.ReadFromJsonAsync<List<JobApiResponse>>();
                return items?.Select(j => new RecentJobItem
                {
                    Id = j.Id,
                    Description = j.Title,
                    Status = j.Status,
                    Duration = j.Time,
                    StatusColor = j.Status switch
                    {
                        "Completed" => "#4CAF50",
                        "Failed" => "#F44336",
                        "Running" => "#2196F3",
                        "Planning" => "#FF9800",
                        _ => "#888888"
                    }
                }).ToList() ?? [];
            }
        }
        catch
        {
            // Return empty for now
        }

        return [];
    }

    private class JobApiResponse
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Status { get; set; } = "";
        public string Time { get; set; } = "";
    }

    public async Task<Result<string>> SubmitGoalAsync(string goalText)
    {
        try
        {
            var request = new { Description = goalText };
            var response = await _httpClient.PostAsJsonAsync("/api/goals", request);

            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<SubmitGoalResponse>();
                return result?.JobId ?? Guid.NewGuid().ToString();
            }

            return Error.ExternalService("Core", $"Failed: {response.StatusCode}");
        }
        catch (Exception ex)
        {
            return Error.ExternalService("Core", ex.Message);
        }
    }
}

/// <summary>
/// Dashboard statistics.
/// </summary>
public class DashboardStats
{
    public int ActiveJobs { get; set; }
    public int CompletedToday { get; set; }
    public int BudgetRemaining { get; set; }
    public int ActivePlugins { get; set; }
}

/// <summary>
/// Submit goal response.
/// </summary>
public class SubmitGoalResponse
{
    public string? JobId { get; set; }
}
