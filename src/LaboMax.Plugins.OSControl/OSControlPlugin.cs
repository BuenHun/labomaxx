using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace LaboMax.Plugins.OSControl;

/// <summary>
/// Windows OS 제어 플러그인.
/// 키보드, 마우스, 윈도우 관리 등 OS 레벨 자동화를 제공합니다.
/// </summary>
[SupportedOSPlatform("windows")]
[Plugin(
    Id = "labomax.oscontrol",
    Name = "OS Control",
    Description = "Windows OS 자동화 (키보드, 마우스, 윈도우 관리)",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class OSControlPlugin : PluginBase
{
    private readonly ILogger<OSControlPlugin> _logger;

    public OSControlPlugin(ILogger<OSControlPlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public override Task<Result<Unit>> InitializeAsync(
        IPluginContext context,
        CancellationToken ct)
    {
        _logger.LogInformation("OS Control plugin initialized");
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region Keyboard Actions

    /// <summary>
    /// 키를 입력합니다.
    /// </summary>
    [Action(
        Name = "SendKeys",
        Description = "키보드 입력을 시뮬레이션합니다",
        Risk = RiskLevel.Medium)]
    public Task<Result<Unit>> SendKeysAsync(
        [ActionParam(Description = "입력할 텍스트", Required = true)] string text,
        [ActionParam(Description = "입력 간 지연 (ms)")] int delayMs = 50,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrEmpty(text))
            {
                return Task.FromResult<Result<Unit>>(Error.Validation("Text is required"));
            }

            foreach (char c in text)
            {
                ct.ThrowIfCancellationRequested();

                short vk = NativeMethods.VkKeyScan(c);
                byte keyCode = (byte)(vk & 0xFF);
                bool shift = (vk & 0x100) != 0;

                if (shift)
                {
                    NativeMethods.keybd_event(NativeMethods.VK_SHIFT, 0, 0, UIntPtr.Zero);
                }

                NativeMethods.keybd_event(keyCode, 0, 0, UIntPtr.Zero);
                NativeMethods.keybd_event(keyCode, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);

                if (shift)
                {
                    NativeMethods.keybd_event(NativeMethods.VK_SHIFT, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
                }

                if (delayMs > 0)
                {
                    Thread.Sleep(delayMs);
                }
            }

            _logger.LogDebug("Sent keys: {TextLength} characters", text.Length);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send keys");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed to send keys: {ex.Message}"));
        }
    }

    /// <summary>
    /// 단축키를 입력합니다.
    /// </summary>
    [Action(
        Name = "SendHotkey",
        Description = "단축키 조합을 입력합니다 (예: Ctrl+C, Alt+Tab)",
        Risk = RiskLevel.Medium)]
    public Task<Result<Unit>> SendHotkeyAsync(
        [ActionParam(Description = "단축키 조합 (예: Ctrl+C, Alt+F4)", Required = true)] string hotkey,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrEmpty(hotkey))
            {
                return Task.FromResult<Result<Unit>>(Error.Validation("Hotkey is required"));
            }

            var keys = hotkey.Split('+').Select(k => k.Trim().ToUpperInvariant()).ToArray();
            var keyCodes = new List<byte>();

            foreach (var key in keys)
            {
                byte vk = key switch
                {
                    "CTRL" or "CONTROL" => NativeMethods.VK_CONTROL,
                    "ALT" => NativeMethods.VK_MENU,
                    "SHIFT" => NativeMethods.VK_SHIFT,
                    "WIN" or "WINDOWS" => NativeMethods.VK_LWIN,
                    "TAB" => NativeMethods.VK_TAB,
                    "ENTER" or "RETURN" => NativeMethods.VK_RETURN,
                    "ESC" or "ESCAPE" => NativeMethods.VK_ESCAPE,
                    "SPACE" => NativeMethods.VK_SPACE,
                    "BACKSPACE" => NativeMethods.VK_BACK,
                    "DELETE" or "DEL" => NativeMethods.VK_DELETE,
                    "HOME" => NativeMethods.VK_HOME,
                    "END" => NativeMethods.VK_END,
                    "PAGEUP" or "PGUP" => NativeMethods.VK_PRIOR,
                    "PAGEDOWN" or "PGDN" => NativeMethods.VK_NEXT,
                    "UP" => NativeMethods.VK_UP,
                    "DOWN" => NativeMethods.VK_DOWN,
                    "LEFT" => NativeMethods.VK_LEFT,
                    "RIGHT" => NativeMethods.VK_RIGHT,
                    "F1" => NativeMethods.VK_F1,
                    "F2" => NativeMethods.VK_F2,
                    "F3" => NativeMethods.VK_F3,
                    "F4" => NativeMethods.VK_F4,
                    "F5" => NativeMethods.VK_F5,
                    "F6" => NativeMethods.VK_F6,
                    "F7" => NativeMethods.VK_F7,
                    "F8" => NativeMethods.VK_F8,
                    "F9" => NativeMethods.VK_F9,
                    "F10" => NativeMethods.VK_F10,
                    "F11" => NativeMethods.VK_F11,
                    "F12" => NativeMethods.VK_F12,
                    _ when key.Length == 1 => (byte)char.ToUpper(key[0], CultureInfo.InvariantCulture),
                    _ => throw new ArgumentException($"Unknown key: {key}")
                };
                keyCodes.Add(vk);
            }

            // Press all keys
            foreach (var vk in keyCodes)
            {
                NativeMethods.keybd_event(vk, 0, 0, UIntPtr.Zero);
            }

            // Release all keys in reverse order
            for (int i = keyCodes.Count - 1; i >= 0; i--)
            {
                NativeMethods.keybd_event(keyCodes[i], 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
            }

            _logger.LogDebug("Sent hotkey: {Hotkey}", hotkey);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send hotkey: {Hotkey}", hotkey);
            return Task.FromResult<Result<Unit>>(Error.External($"Failed to send hotkey: {ex.Message}"));
        }
    }

    #endregion

    #region Mouse Actions

    /// <summary>
    /// 마우스를 이동합니다.
    /// </summary>
    [Action(
        Name = "MoveMouse",
        Description = "마우스 커서를 지정된 위치로 이동합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> MoveMouseAsync(
        [ActionParam(Description = "X 좌표", Required = true)] int x,
        [ActionParam(Description = "Y 좌표", Required = true)] int y,
        CancellationToken ct = default)
    {
        try
        {
            NativeMethods.SetCursorPos(x, y);
            _logger.LogDebug("Moved mouse to: ({X}, {Y})", x, y);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to move mouse");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed to move mouse: {ex.Message}"));
        }
    }

    /// <summary>
    /// 마우스 클릭을 수행합니다.
    /// </summary>
    [Action(
        Name = "MouseClick",
        Description = "마우스 클릭을 수행합니다",
        Risk = RiskLevel.Medium)]
    public Task<Result<Unit>> MouseClickAsync(
        [ActionParam(Description = "X 좌표 (선택, 현재 위치 사용)")] int? x = null,
        [ActionParam(Description = "Y 좌표 (선택, 현재 위치 사용)")] int? y = null,
        [ActionParam(Description = "클릭 버튼 (left, right, middle)")] string button = "left",
        [ActionParam(Description = "더블클릭 여부")] bool doubleClick = false,
        CancellationToken ct = default)
    {
        try
        {
            if (x.HasValue && y.HasValue)
            {
                NativeMethods.SetCursorPos(x.Value, y.Value);
                Thread.Sleep(50);
            }

            uint downFlag, upFlag;
            switch (button.ToLowerInvariant())
            {
                case "right":
                    downFlag = NativeMethods.MOUSEEVENTF_RIGHTDOWN;
                    upFlag = NativeMethods.MOUSEEVENTF_RIGHTUP;
                    break;
                case "middle":
                    downFlag = NativeMethods.MOUSEEVENTF_MIDDLEDOWN;
                    upFlag = NativeMethods.MOUSEEVENTF_MIDDLEUP;
                    break;
                default:
                    downFlag = NativeMethods.MOUSEEVENTF_LEFTDOWN;
                    upFlag = NativeMethods.MOUSEEVENTF_LEFTUP;
                    break;
            }

            void DoClick()
            {
                NativeMethods.mouse_event(downFlag, 0, 0, 0, UIntPtr.Zero);
                NativeMethods.mouse_event(upFlag, 0, 0, 0, UIntPtr.Zero);
            }

            DoClick();
            if (doubleClick)
            {
                Thread.Sleep(100);
                DoClick();
            }

            _logger.LogDebug("Mouse {Button} click at ({X}, {Y})", button, x ?? -1, y ?? -1);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to perform mouse click");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed to click: {ex.Message}"));
        }
    }

    /// <summary>
    /// 마우스 현재 위치를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetMousePosition",
        Description = "현재 마우스 커서 위치를 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<MousePosition>> GetMousePositionAsync(CancellationToken ct = default)
    {
        try
        {
            NativeMethods.GetCursorPos(out var point);
            return Task.FromResult(Result<MousePosition>.Success(new MousePosition(point.X, point.Y)));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get mouse position");
            return Task.FromResult<Result<MousePosition>>(Error.External($"Failed to get position: {ex.Message}"));
        }
    }

    #endregion

    #region Window Actions

    /// <summary>
    /// 활성 윈도우 정보를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetActiveWindow",
        Description = "현재 활성화된 윈도우 정보를 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<WindowInfo>> GetActiveWindowAsync(CancellationToken ct = default)
    {
        try
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return Task.FromResult<Result<WindowInfo>>(Error.NotFound("No active window"));
            }

            var title = GetWindowTitle(hwnd);
            NativeMethods.GetWindowRect(hwnd, out var rect);
            NativeMethods.GetWindowThreadProcessId(hwnd, out uint processId);

            var info = new WindowInfo(
                Handle: hwnd.ToInt64(),
                Title: title,
                X: rect.Left,
                Y: rect.Top,
                Width: rect.Right - rect.Left,
                Height: rect.Bottom - rect.Top,
                ProcessId: (int)processId
            );

            return Task.FromResult(Result<WindowInfo>.Success(info));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get active window");
            return Task.FromResult<Result<WindowInfo>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 모든 윈도우 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetAllWindows",
        Description = "모든 윈도우 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<WindowInfo[]>> GetAllWindowsAsync(
        [ActionParam(Description = "보이는 윈도우만")] bool visibleOnly = true,
        CancellationToken ct = default)
    {
        try
        {
            var windows = new List<WindowInfo>();

            NativeMethods.EnumWindows((hwnd, lParam) =>
            {
                if (visibleOnly && !NativeMethods.IsWindowVisible(hwnd))
                    return true;

                var title = GetWindowTitle(hwnd);
                if (string.IsNullOrWhiteSpace(title))
                    return true;

                NativeMethods.GetWindowRect(hwnd, out var rect);
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint processId);

                windows.Add(new WindowInfo(
                    Handle: hwnd.ToInt64(),
                    Title: title,
                    X: rect.Left,
                    Y: rect.Top,
                    Width: rect.Right - rect.Left,
                    Height: rect.Bottom - rect.Top,
                    ProcessId: (int)processId
                ));

                return true;
            }, IntPtr.Zero);

            return Task.FromResult(Result<WindowInfo[]>.Success(windows.ToArray()));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get windows");
            return Task.FromResult<Result<WindowInfo[]>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 윈도우를 활성화합니다.
    /// </summary>
    [Action(
        Name = "FocusWindow",
        Description = "지정된 윈도우를 활성화합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> FocusWindowAsync(
        [ActionParam(Description = "윈도우 핸들 또는 제목", Required = true)] string windowIdentifier,
        CancellationToken ct = default)
    {
        try
        {
            IntPtr hwnd;

            if (long.TryParse(windowIdentifier, out long handle))
            {
                hwnd = new IntPtr(handle);
            }
            else
            {
                hwnd = NativeMethods.FindWindow(null, windowIdentifier);
            }

            if (hwnd == IntPtr.Zero)
            {
                return Task.FromResult<Result<Unit>>(Error.NotFound($"Window not found: {windowIdentifier}"));
            }

            NativeMethods.SetForegroundWindow(hwnd);
            _logger.LogDebug("Focused window: {Window}", windowIdentifier);

            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to focus window");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 윈도우를 최소화합니다.
    /// </summary>
    [Action(
        Name = "MinimizeWindow",
        Description = "윈도우를 최소화합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> MinimizeWindowAsync(
        [ActionParam(Description = "윈도우 핸들 (선택, 활성 윈도우 사용)")] long? windowHandle = null,
        CancellationToken ct = default)
    {
        try
        {
            var hwnd = windowHandle.HasValue
                ? new IntPtr(windowHandle.Value)
                : NativeMethods.GetForegroundWindow();

            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_MINIMIZE);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to minimize window");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 윈도우를 최대화합니다.
    /// </summary>
    [Action(
        Name = "MaximizeWindow",
        Description = "윈도우를 최대화합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> MaximizeWindowAsync(
        [ActionParam(Description = "윈도우 핸들 (선택, 활성 윈도우 사용)")] long? windowHandle = null,
        CancellationToken ct = default)
    {
        try
        {
            var hwnd = windowHandle.HasValue
                ? new IntPtr(windowHandle.Value)
                : NativeMethods.GetForegroundWindow();

            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_MAXIMIZE);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to maximize window");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 윈도우를 닫습니다.
    /// </summary>
    [Action(
        Name = "CloseWindow",
        Description = "윈도우를 닫습니다",
        Risk = RiskLevel.High)]
    public Task<Result<Unit>> CloseWindowAsync(
        [ActionParam(Description = "윈도우 핸들", Required = true)] long windowHandle,
        CancellationToken ct = default)
    {
        try
        {
            var hwnd = new IntPtr(windowHandle);
            NativeMethods.SendMessage(hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            _logger.LogInformation("Closed window: {Handle}", windowHandle);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to close window");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 윈도우를 이동/크기 조정합니다.
    /// </summary>
    [Action(
        Name = "MoveWindow",
        Description = "윈도우를 이동하거나 크기를 조정합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> MoveWindowAsync(
        [ActionParam(Description = "윈도우 핸들", Required = true)] long windowHandle,
        [ActionParam(Description = "X 좌표")] int? x = null,
        [ActionParam(Description = "Y 좌표")] int? y = null,
        [ActionParam(Description = "너비")] int? width = null,
        [ActionParam(Description = "높이")] int? height = null,
        CancellationToken ct = default)
    {
        try
        {
            var hwnd = new IntPtr(windowHandle);
            NativeMethods.GetWindowRect(hwnd, out var rect);

            var newX = x ?? rect.Left;
            var newY = y ?? rect.Top;
            var newWidth = width ?? (rect.Right - rect.Left);
            var newHeight = height ?? (rect.Bottom - rect.Top);

            NativeMethods.MoveWindow(hwnd, newX, newY, newWidth, newHeight, true);
            _logger.LogDebug("Moved window {Handle} to ({X}, {Y}, {W}x{H})",
                windowHandle, newX, newY, newWidth, newHeight);

            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to move window");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    #endregion

    #region Process Actions

    /// <summary>
    /// 프로세스를 실행합니다.
    /// </summary>
    [Action(
        Name = "StartProcess",
        Description = "프로세스를 실행합니다",
        Risk = RiskLevel.High)]
    public Task<Result<ProcessInfo>> StartProcessAsync(
        [ActionParam(Description = "실행 파일 경로", Required = true)] string fileName,
        [ActionParam(Description = "인수")] string? arguments = null,
        [ActionParam(Description = "작업 디렉토리")] string? workingDirectory = null,
        [ActionParam(Description = "숨김 모드")] bool hidden = false,
        CancellationToken ct = default)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments ?? "",
                WorkingDirectory = workingDirectory ?? "",
                UseShellExecute = true,
                WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
            };

            var process = Process.Start(startInfo);
            if (process == null)
            {
                return Task.FromResult<Result<ProcessInfo>>(Error.External("Failed to start process"));
            }

            _logger.LogInformation("Started process: {FileName} (PID: {Pid})", fileName, process.Id);

            return Task.FromResult(Result<ProcessInfo>.Success(new ProcessInfo(
                ProcessId: process.Id,
                ProcessName: process.ProcessName,
                FileName: fileName
            )));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start process: {FileName}", fileName);
            return Task.FromResult<Result<ProcessInfo>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 실행 중인 프로세스 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetProcesses",
        Description = "실행 중인 프로세스 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<ProcessInfo[]>> GetProcessesAsync(
        [ActionParam(Description = "프로세스 이름 필터")] string? nameFilter = null,
        CancellationToken ct = default)
    {
        try
        {
            var processes = Process.GetProcesses()
                .Where(p => string.IsNullOrEmpty(nameFilter) ||
                           p.ProcessName.Contains(nameFilter, StringComparison.OrdinalIgnoreCase))
                .Select(p => new ProcessInfo(
                    ProcessId: p.Id,
                    ProcessName: p.ProcessName,
                    FileName: TryGetFileName(p)
                ))
                .ToArray();

            return Task.FromResult(Result<ProcessInfo[]>.Success(processes));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get processes");
            return Task.FromResult<Result<ProcessInfo[]>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 프로세스를 종료합니다.
    /// </summary>
    [Action(
        Name = "KillProcess",
        Description = "프로세스를 종료합니다",
        Risk = RiskLevel.Critical)]
    public Task<Result<Unit>> KillProcessAsync(
        [ActionParam(Description = "프로세스 ID", Required = true)] int processId,
        CancellationToken ct = default)
    {
        try
        {
            var process = Process.GetProcessById(processId);
            var name = process.ProcessName;
            process.Kill();
            _logger.LogWarning("Killed process: {Name} (PID: {Pid})", name, processId);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to kill process: {Pid}", processId);
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    #endregion

    #region Clipboard Actions

    /// <summary>
    /// 클립보드 텍스트를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetClipboard",
        Description = "클립보드의 텍스트를 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<string>> GetClipboardAsync(CancellationToken ct = default)
    {
        try
        {
            string? text = null;

            var thread = new Thread(() =>
            {
                if (NativeMethods.OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        var handle = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                        if (handle != IntPtr.Zero)
                        {
                            var ptr = NativeMethods.GlobalLock(handle);
                            if (ptr != IntPtr.Zero)
                            {
                                try
                                {
                                    text = Marshal.PtrToStringUni(ptr);
                                }
                                finally
                                {
                                    NativeMethods.GlobalUnlock(handle);
                                }
                            }
                        }
                    }
                    finally
                    {
                        NativeMethods.CloseClipboard();
                    }
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            return Task.FromResult(Result<string>.Success(text ?? ""));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get clipboard");
            return Task.FromResult<Result<string>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// 클립보드에 텍스트를 설정합니다.
    /// </summary>
    [Action(
        Name = "SetClipboard",
        Description = "클립보드에 텍스트를 설정합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> SetClipboardAsync(
        [ActionParam(Description = "설정할 텍스트", Required = true)] string text,
        CancellationToken ct = default)
    {
        try
        {
            var thread = new Thread(() =>
            {
                if (NativeMethods.OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        NativeMethods.EmptyClipboard();

                        var bytes = Encoding.Unicode.GetBytes(text + "\0");
                        var hGlobal = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (UIntPtr)bytes.Length);
                        var ptr = NativeMethods.GlobalLock(hGlobal);

                        Marshal.Copy(bytes, 0, ptr, bytes.Length);
                        NativeMethods.GlobalUnlock(hGlobal);
                        NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, hGlobal);
                    }
                    finally
                    {
                        NativeMethods.CloseClipboard();
                    }
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            _logger.LogDebug("Set clipboard: {Length} characters", text.Length);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set clipboard");
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    #endregion

    #region Helper Methods

    private static string GetWindowTitle(IntPtr hwnd)
    {
        int length = NativeMethods.GetWindowTextLength(hwnd);
        if (length == 0) return string.Empty;

        var buffer = new char[length + 1];
        int result = NativeMethods.GetWindowText(hwnd, buffer, buffer.Length);
        return result > 0 ? new string(buffer, 0, result) : string.Empty;
    }

    private static string? TryGetFileName(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    #endregion

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("OS Control plugin shutting down");
        return Task.FromResult(Result.Success());
    }
}

#region Models

public record MousePosition(int X, int Y);

public record WindowInfo(
    long Handle,
    string Title,
    int X,
    int Y,
    int Width,
    int Height,
    int ProcessId
);

public record ProcessInfo(
    int ProcessId,
    string ProcessName,
    string? FileName
);

#endregion

#region Native Methods

[SupportedOSPlatform("windows")]
internal static partial class NativeMethods
{
    // Keyboard
    public const byte VK_SHIFT = 0x10;
    public const byte VK_CONTROL = 0x11;
    public const byte VK_MENU = 0x12; // Alt
    public const byte VK_LWIN = 0x5B;
    public const byte VK_TAB = 0x09;
    public const byte VK_RETURN = 0x0D;
    public const byte VK_ESCAPE = 0x1B;
    public const byte VK_SPACE = 0x20;
    public const byte VK_BACK = 0x08;
    public const byte VK_DELETE = 0x2E;
    public const byte VK_HOME = 0x24;
    public const byte VK_END = 0x23;
    public const byte VK_PRIOR = 0x21; // Page Up
    public const byte VK_NEXT = 0x22; // Page Down
    public const byte VK_UP = 0x26;
    public const byte VK_DOWN = 0x28;
    public const byte VK_LEFT = 0x25;
    public const byte VK_RIGHT = 0x27;
    public const byte VK_F1 = 0x70;
    public const byte VK_F2 = 0x71;
    public const byte VK_F3 = 0x72;
    public const byte VK_F4 = 0x73;
    public const byte VK_F5 = 0x74;
    public const byte VK_F6 = 0x75;
    public const byte VK_F7 = 0x76;
    public const byte VK_F8 = 0x77;
    public const byte VK_F9 = 0x78;
    public const byte VK_F10 = 0x79;
    public const byte VK_F11 = 0x7A;
    public const byte VK_F12 = 0x7B;

    public const uint KEYEVENTF_KEYUP = 0x0002;

    // Mouse
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;

    // Window
    public const int SW_MINIMIZE = 6;
    public const int SW_MAXIMIZE = 3;
    public const int SW_RESTORE = 9;
    public const uint WM_CLOSE = 0x0010;

    // Clipboard
    public const uint CF_UNICODETEXT = 13;
    public const uint GMEM_MOVEABLE = 0x0002;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern short VkKeyScan(char ch);

    [LibraryImport("user32.dll")]
    public static partial void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [LibraryImport("user32.dll")]
    public static partial void mouse_event(uint dwFlags, int dx, int dy, int dwData, UIntPtr dwExtraInfo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [LibraryImport("user32.dll")]
    public static partial int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, char[] lpString, int nMaxCount);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, [MarshalAs(UnmanagedType.Bool)] bool repaint);

    [LibraryImport("user32.dll")]
    public static partial IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    // Clipboard
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenClipboard(IntPtr hWndNewOwner);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EmptyClipboard();

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetClipboardData(uint uFormat);

    [LibraryImport("user32.dll")]
    public static partial IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [LibraryImport("kernel32.dll")]
    public static partial IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [LibraryImport("kernel32.dll")]
    public static partial IntPtr GlobalLock(IntPtr hMem);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalUnlock(IntPtr hMem);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}

#endregion
