namespace LaboMax.Core.Configuration;

/// <summary>
/// 성능 및 저사양 모드 설정.
/// Low-spec 환경에서도 원활하게 동작하도록 최적화 옵션 제공.
/// </summary>
public sealed class PerformanceOptions
{
    /// <summary>
    /// 저사양 모드 활성화 (자동 감지 또는 수동 설정)
    /// </summary>
    public bool LowSpecMode { get; set; } = false;

    /// <summary>
    /// 자동으로 시스템 사양 감지하여 저사양 모드 활성화
    /// </summary>
    public bool AutoDetectLowSpec { get; set; } = true;

    /// <summary>
    /// 저사양 모드 기준: 최소 RAM (MB)
    /// </summary>
    public int LowSpecRamThresholdMb { get; set; } = 4096; // 4GB 이하면 저사양

    /// <summary>
    /// 저사양 모드 기준: 최소 CPU 코어 수
    /// </summary>
    public int LowSpecCpuCoreThreshold { get; set; } = 4;

    /// <summary>
    /// 동시 작업 최대 수
    /// </summary>
    public int MaxConcurrentJobs { get; set; } = 5;

    /// <summary>
    /// 동시 LLM 요청 최대 수
    /// </summary>
    public int MaxConcurrentLlmRequests { get; set; } = 3;

    /// <summary>
    /// 워커 스레드 수 (0 = 자동)
    /// </summary>
    public int WorkerThreadCount { get; set; } = 0;

    /// <summary>
    /// 메모리 캐시 최대 크기 (MB)
    /// </summary>
    public int MaxCacheSizeMb { get; set; } = 256;

    /// <summary>
    /// UI 새로고침 간격 (밀리초)
    /// </summary>
    public int UiRefreshIntervalMs { get; set; } = 1000;

    /// <summary>
    /// 애니메이션 활성화
    /// </summary>
    public bool EnableAnimations { get; set; } = true;

    /// <summary>
    /// 백그라운드 작업 최대 메모리 사용량 (MB)
    /// </summary>
    public int MaxBackgroundMemoryMb { get; set; } = 512;

    /// <summary>
    /// 청크 처리 배치 크기
    /// </summary>
    public int ChunkBatchSize { get; set; } = 10;

    /// <summary>
    /// 가비지 컬렉션 강제 실행 간격 (분)
    /// </summary>
    public int ForceGcIntervalMinutes { get; set; } = 5;

    /// <summary>
    /// 저사양 모드일 때 설정 자동 조정
    /// </summary>
    public PerformanceOptions ApplyLowSpecSettings()
    {
        if (!LowSpecMode) return this;

        return new PerformanceOptions
        {
            LowSpecMode = true,
            AutoDetectLowSpec = AutoDetectLowSpec,
            LowSpecRamThresholdMb = LowSpecRamThresholdMb,
            LowSpecCpuCoreThreshold = LowSpecCpuCoreThreshold,

            // 저사양 최적화 값
            MaxConcurrentJobs = 2,
            MaxConcurrentLlmRequests = 1,
            WorkerThreadCount = 2,
            MaxCacheSizeMb = 64,
            UiRefreshIntervalMs = 2000,
            EnableAnimations = false,
            MaxBackgroundMemoryMb = 256,
            ChunkBatchSize = 5,
            ForceGcIntervalMinutes = 2
        };
    }
}

/// <summary>
/// 시스템 사양 감지 서비스
/// </summary>
public sealed class SystemSpecDetector
{
    private readonly PerformanceOptions _options;

    public SystemSpecDetector(PerformanceOptions options)
    {
        _options = options;
    }

    /// <summary>
    /// 현재 시스템 사양 정보
    /// </summary>
    public SystemSpec GetSystemSpec()
    {
        var totalRamMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024);
        var cpuCores = Environment.ProcessorCount;

        return new SystemSpec
        {
            TotalRamMb = totalRamMb,
            CpuCores = cpuCores,
            Is64Bit = Environment.Is64BitOperatingSystem,
            OsVersion = Environment.OSVersion.ToString(),
            ClrVersion = Environment.Version.ToString()
        };
    }

    /// <summary>
    /// 저사양 환경인지 판단
    /// </summary>
    public bool IsLowSpec()
    {
        if (!_options.AutoDetectLowSpec)
            return _options.LowSpecMode;

        var spec = GetSystemSpec();

        return spec.TotalRamMb < _options.LowSpecRamThresholdMb ||
               spec.CpuCores < _options.LowSpecCpuCoreThreshold;
    }

    /// <summary>
    /// 권장 설정 반환
    /// </summary>
    public PerformanceOptions GetRecommendedOptions()
    {
        var options = new PerformanceOptions
        {
            LowSpecMode = IsLowSpec(),
            AutoDetectLowSpec = _options.AutoDetectLowSpec
        };

        return options.ApplyLowSpecSettings();
    }
}

/// <summary>
/// 시스템 사양 정보
/// </summary>
public sealed record SystemSpec
{
    public long TotalRamMb { get; init; }
    public int CpuCores { get; init; }
    public bool Is64Bit { get; init; }
    public string OsVersion { get; init; } = "";
    public string ClrVersion { get; init; } = "";

    public string GetSummary()
    {
        var specLevel = TotalRamMb switch
        {
            >= 16384 => "High",
            >= 8192 => "Medium",
            >= 4096 => "Low",
            _ => "Very Low"
        };

        return $"{specLevel} Spec: {TotalRamMb}MB RAM, {CpuCores} Cores, {(Is64Bit ? "64-bit" : "32-bit")}";
    }
}

/// <summary>
/// 메모리 관리 유틸리티
/// </summary>
public static class MemoryManager
{
    private static DateTime _lastGc = DateTime.MinValue;
    private static readonly object _gcLock = new();

    /// <summary>
    /// 조건부 가비지 컬렉션 실행
    /// </summary>
    public static void TryCollect(int intervalMinutes = 5, bool force = false)
    {
        lock (_gcLock)
        {
            if (!force && (DateTime.Now - _lastGc).TotalMinutes < intervalMinutes)
                return;

            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            _lastGc = DateTime.Now;
        }
    }

    /// <summary>
    /// 메모리 압박 상태인지 확인
    /// </summary>
    public static bool IsMemoryPressure(int thresholdMb = 100)
    {
        var info = GC.GetGCMemoryInfo();
        var availableMb = (info.TotalAvailableMemoryBytes - info.MemoryLoadBytes) / (1024 * 1024);
        return availableMb < thresholdMb;
    }

    /// <summary>
    /// 현재 메모리 사용량 (MB)
    /// </summary>
    public static long GetUsedMemoryMb()
    {
        return GC.GetTotalMemory(false) / (1024 * 1024);
    }
}
