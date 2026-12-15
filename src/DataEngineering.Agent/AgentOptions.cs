namespace DataEngineering.Runtime;

public sealed class AgentOptions
{
    /// <summary>Base URL of the web app. HTTPS is required unless the host is localhost.</summary>
    public string ControlPlaneUrl { get; set; } = "";

    /// <summary>Token shown once when the agent was registered (Admin › Runtime Settings).</summary>
    public string Token { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>Scratch folder for downloaded source files; cleaned after each run.</summary>
    public string WorkPath { get; set; } = "work";

    /// <summary>Root for file destinations (CSV export folders).</summary>
    public string OutputRoot { get; set; } = "output";

    public int PollSeconds { get; set; } = 5;

    /// <summary>Pipelines this agent runs at the same time. Runtime Settings › Max concurrency caps the total across all agents.</summary>
    public int MaxParallelRuns { get; set; } = 4;

    /// <summary>Python 3.10+ (with pandas) for Python steps; blank: "python" on Windows, "python3" elsewhere.</summary>
    public string PythonPath { get; set; } = "";

    /// <summary>
    /// Train Data IQ models (AutoML and retraining) sent by the web app, one at a time, alongside pipeline runs. Turn off on agents
    /// that should only run pipelines.
    /// </summary>
    public bool Training { get; set; } = true;

    public IEnumerable<string> Validate()
    {
        if (!Uri.TryCreate(ControlPlaneUrl, UriKind.Absolute, out var u))
            yield return "Agent:ControlPlaneUrl must be an absolute URL.";
        else if (u.Scheme != "https" && !u.IsLoopback)
            yield return "Agent:ControlPlaneUrl must use https (connection secrets travel in run leases). http is allowed only for localhost.";
        if (!Token.StartsWith("deagent_")) yield return "Agent:Token is missing. Register the agent in Admin › Runtime Settings and paste its token.";
        if (PollSeconds is < 1 or > 300) yield return "Agent:PollSeconds must be between 1 and 300.";
        if (MaxParallelRuns is < 1 or > 32) yield return "Agent:MaxParallelRuns must be between 1 and 32.";
    }
}
