using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;
using Xabe.FFmpeg;

namespace LaboMax.Plugins.Media;

/// <summary>
/// 미디어 처리 플러그인.
/// 이미지, 오디오, 비디오 파일 처리를 제공합니다.
/// </summary>
[Plugin(
    Id = "labomax.media",
    Name = "Media",
    Description = "이미지, 오디오, 비디오 파일 처리",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class MediaPlugin : PluginBase
{
    private readonly ILogger<MediaPlugin> _logger;
    private string? _ffmpegPath;
    private string? _outputDirectory;

    public MediaPlugin(ILogger<MediaPlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public override Task<Result<Unit>> InitializeAsync(
        IPluginContext context,
        CancellationToken ct)
    {
        _ffmpegPath = context.Configuration.GetValueOrDefault("FFmpegPath");
        _outputDirectory = context.Configuration.GetValueOrDefault("OutputDirectory")
            ?? Path.Combine(Path.GetTempPath(), "LaboMax", "Media");

        if (!string.IsNullOrEmpty(_ffmpegPath))
        {
            FFmpeg.SetExecutablesPath(_ffmpegPath);
        }

        Directory.CreateDirectory(_outputDirectory);

        _logger.LogInformation("Media plugin initialized. Output: {Output}", _outputDirectory);
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region Image Actions

    /// <summary>
    /// 이미지 정보를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetImageInfo",
        Description = "이미지 파일의 메타데이터를 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<ImageInfo>> GetImageInfoAsync(
        [ActionParam(Description = "이미지 파일 경로", Required = true)] string filePath,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return Error.NotFound($"File not found: {filePath}");
            }

            using var image = await Image.LoadAsync(filePath, ct);
            var fileInfo = new FileInfo(filePath);

            return new ImageInfo(
                FilePath: filePath,
                Width: image.Width,
                Height: image.Height,
                Format: image.Metadata.DecodedImageFormat?.Name ?? "Unknown",
                FileSize: fileInfo.Length,
                HasAlpha: image.PixelType.AlphaRepresentation != null
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get image info: {Path}", filePath);
            return Error.External($"Failed to get image info: {ex.Message}");
        }
    }

    /// <summary>
    /// 이미지 크기를 조정합니다.
    /// </summary>
    [Action(
        Name = "ResizeImage",
        Description = "이미지 크기를 조정합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> ResizeImageAsync(
        [ActionParam(Description = "입력 이미지 경로", Required = true)] string inputPath,
        [ActionParam(Description = "너비 (0이면 비율 유지)")] int width = 0,
        [ActionParam(Description = "높이 (0이면 비율 유지)")] int height = 0,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            if (width <= 0 && height <= 0)
            {
                return Error.Validation("Either width or height must be specified");
            }

            outputPath ??= GenerateOutputPath(inputPath, "_resized");

            using var image = await Image.LoadAsync(inputPath, ct);

            var resizeOptions = new ResizeOptions
            {
                Size = new Size(
                    width > 0 ? width : 0,
                    height > 0 ? height : 0),
                Mode = ResizeMode.Max
            };

            image.Mutate(x => x.Resize(resizeOptions));
            await image.SaveAsync(outputPath, ct);

            _logger.LogInformation("Resized image: {Input} -> {Output} ({W}x{H})",
                inputPath, outputPath, image.Width, image.Height);

            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to resize image: {Path}", inputPath);
            return Error.External($"Failed to resize image: {ex.Message}");
        }
    }

    /// <summary>
    /// 이미지 형식을 변환합니다.
    /// </summary>
    [Action(
        Name = "ConvertImage",
        Description = "이미지를 다른 형식으로 변환합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> ConvertImageAsync(
        [ActionParam(Description = "입력 이미지 경로", Required = true)] string inputPath,
        [ActionParam(Description = "출력 형식 (png, jpg, webp)", Required = true)] string format,
        [ActionParam(Description = "품질 (1-100, jpg/webp용)")] int quality = 85,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            format = format.ToLowerInvariant().TrimStart('.');
            outputPath ??= Path.ChangeExtension(inputPath, format);

            using var image = await Image.LoadAsync(inputPath, ct);

            switch (format)
            {
                case "png":
                    await image.SaveAsPngAsync(outputPath, new PngEncoder(), ct);
                    break;
                case "jpg":
                case "jpeg":
                    await image.SaveAsJpegAsync(outputPath, new JpegEncoder { Quality = quality }, ct);
                    break;
                case "webp":
                    await image.SaveAsWebpAsync(outputPath, new WebpEncoder { Quality = quality }, ct);
                    break;
                default:
                    return Error.Validation($"Unsupported format: {format}");
            }

            _logger.LogInformation("Converted image: {Input} -> {Output}", inputPath, outputPath);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to convert image: {Path}", inputPath);
            return Error.External($"Failed to convert image: {ex.Message}");
        }
    }

    /// <summary>
    /// 이미지를 자릅니다.
    /// </summary>
    [Action(
        Name = "CropImage",
        Description = "이미지의 특정 영역을 자릅니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> CropImageAsync(
        [ActionParam(Description = "입력 이미지 경로", Required = true)] string inputPath,
        [ActionParam(Description = "X 좌표", Required = true)] int x,
        [ActionParam(Description = "Y 좌표", Required = true)] int y,
        [ActionParam(Description = "너비", Required = true)] int width,
        [ActionParam(Description = "높이", Required = true)] int height,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            outputPath ??= GenerateOutputPath(inputPath, "_cropped");

            using var image = await Image.LoadAsync(inputPath, ct);
            image.Mutate(ctx => ctx.Crop(new Rectangle(x, y, width, height)));
            await image.SaveAsync(outputPath, ct);

            _logger.LogInformation("Cropped image: {Input} -> {Output}", inputPath, outputPath);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to crop image: {Path}", inputPath);
            return Error.External($"Failed to crop image: {ex.Message}");
        }
    }

    /// <summary>
    /// 이미지를 회전합니다.
    /// </summary>
    [Action(
        Name = "RotateImage",
        Description = "이미지를 회전합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> RotateImageAsync(
        [ActionParam(Description = "입력 이미지 경로", Required = true)] string inputPath,
        [ActionParam(Description = "회전 각도 (90, 180, 270)", Required = true)] int degrees,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            outputPath ??= GenerateOutputPath(inputPath, $"_rotated{degrees}");

            using var image = await Image.LoadAsync(inputPath, ct);

            image.Mutate(ctx => ctx.Rotate(degrees switch
            {
                90 => RotateMode.Rotate90,
                180 => RotateMode.Rotate180,
                270 => RotateMode.Rotate270,
                _ => RotateMode.None
            }));

            await image.SaveAsync(outputPath, ct);

            _logger.LogInformation("Rotated image {Degrees}°: {Input} -> {Output}",
                degrees, inputPath, outputPath);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to rotate image: {Path}", inputPath);
            return Error.External($"Failed to rotate image: {ex.Message}");
        }
    }

    /// <summary>
    /// 이미지에 워터마크를 추가합니다.
    /// </summary>
    [Action(
        Name = "AddWatermark",
        Description = "이미지에 워터마크를 추가합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> AddWatermarkAsync(
        [ActionParam(Description = "입력 이미지 경로", Required = true)] string inputPath,
        [ActionParam(Description = "워터마크 이미지 경로", Required = true)] string watermarkPath,
        [ActionParam(Description = "위치 (bottomright, bottomleft, topright, topleft, center)")] string position = "bottomright",
        [ActionParam(Description = "투명도 (0.0-1.0)")] float opacity = 0.5f,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath) || !File.Exists(watermarkPath))
            {
                return Error.NotFound("Input or watermark file not found");
            }

            outputPath ??= GenerateOutputPath(inputPath, "_watermarked");

            using var image = await Image.LoadAsync(inputPath, ct);
            using var watermark = await Image.LoadAsync(watermarkPath, ct);

            // 워터마크 투명도 조정
            watermark.Mutate(ctx => ctx.Opacity(opacity));

            // 위치 계산
            var (x, y) = position.ToLowerInvariant() switch
            {
                "topleft" => (10, 10),
                "topright" => (image.Width - watermark.Width - 10, 10),
                "bottomleft" => (10, image.Height - watermark.Height - 10),
                "center" => ((image.Width - watermark.Width) / 2, (image.Height - watermark.Height) / 2),
                _ => (image.Width - watermark.Width - 10, image.Height - watermark.Height - 10) // bottomright
            };

            image.Mutate(ctx => ctx.DrawImage(watermark, new Point(x, y), 1f));
            await image.SaveAsync(outputPath, ct);

            _logger.LogInformation("Added watermark: {Input} -> {Output}", inputPath, outputPath);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add watermark: {Path}", inputPath);
            return Error.External($"Failed to add watermark: {ex.Message}");
        }
    }

    #endregion

    #region Video Actions

    /// <summary>
    /// 비디오 정보를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetVideoInfo",
        Description = "비디오 파일의 메타데이터를 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<VideoInfo>> GetVideoInfoAsync(
        [ActionParam(Description = "비디오 파일 경로", Required = true)] string filePath,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return Error.NotFound($"File not found: {filePath}");
            }

            var mediaInfo = await FFmpeg.GetMediaInfo(filePath, ct);
            var videoStream = mediaInfo.VideoStreams.FirstOrDefault();
            var audioStream = mediaInfo.AudioStreams.FirstOrDefault();
            var fileInfo = new FileInfo(filePath);

            return new VideoInfo(
                FilePath: filePath,
                Duration: mediaInfo.Duration,
                Width: videoStream?.Width ?? 0,
                Height: videoStream?.Height ?? 0,
                FrameRate: videoStream?.Framerate ?? 0,
                Codec: videoStream?.Codec ?? "Unknown",
                AudioCodec: audioStream?.Codec,
                FileSize: fileInfo.Length,
                Bitrate: (long)(mediaInfo.Size * 8 / mediaInfo.Duration.TotalSeconds)
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get video info: {Path}", filePath);
            return Error.External($"Failed to get video info: {ex.Message}");
        }
    }

    /// <summary>
    /// 비디오에서 썸네일을 추출합니다.
    /// </summary>
    [Action(
        Name = "ExtractThumbnail",
        Description = "비디오에서 썸네일 이미지를 추출합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> ExtractThumbnailAsync(
        [ActionParam(Description = "비디오 파일 경로", Required = true)] string inputPath,
        [ActionParam(Description = "추출 시간 (초)")] double timeSeconds = 1.0,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            outputPath ??= Path.Combine(
                _outputDirectory!,
                $"{Path.GetFileNameWithoutExtension(inputPath)}_thumb.png");

            var conversion = await FFmpeg.Conversions.FromSnippet.Snapshot(
                inputPath, outputPath, TimeSpan.FromSeconds(timeSeconds));

            await conversion.Start(ct);

            _logger.LogInformation("Extracted thumbnail: {Input} -> {Output}", inputPath, outputPath);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to extract thumbnail: {Path}", inputPath);
            return Error.External($"Failed to extract thumbnail: {ex.Message}");
        }
    }

    /// <summary>
    /// 비디오 형식을 변환합니다.
    /// </summary>
    [Action(
        Name = "ConvertVideo",
        Description = "비디오를 다른 형식으로 변환합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<string>> ConvertVideoAsync(
        [ActionParam(Description = "입력 비디오 경로", Required = true)] string inputPath,
        [ActionParam(Description = "출력 형식 (mp4, webm, avi, mkv)", Required = true)] string format,
        [ActionParam(Description = "비디오 코덱 (h264, h265, vp9)")] string? videoCodec = null,
        [ActionParam(Description = "오디오 코덱 (aac, mp3, opus)")] string? audioCodec = null,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            format = format.ToLowerInvariant().TrimStart('.');
            outputPath ??= Path.Combine(
                _outputDirectory!,
                $"{Path.GetFileNameWithoutExtension(inputPath)}_converted.{format}");

            var mediaInfo = await FFmpeg.GetMediaInfo(inputPath, ct);

            var conversion = FFmpeg.Conversions.New();

            var videoStream = mediaInfo.VideoStreams.FirstOrDefault();
            if (videoStream is not null)
            {
                if (!string.IsNullOrEmpty(videoCodec))
                {
                    videoStream.SetCodec(videoCodec switch
                    {
                        "h264" => VideoCodec.h264,
                        "h265" or "hevc" => VideoCodec.hevc,
                        "vp9" => VideoCodec.vp9,
                        _ => VideoCodec.h264
                    });
                }
                conversion.AddStream(videoStream);
            }

            var audioStream = mediaInfo.AudioStreams.FirstOrDefault();
            if (audioStream is not null)
            {
                if (!string.IsNullOrEmpty(audioCodec))
                {
                    audioStream.SetCodec(audioCodec switch
                    {
                        "aac" => AudioCodec.aac,
                        "mp3" => AudioCodec.mp3,
                        "opus" => AudioCodec.opus,
                        _ => AudioCodec.aac
                    });
                }
                conversion.AddStream(audioStream);
            }

            conversion.SetOutput(outputPath);

            await conversion.Start(ct);

            _logger.LogInformation("Converted video: {Input} -> {Output}", inputPath, outputPath);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to convert video: {Path}", inputPath);
            return Error.External($"Failed to convert video: {ex.Message}");
        }
    }

    /// <summary>
    /// 비디오에서 오디오를 추출합니다.
    /// </summary>
    [Action(
        Name = "ExtractAudio",
        Description = "비디오에서 오디오 트랙을 추출합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> ExtractAudioAsync(
        [ActionParam(Description = "비디오 파일 경로", Required = true)] string inputPath,
        [ActionParam(Description = "출력 형식 (mp3, aac, wav)")] string format = "mp3",
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            format = format.ToLowerInvariant().TrimStart('.');
            outputPath ??= Path.Combine(
                _outputDirectory!,
                $"{Path.GetFileNameWithoutExtension(inputPath)}.{format}");

            var conversion = await FFmpeg.Conversions.FromSnippet.ExtractAudio(inputPath, outputPath);
            await conversion.Start(ct);

            _logger.LogInformation("Extracted audio: {Input} -> {Output}", inputPath, outputPath);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to extract audio: {Path}", inputPath);
            return Error.External($"Failed to extract audio: {ex.Message}");
        }
    }

    /// <summary>
    /// 비디오를 트리밍합니다.
    /// </summary>
    [Action(
        Name = "TrimVideo",
        Description = "비디오의 특정 구간을 잘라냅니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> TrimVideoAsync(
        [ActionParam(Description = "입력 비디오 경로", Required = true)] string inputPath,
        [ActionParam(Description = "시작 시간 (초)", Required = true)] double startSeconds,
        [ActionParam(Description = "종료 시간 (초)", Required = true)] double endSeconds,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            outputPath ??= GenerateOutputPath(inputPath, "_trimmed");

            var conversion = await FFmpeg.Conversions.FromSnippet.Split(
                inputPath,
                outputPath,
                TimeSpan.FromSeconds(startSeconds),
                TimeSpan.FromSeconds(endSeconds - startSeconds));

            await conversion.Start(ct);

            _logger.LogInformation("Trimmed video: {Input} -> {Output} ({Start}s-{End}s)",
                inputPath, outputPath, startSeconds, endSeconds);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to trim video: {Path}", inputPath);
            return Error.External($"Failed to trim video: {ex.Message}");
        }
    }

    #endregion

    #region Audio Actions

    /// <summary>
    /// 오디오 정보를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetAudioInfo",
        Description = "오디오 파일의 메타데이터를 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<AudioInfo>> GetAudioInfoAsync(
        [ActionParam(Description = "오디오 파일 경로", Required = true)] string filePath,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return Error.NotFound($"File not found: {filePath}");
            }

            var mediaInfo = await FFmpeg.GetMediaInfo(filePath, ct);
            var audioStream = mediaInfo.AudioStreams.FirstOrDefault();
            var fileInfo = new FileInfo(filePath);

            return new AudioInfo(
                FilePath: filePath,
                Duration: mediaInfo.Duration,
                Codec: audioStream?.Codec ?? "Unknown",
                SampleRate: audioStream?.SampleRate ?? 0,
                Channels: audioStream?.Channels ?? 0,
                Bitrate: audioStream?.Bitrate ?? 0,
                FileSize: fileInfo.Length
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get audio info: {Path}", filePath);
            return Error.External($"Failed to get audio info: {ex.Message}");
        }
    }

    /// <summary>
    /// 오디오 형식을 변환합니다.
    /// </summary>
    [Action(
        Name = "ConvertAudio",
        Description = "오디오를 다른 형식으로 변환합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> ConvertAudioAsync(
        [ActionParam(Description = "입력 오디오 경로", Required = true)] string inputPath,
        [ActionParam(Description = "출력 형식 (mp3, wav, aac, ogg)", Required = true)] string format,
        [ActionParam(Description = "비트레이트 (kbps)")] int? bitrate = null,
        [ActionParam(Description = "출력 경로 (선택)")] string? outputPath = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(inputPath))
            {
                return Error.NotFound($"File not found: {inputPath}");
            }

            format = format.ToLowerInvariant().TrimStart('.');
            outputPath ??= Path.Combine(
                _outputDirectory!,
                $"{Path.GetFileNameWithoutExtension(inputPath)}.{format}");

            var mediaInfo = await FFmpeg.GetMediaInfo(inputPath, ct);

            var conversion = FFmpeg.Conversions.New()
                .AddStream(mediaInfo.AudioStreams.FirstOrDefault())
                .SetOutput(outputPath);

            if (bitrate.HasValue)
            {
                conversion.SetAudioBitrate(bitrate.Value * 1000);
            }

            await conversion.Start(ct);

            _logger.LogInformation("Converted audio: {Input} -> {Output}", inputPath, outputPath);
            return outputPath;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to convert audio: {Path}", inputPath);
            return Error.External($"Failed to convert audio: {ex.Message}");
        }
    }

    #endregion

    #region Helper Methods

    private string GenerateOutputPath(string inputPath, string suffix)
    {
        var dir = Path.GetDirectoryName(inputPath) ?? _outputDirectory!;
        var name = Path.GetFileNameWithoutExtension(inputPath);
        var ext = Path.GetExtension(inputPath);
        return Path.Combine(dir, $"{name}{suffix}{ext}");
    }

    #endregion

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Media plugin shutting down");
        return Task.FromResult(Result.Success());
    }
}

#region Models

public record ImageInfo(
    string FilePath,
    int Width,
    int Height,
    string Format,
    long FileSize,
    bool HasAlpha
);

public record VideoInfo(
    string FilePath,
    TimeSpan Duration,
    int Width,
    int Height,
    double FrameRate,
    string Codec,
    string? AudioCodec,
    long FileSize,
    long Bitrate
);

public record AudioInfo(
    string FilePath,
    TimeSpan Duration,
    string Codec,
    int SampleRate,
    int Channels,
    long Bitrate,
    long FileSize
);

#endregion
