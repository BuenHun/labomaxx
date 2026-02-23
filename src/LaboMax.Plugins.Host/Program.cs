using LaboMax.Plugins.Host;
using LaboMax.Plugins.Host.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using System.CommandLine;

// Parse command line arguments
var pluginPathOption = new Option<string>(
    "--plugin-path",
    "Path to the plugin assembly") { IsRequired = true };

var pluginIdOption = new Option<string>(
    "--plugin-id",
    "Unique plugin identifier") { IsRequired = true };

var parentPidOption = new Option<int>(
    "--parent-pid",
    "Parent process ID for lifecycle management") { IsRequired = true };

var pipeNameOption = new Option<string>(
    "--pipe-name",
    "Named pipe for communication") { IsRequired = true };

var rootCommand = new RootCommand("LaboMax Plugin Host")
{
    pluginPathOption,
    pluginIdOption,
    parentPidOption,
    pipeNameOption
};

rootCommand.SetHandler(async (pluginPath, pluginId, parentPid, pipeName) =>
{
    Log.Logger = new LoggerConfiguration()
        .MinimumLevel.Debug()
        .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}")
        .CreateLogger();

    try
    {
        Log.Information("Starting plugin host for {PluginId}", pluginId);
        Log.Information("Plugin path: {PluginPath}", pluginPath);
        Log.Information("Parent PID: {ParentPid}", parentPid);
        Log.Information("Pipe name: {PipeName}", pipeName);

        var host = Host.CreateDefaultBuilder()
            .UseSerilog()
            .ConfigureServices((context, services) =>
            {
                services.AddSingleton(new PluginHostOptions
                {
                    PluginPath = pluginPath,
                    PluginId = pluginId,
                    ParentProcessId = parentPid,
                    PipeName = pipeName
                });

                services.AddSingleton<PluginLoader>();
                services.AddSingleton<PluginExecutor>();
                services.AddHostedService<ParentWatchdog>();
                services.AddHostedService<PluginHostService>();
            })
            .Build();

        await host.RunAsync();
    }
    catch (Exception ex)
    {
        Log.Fatal(ex, "Plugin host terminated unexpectedly");
        Environment.ExitCode = 1;
    }
    finally
    {
        await Log.CloseAndFlushAsync();
    }
},
pluginPathOption, pluginIdOption, parentPidOption, pipeNameOption);

return await rootCommand.InvokeAsync(args);

namespace LaboMax.Plugins.Host
{
    /// <summary>
    /// Plugin host configuration options.
    /// </summary>
    public sealed class PluginHostOptions
    {
        public required string PluginPath { get; init; }
        public required string PluginId { get; init; }
        public required int ParentProcessId { get; init; }
        public required string PipeName { get; init; }
    }
}
