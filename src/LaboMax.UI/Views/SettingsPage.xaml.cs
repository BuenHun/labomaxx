using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LaboMax.UI.Views;

public partial class SettingsPage : Page
{
    private readonly HttpClient _httpClient;

    public SettingsPage()
    {
        InitializeComponent();
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri("http://localhost:5001"),
            Timeout = TimeSpan.FromSeconds(10)
        };

        Loaded += SettingsPage_Loaded;
    }

    private async void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshLlmStatusAsync();
        await RefreshCoreStatusAsync();
    }

    private async Task RefreshLlmStatusAsync()
    {
        try
        {
            var response = await _httpClient.GetAsync("/api/settings/llm");
            if (response.IsSuccessStatusCode)
            {
                var status = await response.Content.ReadFromJsonAsync<LlmStatusResponse>();
                if (status != null)
                {
                    UpdateLlmStatusUI(status);
                }
            }
        }
        catch
        {
            // Core service might not be running
        }
    }

    private async Task RefreshCoreStatusAsync()
    {
        try
        {
            var response = await _httpClient.GetAsync("/health");
            if (response.IsSuccessStatusCode)
            {
                CoreStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)); // Green
                CoreStatusText.Text = "Connected - Service is running";
            }
            else
            {
                CoreStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36)); // Red
                CoreStatusText.Text = "Error - Service returned " + response.StatusCode;
            }
        }
        catch
        {
            CoreStatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36)); // Red
            CoreStatusText.Text = "Disconnected - Start Core service first";
        }
    }

    private void UpdateLlmStatusUI(LlmStatusResponse status)
    {
        if (status.HasOpenAiKey)
        {
            OpenAiDot.Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)); // Green
            OpenAiStatusLabel.Text = "OpenAI: Configured";
        }
        else
        {
            OpenAiDot.Fill = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)); // Gray
            OpenAiStatusLabel.Text = "OpenAI: Not configured";
        }

        if (status.HasAnthropicKey)
        {
            AnthropicDot.Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)); // Green
            AnthropicStatusLabel.Text = "Anthropic: Configured";
        }
        else
        {
            AnthropicDot.Fill = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)); // Gray
            AnthropicStatusLabel.Text = "Anthropic: Not configured";
        }

        // Set combo box based on default provider
        ProviderCombo.SelectedIndex = status.DefaultProvider switch
        {
            "openai" => 1,
            "anthropic" => 2,
            _ => 0 // ollama
        };
    }

    private async void SaveOpenAiKey_Click(object sender, RoutedEventArgs e)
    {
        var key = OpenAiKeyBox.Password;
        if (string.IsNullOrWhiteSpace(key))
        {
            OpenAiStatus.Text = "Please enter an API key";
            OpenAiStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
            return;
        }

        try
        {
            SaveOpenAiBtn.IsEnabled = false;
            var response = await _httpClient.PostAsJsonAsync("/api/settings/llm/openai", new { ApiKey = key });

            if (response.IsSuccessStatusCode)
            {
                OpenAiStatus.Text = "API key saved successfully";
                OpenAiStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                OpenAiKeyBox.Clear();
                await RefreshLlmStatusAsync();
            }
            else
            {
                OpenAiStatus.Text = "Failed to save API key";
                OpenAiStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
            }
        }
        catch (Exception ex)
        {
            OpenAiStatus.Text = "Error: " + ex.Message;
            OpenAiStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
        }
        finally
        {
            SaveOpenAiBtn.IsEnabled = true;
        }
    }

    private async void SaveAnthropicKey_Click(object sender, RoutedEventArgs e)
    {
        var key = AnthropicKeyBox.Password;
        if (string.IsNullOrWhiteSpace(key))
        {
            AnthropicStatus.Text = "Please enter an API key";
            AnthropicStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
            return;
        }

        try
        {
            SaveAnthropicBtn.IsEnabled = false;
            var response = await _httpClient.PostAsJsonAsync("/api/settings/llm/anthropic", new { ApiKey = key });

            if (response.IsSuccessStatusCode)
            {
                AnthropicStatus.Text = "API key saved successfully";
                AnthropicStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                AnthropicKeyBox.Clear();
                await RefreshLlmStatusAsync();
            }
            else
            {
                AnthropicStatus.Text = "Failed to save API key";
                AnthropicStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
            }
        }
        catch (Exception ex)
        {
            AnthropicStatus.Text = "Error: " + ex.Message;
            AnthropicStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
        }
        finally
        {
            SaveAnthropicBtn.IsEnabled = true;
        }
    }

    private async void RefreshStatus_Click(object sender, RoutedEventArgs e)
    {
        RefreshStatusBtn.IsEnabled = false;
        await RefreshCoreStatusAsync();
        await RefreshLlmStatusAsync();
        RefreshStatusBtn.IsEnabled = true;
    }
}

public class LlmStatusResponse
{
    public bool HasOpenAiKey { get; set; }
    public bool HasAnthropicKey { get; set; }
    public string DefaultProvider { get; set; } = "none";
}
