using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Automation;
using Xunit;

namespace LaboMax.Tests.E2E;

public sealed class WinUiAppFixture : IAsyncLifetime
{
    private const string WindowTitle = "LaboMax - Autonomous Work Agent";
    private const int LaunchTimeoutSeconds = 30;

    public Process? Process { get; private set; }
    public AutomationElement? MainWindow { get; private set; }

    public async Task InitializeAsync()
    {
        var exePath = ResolveExePath();
        if (exePath is null)
        {
            throw new InvalidOperationException(
                "LaboMax.UI executable not found. Build the UI project or set LABOMAX_UI_EXE.");
        }

        Process = Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = true
        });

        if (Process is null)
        {
            throw new InvalidOperationException("Failed to start LaboMax.UI process.");
        }

        MainWindow = await WaitForMainWindowAsync().ConfigureAwait(false);
    }

    public Task DisposeAsync()
    {
        try
        {
            if (Process is not null && !Process.HasExited)
            {
                Process.CloseMainWindow();
                if (!Process.WaitForExit(2000))
                {
                    Process.Kill(true);
                }
            }
        }
        catch
        {
            // Best-effort cleanup.
        }

        return Task.CompletedTask;
    }

    private static string? ResolveExePath()
    {
        var overridePath = Environment.GetEnvironmentVariable("LABOMAX_UI_EXE");
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
        {
            return overridePath;
        }

        var root = Directory.GetCurrentDirectory();
        var uiBin = Path.Combine(root, "src", "LaboMax.UI", "bin");
        if (!Directory.Exists(uiBin))
        {
            return null;
        }

        var candidates = Directory.GetFiles(uiBin, "LaboMax.UI.exe", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();

        return candidates.FirstOrDefault();
    }

    private static async Task<AutomationElement> WaitForMainWindowAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(LaunchTimeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            var window = AutomationElement.RootElement.FindFirst(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.NameProperty, WindowTitle));

            if (window is not null)
            {
                return window;
            }

            await Task.Delay(250).ConfigureAwait(false);
        }

        throw new TimeoutException($"Main window '{WindowTitle}' did not appear within timeout.");
    }
}
