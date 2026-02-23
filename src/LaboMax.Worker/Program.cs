using LaboMax.Worker;
using LaboMax.Worker.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LaboMax",
            "logs",
            "worker-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 7)
    .CreateLogger();

try
{
    Log.Information("Starting LaboMax Worker");

    var host = Host.CreateDefaultBuilder(args)
        .UseSerilog()
        .ConfigureServices((context, services) =>
        {
            services.Configure<WorkerOptions>(
                context.Configuration.GetSection("Worker"));

            services.AddSingleton<PluginHostManager>();
            services.AddSingleton<CoreClient>();
            services.AddHostedService<WorkerService>();
        })
        .Build();

    await host.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Worker terminated unexpectedly");
    Environment.ExitCode = 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

namespace LaboMax.Worker
{
    /// <summary>
    /// Worker configuration options.
    /// </summary>
    public sealed class WorkerOptions
    {
        public string WorkerId { get; set; } = $"worker-{Environment.MachineName}";
        public string CoreAddress { get; set; } = "http://localhost:5001";
        public string PluginsDirectory { get; set; } = "plugins";
        public int MaxConcurrentTasks { get; set; } = 4;
        public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(30);
        public TimeSpan TaskTimeout { get; set; } = TimeSpan.FromMinutes(30);
    }
}
