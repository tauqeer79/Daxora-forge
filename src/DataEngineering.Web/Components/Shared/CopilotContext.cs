using DataEngineering.Application.Platform;

namespace DataEngineering.Web.Components.Shared;

public sealed record CopilotMessage(bool Mine, string Text, IReadOnlyList<CopilotAction> Actions, bool FromAi = false);

/// <summary>
/// What the copilot panel knows about the open page on this browser tab: the route, and, when the pipeline designer is
/// open, the pipeline and a handler that drafts a step into it. The panel lives in the layout, so pages register here.
/// </summary>
public sealed class CopilotContext
{
    private object? _owner;
    public CopilotPage Page { get; private set; } = new("/");
    /// <summary>Carries out a page action (a step drafted in the designer, an experiment set up on Experiments…) and says what happened.</summary>
    public Func<string, Task<string>>? Handler { get; private set; }
    /// <summary>A page that can answer questions from its own data (the Flow: lineage, run history) gets the first look at what is typed; null means it was not about the page.</summary>
    public Func<string, Task<string?>>? QuestionHandler { get; private set; }
    public List<CopilotMessage> History { get; } = [];
    public event Action? Changed;

    /// <summary>A page announces itself (the designer passes its pipeline and a step handler; Experiments its dataset and an action handler).</summary>
    public void SetPage(object owner, CopilotPage page, Func<string, Task<string>>? handler = null, Func<string, Task<string?>>? questionHandler = null)
    {
        _owner = owner; Page = page; Handler = handler; QuestionHandler = questionHandler;
        Changed?.Invoke();
    }

    /// <summary>The layout saw a navigation: only the route is known until the page registers.</summary>
    public void SetRoute(string route)
    {
        if (_owner is not null && Page.Route == route) return;
        _owner = null; Page = new(route); Handler = null; QuestionHandler = null;
        Changed?.Invoke();
    }

    public void Release(object owner)
    {
        if (!ReferenceEquals(_owner, owner)) return;
        _owner = null; Page = new(Page.Route); Handler = null; QuestionHandler = null;
        Changed?.Invoke();
    }

    /// <summary>A page asks the panel to open, with a command prefilled (send = true sends it at once).</summary>
    public event Action<string?, bool>? OpenRequested;
    public void Open(string? command = null, bool send = false) => OpenRequested?.Invoke(command, send);

    public void Add(CopilotMessage m) { History.Add(m); if (History.Count > 40) History.RemoveAt(0); Changed?.Invoke(); }
    public void Clear() { History.Clear(); Changed?.Invoke(); }
}
