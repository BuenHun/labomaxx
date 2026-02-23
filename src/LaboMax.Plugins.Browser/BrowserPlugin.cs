using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace LaboMax.Plugins.Browser;

/// <summary>
/// Browser automation plugin using Playwright.
/// Provides web scraping, navigation, and interaction capabilities.
/// </summary>
[Plugin("browser", "Browser Automation", "1.0.0")]
public sealed class BrowserPlugin : PluginBase, IAsyncDisposable
{
    private readonly ILogger<BrowserPlugin> _logger;
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private IBrowserContext? _context;
    private IPage? _currentPage;
    private bool _headless = true;
    private string _browserType = "chromium";

    public BrowserPlugin(ILogger<BrowserPlugin> logger)
    {
        _logger = logger;
    }

    public override async Task<Result<Unit>> InitializeAsync(
        IReadOnlyDictionary<string, string> config,
        CancellationToken ct = default)
    {
        try
        {
            if (config.TryGetValue("headless", out var headlessStr))
                _headless = bool.Parse(headlessStr);

            if (config.TryGetValue("browser", out var browser))
                _browserType = browser.ToLowerInvariant();

            _playwright = await Playwright.CreateAsync();

            var launchOptions = new BrowserTypeLaunchOptions
            {
                Headless = _headless,
                Args = new[] { "--disable-blink-features=AutomationControlled" }
            };

            _browser = _browserType switch
            {
                "firefox" => await _playwright.Firefox.LaunchAsync(launchOptions),
                "webkit" => await _playwright.Webkit.LaunchAsync(launchOptions),
                _ => await _playwright.Chromium.LaunchAsync(launchOptions)
            };

            _context = await _browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = 1920, Height = 1080 },
                UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36"
            });

            _currentPage = await _context.NewPageAsync();

            _logger.LogInformation("Browser plugin initialized: {Browser}, Headless: {Headless}",
                _browserType, _headless);

            return Result.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize browser plugin");
            return Error.Internal($"Failed to initialize browser: {ex.Message}");
        }
    }

    /// <summary>
    /// Navigate to a URL.
    /// </summary>
    [PluginAction("navigate", "Navigate to a URL", RiskLevel.Low)]
    public async Task<Result<NavigateResult>> NavigateAsync(
        NavigateInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Url))
            return Error.Validation("URL is required");

        try
        {
            var response = await _currentPage.GotoAsync(input.Url, new PageGotoOptions
            {
                WaitUntil = input.WaitUntil switch
                {
                    "domcontentloaded" => WaitUntilState.DOMContentLoaded,
                    "networkidle" => WaitUntilState.NetworkIdle,
                    _ => WaitUntilState.Load
                },
                Timeout = input.Timeout
            });

            var title = await _currentPage.TitleAsync();
            var url = _currentPage.Url;

            _logger.LogInformation("Navigated to {Url}", url);

            return new NavigateResult
            {
                Url = url,
                Title = title,
                StatusCode = response?.Status ?? 0
            };
        }
        catch (TimeoutException)
        {
            return Error.Timeout("Navigation timed out");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Navigation failed: {Url}", input.Url);
            return Error.External($"Navigation failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Click on an element.
    /// </summary>
    [PluginAction("click", "Click on an element", RiskLevel.Low)]
    public async Task<Result<ClickResult>> ClickAsync(
        ClickInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Selector))
            return Error.Validation("Selector is required");

        try
        {
            await _currentPage.ClickAsync(input.Selector, new PageClickOptions
            {
                Timeout = input.Timeout,
                Button = input.Button switch
                {
                    "right" => MouseButton.Right,
                    "middle" => MouseButton.Middle,
                    _ => MouseButton.Left
                },
                ClickCount = input.ClickCount
            });

            _logger.LogDebug("Clicked element: {Selector}", input.Selector);

            return new ClickResult { Success = true, Selector = input.Selector };
        }
        catch (TimeoutException)
        {
            return Error.Timeout($"Element not found: {input.Selector}");
        }
        catch (Exception ex)
        {
            return Error.External($"Click failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Type text into an element.
    /// </summary>
    [PluginAction("type", "Type text into an element", RiskLevel.Low)]
    public async Task<Result<TypeResult>> TypeAsync(
        TypeInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Selector))
            return Error.Validation("Selector is required");

        try
        {
            if (input.Clear)
            {
                await _currentPage.FillAsync(input.Selector, "");
            }

            var locator = _currentPage.Locator(input.Selector);
            await locator.PressSequentiallyAsync(input.Text ?? "", new LocatorPressSequentiallyOptions
            {
                Delay = input.Delay,
                Timeout = input.Timeout
            });

            _logger.LogDebug("Typed into element: {Selector}", input.Selector);

            return new TypeResult { Success = true, Selector = input.Selector };
        }
        catch (TimeoutException)
        {
            return Error.Timeout($"Element not found: {input.Selector}");
        }
        catch (Exception ex)
        {
            return Error.External($"Type failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Fill a form field.
    /// </summary>
    [PluginAction("fill", "Fill a form field", RiskLevel.Low)]
    public async Task<Result<FillResult>> FillAsync(
        FillInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Selector))
            return Error.Validation("Selector is required");

        try
        {
            await _currentPage.FillAsync(input.Selector, input.Value ?? "", new PageFillOptions
            {
                Timeout = input.Timeout
            });

            return new FillResult { Success = true, Selector = input.Selector };
        }
        catch (TimeoutException)
        {
            return Error.Timeout($"Element not found: {input.Selector}");
        }
        catch (Exception ex)
        {
            return Error.External($"Fill failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Get text content of an element.
    /// </summary>
    [PluginAction("get_text", "Get text content of an element", RiskLevel.Low)]
    public async Task<Result<GetTextResult>> GetTextAsync(
        GetTextInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Selector))
            return Error.Validation("Selector is required");

        try
        {
            var text = await _currentPage.TextContentAsync(input.Selector, new PageTextContentOptions
            {
                Timeout = input.Timeout
            });

            return new GetTextResult { Text = text ?? "", Selector = input.Selector };
        }
        catch (TimeoutException)
        {
            return Error.Timeout($"Element not found: {input.Selector}");
        }
        catch (Exception ex)
        {
            return Error.External($"Get text failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Get HTML content of the page or an element.
    /// </summary>
    [PluginAction("get_html", "Get HTML content", RiskLevel.Low)]
    public async Task<Result<GetHtmlResult>> GetHtmlAsync(
        GetHtmlInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        try
        {
            string html;
            if (string.IsNullOrWhiteSpace(input.Selector))
            {
                html = await _currentPage.ContentAsync();
            }
            else
            {
                var element = await _currentPage.QuerySelectorAsync(input.Selector);
                if (element is null)
                    return Error.NotFound($"Element not found: {input.Selector}");

                html = input.Outer
                    ? await element.EvaluateAsync<string>("el => el.outerHTML")
                    : await element.InnerHTMLAsync();
            }

            return new GetHtmlResult { Html = html, Selector = input.Selector };
        }
        catch (Exception ex)
        {
            return Error.External($"Get HTML failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Take a screenshot.
    /// </summary>
    [PluginAction("screenshot", "Take a screenshot", RiskLevel.Low)]
    public async Task<Result<ScreenshotResult>> ScreenshotAsync(
        ScreenshotInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        try
        {
            var options = new PageScreenshotOptions
            {
                FullPage = input.FullPage,
                Type = input.Format switch
                {
                    "jpeg" => ScreenshotType.Jpeg,
                    _ => ScreenshotType.Png
                }
            };

            if (!string.IsNullOrWhiteSpace(input.Path))
            {
                options.Path = input.Path;
            }

            var bytes = await _currentPage.ScreenshotAsync(options);

            _logger.LogInformation("Screenshot taken: {Bytes} bytes", bytes.Length);

            return new ScreenshotResult
            {
                Path = input.Path,
                Base64 = input.ReturnBase64 ? Convert.ToBase64String(bytes) : null,
                Size = bytes.Length
            };
        }
        catch (Exception ex)
        {
            return Error.External($"Screenshot failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Wait for an element.
    /// </summary>
    [PluginAction("wait_for", "Wait for an element", RiskLevel.Low)]
    public async Task<Result<WaitResult>> WaitForAsync(
        WaitInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Selector))
            return Error.Validation("Selector is required");

        try
        {
            var element = await _currentPage.WaitForSelectorAsync(input.Selector, new PageWaitForSelectorOptions
            {
                State = input.State switch
                {
                    "hidden" => WaitForSelectorState.Hidden,
                    "detached" => WaitForSelectorState.Detached,
                    "attached" => WaitForSelectorState.Attached,
                    _ => WaitForSelectorState.Visible
                },
                Timeout = input.Timeout
            });

            return new WaitResult
            {
                Found = element is not null,
                Selector = input.Selector
            };
        }
        catch (TimeoutException)
        {
            return new WaitResult { Found = false, Selector = input.Selector };
        }
        catch (Exception ex)
        {
            return Error.External($"Wait failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Execute JavaScript.
    /// </summary>
    [PluginAction("execute_script", "Execute JavaScript", RiskLevel.Medium)]
    public async Task<Result<ScriptResult>> ExecuteScriptAsync(
        ScriptInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Script))
            return Error.Validation("Script is required");

        try
        {
            var result = await _currentPage.EvaluateAsync<object>(input.Script);

            return new ScriptResult
            {
                Result = result?.ToString(),
                Success = true
            };
        }
        catch (Exception ex)
        {
            return Error.External($"Script execution failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Query multiple elements.
    /// </summary>
    [PluginAction("query_all", "Query multiple elements", RiskLevel.Low)]
    public async Task<Result<QueryAllResult>> QueryAllAsync(
        QueryAllInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Selector))
            return Error.Validation("Selector is required");

        try
        {
            var elements = await _currentPage.QuerySelectorAllAsync(input.Selector);
            var results = new List<ElementInfo>();

            foreach (var element in elements.Take(input.Limit))
            {
                var text = await element.TextContentAsync();
                var tagName = await element.EvaluateAsync<string>("el => el.tagName");

                results.Add(new ElementInfo
                {
                    Text = text?.Trim() ?? "",
                    TagName = tagName?.ToLowerInvariant() ?? ""
                });
            }

            return new QueryAllResult
            {
                Count = elements.Count,
                Elements = results.ToArray()
            };
        }
        catch (Exception ex)
        {
            return Error.External($"Query failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Select an option from a dropdown.
    /// </summary>
    [PluginAction("select", "Select dropdown option", RiskLevel.Low)]
    public async Task<Result<SelectResult>> SelectAsync(
        SelectInput input,
        CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        if (string.IsNullOrWhiteSpace(input.Selector))
            return Error.Validation("Selector is required");

        try
        {
            var selected = input.Value is not null
                ? await _currentPage.SelectOptionAsync(input.Selector, input.Value)
                : await _currentPage.SelectOptionAsync(input.Selector,
                    new SelectOptionValue { Label = input.Label });

            return new SelectResult
            {
                Selected = selected.ToArray(),
                Selector = input.Selector
            };
        }
        catch (Exception ex)
        {
            return Error.External($"Select failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Go back in browser history.
    /// </summary>
    [PluginAction("go_back", "Go back in history", RiskLevel.Low)]
    public async Task<Result<NavigateResult>> GoBackAsync(CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        try
        {
            var response = await _currentPage.GoBackAsync();
            var title = await _currentPage.TitleAsync();

            return new NavigateResult
            {
                Url = _currentPage.Url,
                Title = title,
                StatusCode = response?.Status ?? 0
            };
        }
        catch (Exception ex)
        {
            return Error.External($"Go back failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Go forward in browser history.
    /// </summary>
    [PluginAction("go_forward", "Go forward in history", RiskLevel.Low)]
    public async Task<Result<NavigateResult>> GoForwardAsync(CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        try
        {
            var response = await _currentPage.GoForwardAsync();
            var title = await _currentPage.TitleAsync();

            return new NavigateResult
            {
                Url = _currentPage.Url,
                Title = title,
                StatusCode = response?.Status ?? 0
            };
        }
        catch (Exception ex)
        {
            return Error.External($"Go forward failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Reload the page.
    /// </summary>
    [PluginAction("reload", "Reload the page", RiskLevel.Low)]
    public async Task<Result<NavigateResult>> ReloadAsync(CancellationToken ct = default)
    {
        if (_currentPage is null)
            return Error.Internal("Browser not initialized");

        try
        {
            var response = await _currentPage.ReloadAsync();
            var title = await _currentPage.TitleAsync();

            return new NavigateResult
            {
                Url = _currentPage.Url,
                Title = title,
                StatusCode = response?.Status ?? 0
            };
        }
        catch (Exception ex)
        {
            return Error.External($"Reload failed: {ex.Message}");
        }
    }

    public override async Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        await DisposeAsync();
        return Result.Success();
    }

    public async ValueTask DisposeAsync()
    {
        if (_currentPage is not null)
        {
            await _currentPage.CloseAsync();
            _currentPage = null;
        }

        if (_context is not null)
        {
            await _context.CloseAsync();
            _context = null;
        }

        if (_browser is not null)
        {
            await _browser.CloseAsync();
            _browser = null;
        }

        _playwright?.Dispose();
        _playwright = null;

        _logger.LogInformation("Browser plugin disposed");
    }
}

#region Input/Output Models

public sealed record NavigateInput
{
    public required string Url { get; init; }
    public string WaitUntil { get; init; } = "load";
    public float Timeout { get; init; } = 30000;
}

public sealed record NavigateResult
{
    public required string Url { get; init; }
    public required string Title { get; init; }
    public int StatusCode { get; init; }
}

public sealed record ClickInput
{
    public required string Selector { get; init; }
    public string Button { get; init; } = "left";
    public int ClickCount { get; init; } = 1;
    public float Timeout { get; init; } = 30000;
}

public sealed record ClickResult
{
    public bool Success { get; init; }
    public required string Selector { get; init; }
}

public sealed record TypeInput
{
    public required string Selector { get; init; }
    public string? Text { get; init; }
    public bool Clear { get; init; }
    public float Delay { get; init; } = 50;
    public float Timeout { get; init; } = 30000;
}

public sealed record TypeResult
{
    public bool Success { get; init; }
    public required string Selector { get; init; }
}

public sealed record FillInput
{
    public required string Selector { get; init; }
    public string? Value { get; init; }
    public float Timeout { get; init; } = 30000;
}

public sealed record FillResult
{
    public bool Success { get; init; }
    public required string Selector { get; init; }
}

public sealed record GetTextInput
{
    public required string Selector { get; init; }
    public float Timeout { get; init; } = 30000;
}

public sealed record GetTextResult
{
    public required string Text { get; init; }
    public required string Selector { get; init; }
}

public sealed record GetHtmlInput
{
    public string? Selector { get; init; }
    public bool Outer { get; init; } = true;
}

public sealed record GetHtmlResult
{
    public required string Html { get; init; }
    public string? Selector { get; init; }
}

public sealed record ScreenshotInput
{
    public string? Path { get; init; }
    public bool FullPage { get; init; }
    public string Format { get; init; } = "png";
    public bool ReturnBase64 { get; init; }
}

public sealed record ScreenshotResult
{
    public string? Path { get; init; }
    public string? Base64 { get; init; }
    public int Size { get; init; }
}

public sealed record WaitInput
{
    public required string Selector { get; init; }
    public string State { get; init; } = "visible";
    public float Timeout { get; init; } = 30000;
}

public sealed record WaitResult
{
    public bool Found { get; init; }
    public required string Selector { get; init; }
}

public sealed record ScriptInput
{
    public required string Script { get; init; }
}

public sealed record ScriptResult
{
    public string? Result { get; init; }
    public bool Success { get; init; }
}

public sealed record QueryAllInput
{
    public required string Selector { get; init; }
    public int Limit { get; init; } = 100;
}

public sealed record QueryAllResult
{
    public int Count { get; init; }
    public required ElementInfo[] Elements { get; init; }
}

public sealed record ElementInfo
{
    public required string Text { get; init; }
    public required string TagName { get; init; }
}

public sealed record SelectInput
{
    public required string Selector { get; init; }
    public string? Value { get; init; }
    public string? Label { get; init; }
}

public sealed record SelectResult
{
    public required string[] Selected { get; init; }
    public required string Selector { get; init; }
}

#endregion
