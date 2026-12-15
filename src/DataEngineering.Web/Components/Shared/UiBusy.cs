namespace DataEngineering.Web.Components.Shared;

/// <summary>Counts long actions in progress on this browser tab, so the layout can show a loading bar.</summary>
public sealed class UiBusy
{
    private int _count;
    public bool Active => _count > 0;
    public event Action? Changed;
    public void Begin() { Interlocked.Increment(ref _count); Changed?.Invoke(); }
    public void End() { if (Interlocked.Decrement(ref _count) < 0) Interlocked.Exchange(ref _count, 0); Changed?.Invoke(); }
}
