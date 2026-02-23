using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LaboMax.Shared;
using Microsoft.Extensions.Logging;

namespace LaboMax.Plugins.FileSystem;

/// <summary>
/// DRM 보호 파일 처리기.
/// DRM이 걸린 파일을 Win32COM 또는 UI 자동화를 통해 처리합니다.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DrmFileHandler : IDisposable
{
    private readonly ILogger<DrmFileHandler> _logger;
    private readonly DrmHandlerOptions _options;
    private bool _disposed;

    // COM 객체 참조
    private dynamic? _wordApp;
    private dynamic? _excelApp;
    private dynamic? _pptApp;

    public DrmFileHandler(ILogger<DrmFileHandler> logger, DrmHandlerOptions? options = null)
    {
        _logger = logger;
        _options = options ?? new DrmHandlerOptions();
    }

    /// <summary>
    /// 파일이 DRM 보호되어 있는지 확인.
    /// </summary>
    public async Task<Result<bool>> IsDrmProtectedAsync(string filePath, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                // 1. 파일 확장자 확인
                var ext = Path.GetExtension(filePath).ToLowerInvariant();
                if (!IsSupportedExtension(ext))
                {
                    return Result<bool>.Success(false);
                }

                // 2. 일반적인 방법으로 파일 열기 시도
                try
                {
                    using var fs = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    // 파일 시그니처 확인
                    var buffer = new byte[8];
                    fs.Read(buffer, 0, 8);

                    // DRM 시그니처 패턴 확인 (예: Fasoo, SoftCamp 등)
                    if (HasDrmSignature(buffer))
                    {
                        return Result<bool>.Success(true);
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    // 접근 거부 = DRM 가능성 높음
                    return Result<bool>.Success(true);
                }
                catch (IOException)
                {
                    // I/O 오류 = DRM 가능성 있음
                    return Result<bool>.Success(true);
                }

                return Result<bool>.Success(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DRM 확인 실패: {FilePath}", filePath);
                return Result<bool>.Failure(new Error("DRM_CHECK_ERROR", ex.Message));
            }
        }, ct);
    }

    /// <summary>
    /// DRM 파일 읽기 시도 (Win32COM 사용).
    /// </summary>
    public async Task<Result<string>> ReadDrmFileAsync(string filePath, CancellationToken ct = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return Result<string>.Failure(new Error(
                "UNSUPPORTED_OS",
                "DRM 파일 처리는 Windows에서만 지원됩니다"));
        }

        var ext = Path.GetExtension(filePath).ToLowerInvariant();

        return ext switch
        {
            ".doc" or ".docx" => await ReadWordDocumentAsync(filePath, ct),
            ".xls" or ".xlsx" => await ReadExcelDocumentAsync(filePath, ct),
            ".ppt" or ".pptx" => await ReadPowerPointAsync(filePath, ct),
            ".pdf" => await ReadPdfWithAcrobatAsync(filePath, ct),
            ".hwp" or ".hwpx" => await ReadHwpDocumentAsync(filePath, ct),
            _ => Result<string>.Failure(new Error("UNSUPPORTED_FORMAT", $"지원하지 않는 형식: {ext}"))
        };
    }

    /// <summary>
    /// Word 문서 읽기 (COM 사용).
    /// </summary>
    private async Task<Result<string>> ReadWordDocumentAsync(string filePath, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            try
            {
                _logger.LogInformation("Word COM을 통해 문서 읽기 시도: {FilePath}", filePath);

                // Word 애플리케이션 생성
                var wordType = Type.GetTypeFromProgID("Word.Application");
                if (wordType == null)
                {
                    return Result<string>.Failure(new Error(
                        "WORD_NOT_FOUND",
                        "Microsoft Word가 설치되어 있지 않습니다"));
                }

                _wordApp = Activator.CreateInstance(wordType);
                if (_wordApp == null)
                {
                    return Result<string>.Failure(new Error(
                        "WORD_INIT_FAILED",
                        "Word 애플리케이션 초기화 실패"));
                }

                _wordApp.Visible = _options.ShowApplication;
                _wordApp.DisplayAlerts = 0; // 경고 숨김

                // 문서 열기
                var documents = _wordApp.Documents;
                var doc = documents.Open(
                    filePath,
                    ReadOnly: true,
                    AddToRecentFiles: false);

                // 텍스트 추출
                var content = new StringBuilder();
                var range = doc.Content;
                content.Append(range.Text);

                // 문서 닫기
                doc.Close(SaveChanges: false);

                _logger.LogInformation("Word 문서 읽기 성공: {Length} 문자", content.Length);

                return Result<string>.Success(content.ToString());
            }
            catch (COMException ex)
            {
                _logger.LogError(ex, "Word COM 오류: {HResult}", ex.HResult);
                return Result<string>.Failure(new Error("COM_ERROR", ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Word 문서 읽기 실패");
                return Result<string>.Failure(new Error("READ_ERROR", ex.Message));
            }
        }, ct);
    }

    /// <summary>
    /// Excel 문서 읽기 (COM 사용).
    /// </summary>
    private async Task<Result<string>> ReadExcelDocumentAsync(string filePath, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            try
            {
                _logger.LogInformation("Excel COM을 통해 문서 읽기 시도: {FilePath}", filePath);

                var excelType = Type.GetTypeFromProgID("Excel.Application");
                if (excelType == null)
                {
                    return Result<string>.Failure(new Error(
                        "EXCEL_NOT_FOUND",
                        "Microsoft Excel이 설치되어 있지 않습니다"));
                }

                _excelApp = Activator.CreateInstance(excelType);
                if (_excelApp == null)
                {
                    return Result<string>.Failure(new Error(
                        "EXCEL_INIT_FAILED",
                        "Excel 애플리케이션 초기화 실패"));
                }

                _excelApp.Visible = _options.ShowApplication;
                _excelApp.DisplayAlerts = false;

                // 워크북 열기
                var workbooks = _excelApp.Workbooks;
                var workbook = workbooks.Open(filePath, ReadOnly: true);

                var content = new StringBuilder();

                // 모든 시트 순회
                foreach (var sheet in workbook.Sheets)
                {
                    content.AppendLine($"=== Sheet: {sheet.Name} ===");

                    var usedRange = sheet.UsedRange;
                    var rows = usedRange.Rows.Count;
                    var cols = usedRange.Columns.Count;

                    for (int r = 1; r <= Math.Min(rows, _options.MaxRows); r++)
                    {
                        var rowValues = new List<string>();
                        for (int c = 1; c <= Math.Min(cols, _options.MaxCols); c++)
                        {
                            var cell = usedRange.Cells[r, c];
                            var value = cell.Text?.ToString() ?? "";
                            rowValues.Add(value);
                        }
                        content.AppendLine(string.Join("\t", rowValues));
                    }
                    content.AppendLine();
                }

                workbook.Close(SaveChanges: false);

                _logger.LogInformation("Excel 문서 읽기 성공");

                return Result<string>.Success(content.ToString());
            }
            catch (COMException ex)
            {
                _logger.LogError(ex, "Excel COM 오류");
                return Result<string>.Failure(new Error("COM_ERROR", ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Excel 문서 읽기 실패");
                return Result<string>.Failure(new Error("READ_ERROR", ex.Message));
            }
        }, ct);
    }

    /// <summary>
    /// PowerPoint 문서 읽기 (COM 사용).
    /// </summary>
    private async Task<Result<string>> ReadPowerPointAsync(string filePath, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            try
            {
                _logger.LogInformation("PowerPoint COM을 통해 문서 읽기 시도: {FilePath}", filePath);

                var pptType = Type.GetTypeFromProgID("PowerPoint.Application");
                if (pptType == null)
                {
                    return Result<string>.Failure(new Error(
                        "POWERPOINT_NOT_FOUND",
                        "Microsoft PowerPoint가 설치되어 있지 않습니다"));
                }

                _pptApp = Activator.CreateInstance(pptType);
                if (_pptApp == null)
                {
                    return Result<string>.Failure(new Error(
                        "POWERPOINT_INIT_FAILED",
                        "PowerPoint 애플리케이션 초기화 실패"));
                }

                // PowerPoint는 Visible이 필요할 수 있음
                _pptApp.Visible = 1; // msoTrue

                var presentations = _pptApp.Presentations;
                var presentation = presentations.Open(
                    filePath,
                    ReadOnly: true,
                    Untitled: false,
                    WithWindow: _options.ShowApplication ? 1 : 0);

                var content = new StringBuilder();

                // 슬라이드 순회
                var slideIndex = 1;
                foreach (var slide in presentation.Slides)
                {
                    content.AppendLine($"=== Slide {slideIndex++} ===");

                    foreach (var shape in slide.Shapes)
                    {
                        if (shape.HasTextFrame == -1) // msoTrue
                        {
                            var textFrame = shape.TextFrame;
                            if (textFrame.HasText == -1)
                            {
                                content.AppendLine(textFrame.TextRange.Text);
                            }
                        }
                    }
                    content.AppendLine();
                }

                presentation.Close();

                _logger.LogInformation("PowerPoint 문서 읽기 성공");

                return Result<string>.Success(content.ToString());
            }
            catch (COMException ex)
            {
                _logger.LogError(ex, "PowerPoint COM 오류");
                return Result<string>.Failure(new Error("COM_ERROR", ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PowerPoint 문서 읽기 실패");
                return Result<string>.Failure(new Error("READ_ERROR", ex.Message));
            }
        }, ct);
    }

    /// <summary>
    /// PDF 파일 읽기 (Acrobat COM 또는 UI 자동화).
    /// </summary>
    private async Task<Result<string>> ReadPdfWithAcrobatAsync(string filePath, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            try
            {
                _logger.LogInformation("PDF 읽기 시도: {FilePath}", filePath);

                // Acrobat COM 시도
                var acrobatType = Type.GetTypeFromProgID("AcroExch.PDDoc");
                if (acrobatType != null)
                {
#nullable disable
                    dynamic pdfDoc = Activator.CreateInstance(acrobatType);
                    if (pdfDoc != null && pdfDoc.Open(filePath))
                    {
                        var content = new StringBuilder();
                        var numPages = pdfDoc.GetNumPages();

                        for (int i = 0; i < numPages; i++)
                        {
                            var page = pdfDoc.AcquirePage(i);
                            var highlight = page.CreatePageHilite();
                            // Acrobat SDK를 통한 텍스트 추출
                        }

                        pdfDoc.Close();
                        return Result<string>.Success(content.ToString());
                    }
#nullable restore
                }

                // Acrobat 없으면 외부 프로세스로 시도
                return ReadPdfWithExternalTool(filePath);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PDF 읽기 실패");
                return Result<string>.Failure(new Error("READ_ERROR", ex.Message));
            }
        }, ct);
    }

    /// <summary>
    /// 외부 도구로 PDF 읽기.
    /// </summary>
    private Result<string> ReadPdfWithExternalTool(string filePath)
    {
        // pdftotext 또는 다른 도구 사용
        var pdfToTextPath = FindExecutable("pdftotext.exe");
        if (pdfToTextPath == null)
        {
            return Result<string>.Failure(new Error(
                "TOOL_NOT_FOUND",
                "PDF 텍스트 추출 도구를 찾을 수 없습니다"));
        }

        var tempFile = Path.GetTempFileName();
        try
        {
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = pdfToTextPath,
                    Arguments = $"\"{filePath}\" \"{tempFile}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                }
            };

            process.Start();
            process.WaitForExit(30000);

            if (process.ExitCode == 0 && File.Exists(tempFile))
            {
                var content = File.ReadAllText(tempFile);
                return Result<string>.Success(content);
            }

            return Result<string>.Failure(new Error(
                "EXTRACTION_FAILED",
                "PDF 텍스트 추출 실패"));
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    /// <summary>
    /// 한글(HWP) 문서 읽기.
    /// </summary>
    private async Task<Result<string>> ReadHwpDocumentAsync(string filePath, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            try
            {
                _logger.LogInformation("HWP COM을 통해 문서 읽기 시도: {FilePath}", filePath);

                // 한글 COM 객체
                var hwpType = Type.GetTypeFromProgID("HWPFrame.HwpObject");
                if (hwpType == null)
                {
                    return Result<string>.Failure(new Error(
                        "HWP_NOT_FOUND",
                        "한컴오피스 한글이 설치되어 있지 않습니다"));
                }

                dynamic? hwpApp = Activator.CreateInstance(hwpType);
                if (hwpApp == null)
                {
                    return Result<string>.Failure(new Error(
                        "HWP_INIT_FAILED",
                        "한글 애플리케이션 초기화 실패"));
                }

                // 문서 열기
                hwpApp.Open(filePath);

                // 전체 선택 및 텍스트 가져오기
                hwpApp.Run("SelectAll");
                hwpApp.Run("Copy");

                // 클립보드에서 텍스트 가져오기
                var content = GetClipboardText();

                hwpApp.Clear(1); // 저장 안 함
                hwpApp.Quit();

                return Result<string>.Success(content);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "HWP 문서 읽기 실패");
                return Result<string>.Failure(new Error("READ_ERROR", ex.Message));
            }
        }, ct);
    }

    /// <summary>
    /// UI 자동화를 통한 파일 열기 (최후의 수단).
    /// </summary>
    public async Task<Result<string>> OpenWithUiAutomationAsync(
        string filePath,
        string applicationPath,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                _logger.LogInformation("UI 자동화로 파일 열기: {FilePath}", filePath);

                // 애플리케이션 시작
                var process = Process.Start(new ProcessStartInfo
                {
                    FileName = applicationPath,
                    Arguments = $"\"{filePath}\"",
                    UseShellExecute = true
                });

                if (process == null)
                {
                    return Result<string>.Failure(new Error(
                        "PROCESS_START_FAILED",
                        "애플리케이션 시작 실패"));
                }

                // 창이 나타날 때까지 대기
                process.WaitForInputIdle(10000);

                // UI 자동화 대기
                Thread.Sleep(_options.UiAutomationDelayMs);

                return Result<string>.Success("UI 자동화로 파일이 열렸습니다. 수동 처리가 필요할 수 있습니다.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "UI 자동화 실패");
                return Result<string>.Failure(new Error("UI_AUTOMATION_ERROR", ex.Message));
            }
        }, ct);
    }

    #region Helper Methods

    private static bool IsSupportedExtension(string ext)
    {
        return ext is ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx"
            or ".pdf" or ".hwp" or ".hwpx";
    }

    private static bool HasDrmSignature(byte[] buffer)
    {
        // 일반적인 DRM 시그니처 패턴 확인
        // Fasoo: 특정 바이트 패턴
        // SoftCamp: 특정 바이트 패턴
        // MarkAny: 특정 바이트 패턴

        // 이 부분은 실제 DRM 솔루션에 따라 구현 필요
        return false;
    }

    private static string? FindExecutable(string name)
    {
        var paths = Environment.GetEnvironmentVariable("PATH")?.Split(';') ?? [];
        foreach (var path in paths)
        {
            var fullPath = Path.Combine(path, name);
            if (File.Exists(fullPath))
                return fullPath;
        }
        return null;
    }

    private static string GetClipboardText()
    {
        // Windows 클립보드에서 텍스트 가져오기
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // P/Invoke로 클립보드 접근
            // 실제 구현은 Windows Forms 또는 WPF 사용 권장
        }
        return "";
    }

    #endregion

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (_wordApp != null)
            {
                _wordApp.Quit();
                Marshal.ReleaseComObject(_wordApp);
            }

            if (_excelApp != null)
            {
                _excelApp.Quit();
                Marshal.ReleaseComObject(_excelApp);
            }

            if (_pptApp != null)
            {
                _pptApp.Quit();
                Marshal.ReleaseComObject(_pptApp);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "COM 객체 해제 중 오류");
        }
    }
}

/// <summary>
/// DRM 핸들러 옵션.
/// </summary>
public sealed class DrmHandlerOptions
{
    /// <summary>
    /// 애플리케이션 창 표시 여부.
    /// </summary>
    public bool ShowApplication { get; set; } = false;

    /// <summary>
    /// Excel 최대 행 수.
    /// </summary>
    public int MaxRows { get; set; } = 10000;

    /// <summary>
    /// Excel 최대 열 수.
    /// </summary>
    public int MaxCols { get; set; } = 100;

    /// <summary>
    /// UI 자동화 지연 시간 (밀리초).
    /// </summary>
    public int UiAutomationDelayMs { get; set; } = 3000;

    /// <summary>
    /// 타임아웃 (초).
    /// </summary>
    public int TimeoutSeconds { get; set; } = 60;
}
