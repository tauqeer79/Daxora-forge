using DataEngineering.Connectors;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Files;
using DataEngineering.Intelligence;
using Microsoft.Extensions.Options;

namespace DataEngineering.Runtime;

/// <summary>
/// Trains one leased Data IQ job on this agent: reads the dataset through the agent's own connectors (a reservoir sample, like
/// the web server takes, but larger), runs AutoML, measures the version in use for a retrain, and sends back the runs.
/// The web server stores them and decides what to register or promote.
/// </summary>
public sealed class TrainingExecutor(ControlPlaneClient client, IOptions<AgentOptions> options, ILogger<TrainingExecutor> log)
{
    private readonly ConnectorRegistry _registry = new(BuiltInConnectors.Create());

    public async Task ExecuteAsync(TrainingLease lease, CancellationToken stopping)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var workDir = Path.Combine(Path.GetFullPath(options.Value.WorkPath), "training-" + lease.JobId.ToString("N"));
        var step = "Reading data";
        var finished = false;
        var renew = Task.Run(async () =>
        {
            while (!finished)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(30), cancel.Token); } catch (OperationCanceledException) { return; }
                try
                {
                    if ((await client.TrainingProgressAsync(lease.JobId, new TrainingProgress(step), CancellationToken.None)).LeaseLost)
                    {
                        log.LogWarning("Training job {Job}: the web app took the job back; stopping", lease.JobId);
                        cancel.Cancel();
                        return;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { log.LogWarning("Training job {Job}: could not renew the lease: {Message}", lease.JobId, ex.Message); }
            }
        }, CancellationToken.None);

        TrainingOutcome outcome;
        try
        {
            log.LogInformation("Training job {Job}: {Title}, reading {Object}", lease.JobId, lease.Title, lease.ObjectPath);
            var ds = lease.Dataset;
            var settings = new Dictionary<string, string>(ds.Settings, StringComparer.OrdinalIgnoreCase);
            if (ds.FileToken is { Length: > 0 } token)
            {
                Directory.CreateDirectory(workDir);
                var local = Path.Combine(workDir, token);
                await client.DownloadTrainingFileAsync(lease.JobId, token, local, cancel.Token);
                settings[FileSettings.ResolvedPath] = local;
            }
            var source = _registry.Get(ds.ConnectorKey) as ISourceConnector ?? throw new InvalidOperationException($"The {ds.ConnectorKey} connector cannot read data.");
            var ctx = new ConnectorContext(settings, ds.Secret, TimeSpan.FromMinutes(30));
            Frame frame;
            await using (var reader = await source.OpenReaderAsync(ctx, lease.ObjectPath, new ReadOptions(lease.MaxReadRows), cancel.Token))
                frame = await Frame.SampleAsync(reader.Columns.Select(c => c.Name).ToList(), reader.ReadAsync(cancel.Token), lease.MaxRows, cancel.Token);
            step = "Training";
            log.LogInformation("Training job {Job}: {Rows:N0} rows (of {Source:N0}), {Algorithms}", lease.JobId, frame.Rows, frame.SourceRows, string.Join(", ", lease.Spec.Algorithms));
            var python = options.Value.PythonPath is { Length: > 0 } p ? p : PythonEngine.DefaultPath;
            outcome = await Task.Run(() => RemoteTraining.Train(frame, lease, python), cancel.Token);
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            return; // the web app took the job back
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Training job {Job} failed", lease.JobId);
            outcome = new(false, ex is ArgumentException or InvalidOperationException ? ex.Message : $"Training failed: {ex.Message}", [], 0, 0, false, null);
        }
        finally
        {
            finished = true;
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        cancel.Cancel();
        await renew;
        await client.TrainingCompleteAsync(lease.JobId, outcome, CancellationToken.None);
        log.LogInformation("Training job {Job} {Result}", lease.JobId, outcome.Ok ? "finished" : "failed: " + outcome.Error);
    }
}
