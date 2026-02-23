using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Drawing;
using System.Drawing.Imaging;
using DrawingImageFormat = System.Drawing.Imaging.ImageFormat;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Tesseract;

namespace LaboMax.Plugins.OCR;

/// <summary>
/// OCR 플러그인 - 이미지에서 텍스트 추출.
/// Tesseract OCR 엔진을 사용하여 다국어 텍스트 인식.
/// </summary>
[SupportedOSPlatform("windows")]
[Plugin(
    Id = "labomax.ocr",
    Name = "OCR Plugin",
    Description = "이미지에서 텍스트 추출 - Tesseract OCR 기반 다국어 지원",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class OCRPlugin : PluginBase, IDisposable
{
    private readonly ILogger<OCRPlugin> _logger;
    private TesseractEngine? _engine;
    private string _tessDataPath;
    private string _currentLanguage;
    private readonly object _engineLock = new();

    public OCRPlugin(ILogger<OCRPlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _tessDataPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tessdata");
        _currentLanguage = "eng";
    }

    public override Task<Result<Unit>> InitializeAsync(IPluginContext context, CancellationToken ct)
    {
        _logger.LogInformation("OCR plugin initializing");

        // tessdata 폴더 확인
        if (!Directory.Exists(_tessDataPath))
        {
            Directory.CreateDirectory(_tessDataPath);
            _logger.LogWarning("tessdata directory created at {Path}. Please download language files from https://github.com/tesseract-ocr/tessdata", _tessDataPath);
        }

        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region OCR Actions

    /// <summary>
    /// 이미지 파일에서 텍스트를 추출합니다.
    /// </summary>
    [Action(
        Name = "ExtractTextFromImage",
        Description = "이미지 파일에서 텍스트를 추출합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<OCRResult>> ExtractTextFromImageAsync(
        [ActionParam(Description = "이미지 파일 경로", Required = true)] string imagePath,
        [ActionParam(Description = "언어 코드 (eng, kor, jpn, chi_sim 등)")] string language = "eng",
        [ActionParam(Description = "페이지 세그먼트 모드 (0-13)")] int pageSegMode = 3,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                if (!File.Exists(imagePath))
                    return Error.NotFound($"Image file not found: {imagePath}");

                _logger.LogInformation("Extracting text from {Path} using language {Lang}", imagePath, language);

                var engine = GetOrCreateEngine(language);
                if (engine == null)
                    return Error.External($"Failed to initialize OCR engine for language: {language}");

                using var img = Pix.LoadFromFile(imagePath);
                using var page = engine.Process(img, (PageSegMode)pageSegMode);

                var text = page.GetText();
                var confidence = page.GetMeanConfidence();

                // 단어별 신뢰도 추출
                var words = new List<OCRWord>();
                using var iter = page.GetIterator();
                iter.Begin();
                do
                {
                    if (iter.TryGetBoundingBox(PageIteratorLevel.Word, out var bounds))
                    {
                        var word = iter.GetText(PageIteratorLevel.Word);
                        var wordConf = iter.GetConfidence(PageIteratorLevel.Word);
                        if (!string.IsNullOrWhiteSpace(word))
                        {
                            words.Add(new OCRWord(
                                Text: word.Trim(),
                                Confidence: wordConf / 100f,
                                Bounds: new OCRBounds(bounds.X1, bounds.Y1, bounds.Width, bounds.Height)
                            ));
                        }
                    }
                } while (iter.Next(PageIteratorLevel.Word));

                _logger.LogInformation("Extracted {WordCount} words with {Confidence:P} confidence", words.Count, confidence);

                return Result<OCRResult>.Success(new OCRResult(
                    Text: text.Trim(),
                    Confidence: confidence,
                    Language: language,
                    Words: words,
                    ImagePath: imagePath
                ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OCR extraction failed");
                return Error.External($"OCR failed: {ex.Message}");
            }
        }, ct);
    }

    /// <summary>
    /// 화면의 특정 영역에서 텍스트를 추출합니다.
    /// </summary>
    [Action(
        Name = "ExtractTextFromScreen",
        Description = "화면의 특정 영역을 캡처하여 텍스트를 추출합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<OCRResult>> ExtractTextFromScreenAsync(
        [ActionParam(Description = "X 좌표")] int x = 0,
        [ActionParam(Description = "Y 좌표")] int y = 0,
        [ActionParam(Description = "너비 (0=전체화면)")] int width = 0,
        [ActionParam(Description = "높이 (0=전체화면)")] int height = 0,
        [ActionParam(Description = "언어 코드")] string language = "eng",
        CancellationToken ct = default)
    {
        try
        {
            // 전체 화면 크기 가져오기
            var screenWidth = GetSystemMetrics(SM_CXSCREEN);
            var screenHeight = GetSystemMetrics(SM_CYSCREEN);

            if (width <= 0) width = screenWidth - x;
            if (height <= 0) height = screenHeight - y;

            _logger.LogInformation("Capturing screen region ({X},{Y},{W},{H})", x, y, width, height);

            // 화면 캡처
            using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(x, y, 0, 0, new Size(width, height));
            }

            // 임시 파일로 저장
            var tempPath = Path.Combine(Path.GetTempPath(), $"labomax_ocr_{Guid.NewGuid()}.png");
            bitmap.Save(tempPath, DrawingImageFormat.Png);

            try
            {
                var result = await ExtractTextFromImageAsync(tempPath, language, ct: ct);

                if (result.IsSuccess)
                {
                    return Result<OCRResult>.Success(result.Value with { ImagePath = $"screen:{x},{y},{width},{height}" });
                }

                return result;
            }
            finally
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Screen OCR failed");
            return Error.External($"Screen OCR failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 이미지에서 특정 텍스트의 위치를 찾습니다.
    /// </summary>
    [Action(
        Name = "FindTextInImage",
        Description = "이미지에서 특정 텍스트의 위치를 찾습니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<OCRFindResult>> FindTextInImageAsync(
        [ActionParam(Description = "이미지 파일 경로", Required = true)] string imagePath,
        [ActionParam(Description = "찾을 텍스트", Required = true)] string searchText,
        [ActionParam(Description = "언어 코드")] string language = "eng",
        [ActionParam(Description = "대소문자 구분")] bool caseSensitive = false,
        CancellationToken ct = default)
    {
        try
        {
            var ocrResult = await ExtractTextFromImageAsync(imagePath, language, ct: ct);
            if (ocrResult.IsFailure)
                return Result<OCRFindResult>.Failure(ocrResult.Error);

            var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var matches = ocrResult.Value.Words
                .Where(w => w.Text.Contains(searchText, comparison))
                .ToList();

            // 연속된 단어로 전체 텍스트 찾기
            var fullMatches = FindConsecutiveWords(ocrResult.Value.Words, searchText, comparison);

            _logger.LogInformation("Found {Count} matches for '{Text}'", matches.Count + fullMatches.Count, searchText);

            return Result<OCRFindResult>.Success(new OCRFindResult(
                SearchText: searchText,
                Found: matches.Count > 0 || fullMatches.Count > 0,
                WordMatches: matches,
                PhraseMatches: fullMatches
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Find text failed");
            return Error.External($"Find text failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 사용 가능한 언어 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetAvailableLanguages",
        Description = "설치된 OCR 언어 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public Task<Result<string[]>> GetAvailableLanguagesAsync(CancellationToken ct = default)
    {
        try
        {
            var languages = new List<string>();

            if (Directory.Exists(_tessDataPath))
            {
                var trainedDataFiles = Directory.GetFiles(_tessDataPath, "*.traineddata");
                languages = trainedDataFiles
                    .Select(f => Path.GetFileNameWithoutExtension(f))
                    .ToList();
            }

            if (languages.Count == 0)
            {
                _logger.LogWarning("No language files found. Download from https://github.com/tesseract-ocr/tessdata");
            }

            return Task.FromResult(Result<string[]>.Success(languages.ToArray()));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get languages");
            return Task.FromResult<Result<string[]>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    /// <summary>
    /// tessdata 경로를 설정합니다.
    /// </summary>
    [Action(
        Name = "SetTessDataPath",
        Description = "Tesseract 언어 데이터 경로를 설정합니다",
        Risk = RiskLevel.Low)]
    public Task<Result<Unit>> SetTessDataPathAsync(
        [ActionParam(Description = "tessdata 폴더 경로", Required = true)] string path,
        CancellationToken ct = default)
    {
        try
        {
            if (!Directory.Exists(path))
                return Task.FromResult<Result<Unit>>(Error.NotFound($"Directory not found: {path}"));

            lock (_engineLock)
            {
                _tessDataPath = path;
                _engine?.Dispose();
                _engine = null;
            }

            _logger.LogInformation("tessdata path set to {Path}", path);
            return Task.FromResult(Result<Unit>.Success(Unit.Value));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<Unit>>(Error.External($"Failed: {ex.Message}"));
        }
    }

    #endregion

    #region Helper Methods

    private TesseractEngine? GetOrCreateEngine(string language)
    {
        lock (_engineLock)
        {
            if (_engine != null && _currentLanguage == language)
                return _engine;

            _engine?.Dispose();

            var langFile = Path.Combine(_tessDataPath, $"{language}.traineddata");
            if (!File.Exists(langFile))
            {
                _logger.LogError("Language file not found: {Path}. Download from https://github.com/tesseract-ocr/tessdata", langFile);
                return null;
            }

            try
            {
                _engine = new TesseractEngine(_tessDataPath, language, EngineMode.Default);
                _currentLanguage = language;
                return _engine;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize Tesseract engine");
                return null;
            }
        }
    }

    private List<OCRPhraseMatch> FindConsecutiveWords(List<OCRWord> words, string searchText, StringComparison comparison)
    {
        var results = new List<OCRPhraseMatch>();
        var searchWords = searchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (searchWords.Length <= 1)
            return results;

        for (int i = 0; i <= words.Count - searchWords.Length; i++)
        {
            bool match = true;
            var matchedWords = new List<OCRWord>();

            for (int j = 0; j < searchWords.Length; j++)
            {
                if (!words[i + j].Text.Equals(searchWords[j], comparison))
                {
                    match = false;
                    break;
                }
                matchedWords.Add(words[i + j]);
            }

            if (match)
            {
                // 전체 바운딩 박스 계산
                var minX = matchedWords.Min(w => w.Bounds.X);
                var minY = matchedWords.Min(w => w.Bounds.Y);
                var maxX = matchedWords.Max(w => w.Bounds.X + w.Bounds.Width);
                var maxY = matchedWords.Max(w => w.Bounds.Y + w.Bounds.Height);

                results.Add(new OCRPhraseMatch(
                    Text: string.Join(" ", matchedWords.Select(w => w.Text)),
                    Confidence: matchedWords.Average(w => w.Confidence),
                    Bounds: new OCRBounds(minX, minY, maxX - minX, maxY - minY),
                    Words: matchedWords
                ));
            }
        }

        return results;
    }

    #endregion

    #region P/Invoke

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    #endregion

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("OCR plugin shutting down");
        Dispose();
        return Task.FromResult(Result.Success());
    }

    public void Dispose()
    {
        lock (_engineLock)
        {
            _engine?.Dispose();
            _engine = null;
        }
    }
}

#region DTOs

public record OCRResult(
    string Text,
    float Confidence,
    string Language,
    List<OCRWord> Words,
    string ImagePath
);

public record OCRWord(
    string Text,
    float Confidence,
    OCRBounds Bounds
);

public record OCRBounds(int X, int Y, int Width, int Height);

public record OCRFindResult(
    string SearchText,
    bool Found,
    List<OCRWord> WordMatches,
    List<OCRPhraseMatch> PhraseMatches
);

public record OCRPhraseMatch(
    string Text,
    float Confidence,
    OCRBounds Bounds,
    List<OCRWord> Words
);

#endregion
