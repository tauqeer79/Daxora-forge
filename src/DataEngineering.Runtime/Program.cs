using DataEngineering.Runtime;

// Daxora ETL Runtime agent.
// Runs as a Windows service (sc.exe), a systemd unit, a container, or a console process.
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService();
DataEngineering.Logging.StructuredLogging.AddStructuredLogging(builder.Logging, builder.Configuration, AppContext.BaseDirectory, "agent");
builder.Services.AddOptions<AgentOptions>().Bind(builder.Configuration.GetSection("Agent"));
builder.Services.AddSingleton<ControlPlaneClient>();
builder.Services.AddSingleton<RunExecutor>();
builder.Services.AddSingleton<TrainingExecutor>();
builder.Services.AddHostedService<AgentWorker>();
// Reliability tests only: DAXORA_TEST_FAULT=after-commit:exit kills the agent right after a destination COMMIT;
// after-commit:throw loses the acknowledgement (the commit happened, the agent sees an error). Unset in normal use.
// before-commit:wait:<file> holds the open load (fence taken, rows written) until <file> exists; <file>.fail then fails it.
if (Environment.GetEnvironmentVariable("DAXORA_TEST_FAULT") is { Length: > 0 } fault && fault.Split(':', 3) is [var point, var action, ..] parts)
    DataEngineering.Connectors.Abstractions.LoadFaults.Hook = async at =>
    {
        if (at != point) return;
        Console.Error.WriteLine($"DAXORA_TEST_FAULT: {action} at {at}");
        if (action == "exit") System.Diagnostics.Process.GetCurrentProcess().Kill();
        if (action == "wait" && parts.Length == 3)
        {
            while (!File.Exists(parts[2])) await Task.Delay(200);
            if (!File.Exists(parts[2] + ".fail")) return;
        }
        throw new IOException($"DAXORA_TEST_FAULT: connection lost at {at}");
    };
builder.Build().Run();
