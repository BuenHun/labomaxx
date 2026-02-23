using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using LaboMax.Core.Api;

namespace LaboMax.Core.Metrics;

/// <summary>
/// Prometheus metrics collector for LaboMax.
/// </summary>
public sealed class PrometheusMetricsCollector : IMetricsCollector
{
    private readonly ConcurrentDictionary<string, Counter> _counters = new();
    private readonly ConcurrentDictionary<string, Gauge> _gauges = new();
    private readonly ConcurrentDictionary<string, Histogram> _histograms = new();
    private readonly ConcurrentDictionary<string, Summary> _summaries = new();

    private static readonly string[] DefaultQuantiles = ["0.5", "0.9", "0.95", "0.99"];
    private static readonly double[] DefaultBuckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10];

    public PrometheusMetricsCollector()
    {
        InitializeMetrics();
    }

    private void InitializeMetrics()
    {
        // Job metrics
        CreateCounter("labomax_jobs_total", "Total number of jobs created", ["status"]);
        CreateGauge("labomax_jobs_active", "Number of currently active jobs");
        CreateHistogram("labomax_job_duration_seconds", "Job duration in seconds", ["status"]);

        // Step metrics
        CreateCounter("labomax_steps_total", "Total number of steps executed", ["type", "status"]);
        CreateHistogram("labomax_step_duration_seconds", "Step duration in seconds", ["type"]);

        // LLM metrics
        CreateCounter("labomax_llm_requests_total", "Total LLM requests", ["provider", "model", "status"]);
        CreateCounter("labomax_llm_tokens_total", "Total tokens used", ["provider", "model", "type"]);
        CreateHistogram("labomax_llm_request_duration_seconds", "LLM request duration", ["provider", "model"]);
        CreateGauge("labomax_llm_cost_total", "Total estimated LLM cost in USD");

        // Plugin metrics
        CreateCounter("labomax_plugin_executions_total", "Total plugin executions", ["plugin", "action", "status"]);
        CreateHistogram("labomax_plugin_execution_duration_seconds", "Plugin execution duration", ["plugin", "action"]);
        CreateGauge("labomax_plugins_enabled", "Number of enabled plugins");

        // Queue metrics
        CreateGauge("labomax_queue_depth", "Current queue depth", ["queue"]);
        CreateCounter("labomax_queue_messages_total", "Total messages processed", ["queue", "status"]);
        CreateHistogram("labomax_queue_latency_seconds", "Queue message latency", ["queue"]);

        // Safety metrics
        CreateGauge("labomax_safety_budget_remaining", "Remaining safety budget", ["resource"]);
        CreateCounter("labomax_safety_violations_total", "Total safety violations", ["type"]);
        CreateCounter("labomax_approvals_total", "Total approval requests", ["status"]);

        // System metrics
        CreateGauge("labomax_process_memory_bytes", "Process memory usage");
        CreateGauge("labomax_process_cpu_seconds_total", "Total CPU time");
        CreateGauge("labomax_process_threads", "Number of threads");

        // Circuit breaker metrics
        CreateGauge("labomax_circuit_breaker_state", "Circuit breaker state (0=closed, 1=half-open, 2=open)", ["resource"]);
        CreateCounter("labomax_circuit_breaker_failures_total", "Circuit breaker failures", ["resource"]);
    }

    #region Recording Methods

    public void IncrementCounter(string name, double value = 1, params string[] labelValues)
    {
        var key = BuildKey(name, labelValues);
        _counters.AddOrUpdate(key,
            _ => new Counter { Name = name, Labels = labelValues, Value = value },
            (_, c) => { c.Value += value; return c; });
    }

    public void SetGauge(string name, double value, params string[] labelValues)
    {
        var key = BuildKey(name, labelValues);
        _gauges.AddOrUpdate(key,
            _ => new Gauge { Name = name, Labels = labelValues, Value = value },
            (_, g) => { g.Value = value; return g; });
    }

    public void ObserveHistogram(string name, double value, params string[] labelValues)
    {
        var key = BuildKey(name, labelValues);
        _histograms.AddOrUpdate(key,
            _ => new Histogram { Name = name, Labels = labelValues, Buckets = new(DefaultBuckets) },
            (_, h) => { h.Observe(value); return h; });
    }

    public void ObserveSummary(string name, double value, params string[] labelValues)
    {
        var key = BuildKey(name, labelValues);
        _summaries.AddOrUpdate(key,
            _ => new Summary { Name = name, Labels = labelValues },
            (_, s) => { s.Observe(value); return s; });
    }

    #endregion

    #region Convenience Methods

    public void RecordJobCreated(string status)
    {
        IncrementCounter("labomax_jobs_total", 1, status);
    }

    public void SetActiveJobs(int count)
    {
        SetGauge("labomax_jobs_active", count);
    }

    public void RecordJobDuration(double seconds, string status)
    {
        ObserveHistogram("labomax_job_duration_seconds", seconds, status);
    }

    public void RecordStepExecuted(string type, string status, double duration)
    {
        IncrementCounter("labomax_steps_total", 1, type, status);
        ObserveHistogram("labomax_step_duration_seconds", duration, type);
    }

    public void RecordLlmRequest(string provider, string model, string status, double duration, int promptTokens, int completionTokens)
    {
        IncrementCounter("labomax_llm_requests_total", 1, provider, model, status);
        IncrementCounter("labomax_llm_tokens_total", promptTokens, provider, model, "prompt");
        IncrementCounter("labomax_llm_tokens_total", completionTokens, provider, model, "completion");
        ObserveHistogram("labomax_llm_request_duration_seconds", duration, provider, model);
    }

    public void RecordPluginExecution(string plugin, string action, string status, double duration)
    {
        IncrementCounter("labomax_plugin_executions_total", 1, plugin, action, status);
        ObserveHistogram("labomax_plugin_execution_duration_seconds", duration, plugin, action);
    }

    public void SetQueueDepth(string queue, int depth)
    {
        SetGauge("labomax_queue_depth", depth, queue);
    }

    public void RecordQueueMessage(string queue, string status, double latency)
    {
        IncrementCounter("labomax_queue_messages_total", 1, queue, status);
        ObserveHistogram("labomax_queue_latency_seconds", latency, queue);
    }

    public void SetCircuitBreakerState(string resource, int state)
    {
        SetGauge("labomax_circuit_breaker_state", state, resource);
    }

    public void UpdateSystemMetrics()
    {
        var process = Process.GetCurrentProcess();
        SetGauge("labomax_process_memory_bytes", process.WorkingSet64);
        SetGauge("labomax_process_cpu_seconds_total", process.TotalProcessorTime.TotalSeconds);
        SetGauge("labomax_process_threads", process.Threads.Count);
    }

    #endregion

    #region Output Methods

    public Task<string> GetPrometheusMetricsAsync(CancellationToken ct = default)
    {
        UpdateSystemMetrics();

        var sb = new StringBuilder();
        var metadata = new HashSet<string>();

        // Output counters
        foreach (var counter in _counters.Values)
        {
            WriteMetadata(sb, metadata, counter.Name, "counter", GetHelp(counter.Name));
            WriteMetric(sb, counter.Name, counter.Value, counter.Labels);
        }

        // Output gauges
        foreach (var gauge in _gauges.Values)
        {
            WriteMetadata(sb, metadata, gauge.Name, "gauge", GetHelp(gauge.Name));
            WriteMetric(sb, gauge.Name, gauge.Value, gauge.Labels);
        }

        // Output histograms
        foreach (var histogram in _histograms.Values.GroupBy(h => h.Name))
        {
            var first = histogram.First();
            WriteMetadata(sb, metadata, first.Name, "histogram", GetHelp(first.Name));

            foreach (var h in histogram)
            {
                h.WritePrometheus(sb);
            }
        }

        // Output summaries
        foreach (var summary in _summaries.Values.GroupBy(s => s.Name))
        {
            var first = summary.First();
            WriteMetadata(sb, metadata, first.Name, "summary", GetHelp(first.Name));

            foreach (var s in summary)
            {
                s.WritePrometheus(sb);
            }
        }

        return Task.FromResult(sb.ToString());
    }

    public Task<MetricsResponse> GetCurrentMetricsAsync(CancellationToken ct = default)
    {
        UpdateSystemMetrics();

        // Aggregate metrics for dashboard
        return Task.FromResult(new MetricsResponse
        {
            Timestamp = DateTimeOffset.UtcNow,
            Jobs = new JobMetrics
            {
                Active = (int)(_gauges.TryGetValue("labomax_jobs_active:", out var g) ? g.Value : 0),
                Completed = (int)(_counters.TryGetValue("labomax_jobs_total:completed", out var c) ? c.Value : 0),
                Failed = (int)(_counters.TryGetValue("labomax_jobs_total:failed", out var f) ? f.Value : 0),
                SuccessRate = CalculateSuccessRate()
            },
            Queue = new QueueMetrics
            {
                Depth = (int)(_gauges.TryGetValue("labomax_queue_depth:default", out var qd) ? qd.Value : 0)
            },
            Llm = new LlmMetrics
            {
                TotalRequests = (int)_counters.Values
                    .Where(c => c.Name == "labomax_llm_requests_total")
                    .Sum(c => c.Value)
            }
        });
    }

    private double CalculateSuccessRate()
    {
        var completed = _counters.Values
            .Where(c => c.Name == "labomax_jobs_total" && c.Labels.Contains("completed"))
            .Sum(c => c.Value);

        var total = _counters.Values
            .Where(c => c.Name == "labomax_jobs_total")
            .Sum(c => c.Value);

        return total > 0 ? completed / total : 0;
    }

    #endregion

    #region Private Methods

    private void CreateCounter(string name, string help, string[]? labels = null)
    {
        _metricHelp[name] = help;
        _metricLabels[name] = labels ?? [];
    }

    private void CreateGauge(string name, string help, string[]? labels = null)
    {
        _metricHelp[name] = help;
        _metricLabels[name] = labels ?? [];
    }

    private void CreateHistogram(string name, string help, string[]? labels = null)
    {
        _metricHelp[name] = help;
        _metricLabels[name] = labels ?? [];
    }

    private readonly ConcurrentDictionary<string, string> _metricHelp = new();
    private readonly ConcurrentDictionary<string, string[]> _metricLabels = new();

    private string GetHelp(string name)
    {
        return _metricHelp.GetValueOrDefault(name, "");
    }

    private static string BuildKey(string name, string[] labels)
    {
        return labels.Length == 0 ? $"{name}:" : $"{name}:{string.Join(",", labels)}";
    }

    private static void WriteMetadata(StringBuilder sb, HashSet<string> written, string name, string type, string help)
    {
        if (written.Contains(name)) return;
        written.Add(name);

        if (!string.IsNullOrEmpty(help))
            sb.AppendLine($"# HELP {name} {help}");
        sb.AppendLine($"# TYPE {name} {type}");
    }

    private static void WriteMetric(StringBuilder sb, string name, double value, string[] labels)
    {
        if (labels.Length == 0)
        {
            sb.AppendLine($"{name} {value}");
        }
        else
        {
            // Build label string
            var labelStr = string.Join(",", labels.Select((l, i) => $"l{i}=\"{EscapeLabel(l)}\""));
            sb.AppendLine($"{name}{{{labelStr}}} {value}");
        }
    }

    private static string EscapeLabel(string value)
    {
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
    }

    #endregion

    #region Metric Types

    private class Counter
    {
        public string Name { get; init; } = "";
        public string[] Labels { get; init; } = [];
        public double Value { get; set; }
    }

    private class Gauge
    {
        public string Name { get; init; } = "";
        public string[] Labels { get; init; } = [];
        public double Value { get; set; }
    }

    private class Histogram
    {
        public string Name { get; init; } = "";
        public string[] Labels { get; init; } = [];
        public List<double> Buckets { get; init; } = new();
        private readonly List<double> _observations = new();
        private double _sum;
        private int _count;

        public void Observe(double value)
        {
            lock (_observations)
            {
                _observations.Add(value);
                _sum += value;
                _count++;
            }
        }

        public void WritePrometheus(StringBuilder sb)
        {
            var labelStr = Labels.Length == 0 ? "" : "{" + string.Join(",", Labels.Select((l, i) => $"l{i}=\"{l}\"")) + "}";

            lock (_observations)
            {
                foreach (var bucket in Buckets)
                {
                    var count = _observations.Count(o => o <= bucket);
                    sb.AppendLine($"{Name}_bucket{{le=\"{bucket}\"{(labelStr.Length > 0 ? "," + labelStr[1..^1] : "")}}} {count}");
                }

                sb.AppendLine($"{Name}_bucket{{le=\"+Inf\"{(labelStr.Length > 0 ? "," + labelStr[1..^1] : "")}}} {_count}");
                sb.AppendLine($"{Name}_sum{labelStr} {_sum}");
                sb.AppendLine($"{Name}_count{labelStr} {_count}");
            }
        }
    }

    private class Summary
    {
        public string Name { get; init; } = "";
        public string[] Labels { get; init; } = [];
        private readonly List<double> _observations = new();
        private double _sum;
        private int _count;

        public void Observe(double value)
        {
            lock (_observations)
            {
                _observations.Add(value);
                _sum += value;
                _count++;
            }
        }

        public void WritePrometheus(StringBuilder sb)
        {
            var labelStr = Labels.Length == 0 ? "" : "{" + string.Join(",", Labels.Select((l, i) => $"l{i}=\"{l}\"")) + "}";

            lock (_observations)
            {
                if (_observations.Count > 0)
                {
                    var sorted = _observations.OrderBy(x => x).ToList();
                    foreach (var q in new[] { 0.5, 0.9, 0.95, 0.99 })
                    {
                        var idx = (int)(q * sorted.Count);
                        sb.AppendLine($"{Name}{{quantile=\"{q}\"{(labelStr.Length > 0 ? "," + labelStr[1..^1] : "")}}} {sorted[idx]}");
                    }
                }

                sb.AppendLine($"{Name}_sum{labelStr} {_sum}");
                sb.AppendLine($"{Name}_count{labelStr} {_count}");
            }
        }
    }

    #endregion
}
