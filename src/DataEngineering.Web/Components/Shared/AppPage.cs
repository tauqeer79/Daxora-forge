using DataEngineering.Application;
using Microsoft.AspNetCore.Components;

namespace DataEngineering.Web.Components.Shared;

/// <summary>Base for pages: one place that turns service errors into a visible message instead of a broken circuit.</summary>
public abstract class AppPage : ComponentBase
{
    protected string? Message { get; set; }
    protected bool MessageIsError { get; set; }
    protected bool Busy { get; set; }
    /// <summary>True once the page's first action (normally its initial load) has finished, so markup can show a loader before and the real content after.</summary>
    protected bool Ready { get; private set; }
    [Inject] protected UiBusy UiBusy { get; set; } = default!;

    protected void Ok(string message) { Message = message; MessageIsError = false; }
    protected void Fail(string message) { Message = message; MessageIsError = true; }
    protected void ClearMessage() => Message = null;

    /// <summary>Runs an action with a busy flag; AppExceptions show their message, anything else a generic one.</summary>
    protected async Task<bool> Run(Func<Task> action, string? success = null)
    {
        Busy = true;
        UiBusy.Begin();
        ClearMessage();
        try
        {
            await action();
            if (success is not null) Ok(success);
            return true;
        }
        catch (AppException ex)
        {
            Fail(ex.Message);
            return false;
        }
        catch (Microsoft.AspNetCore.Components.NavigationException)
        {
            throw;   // a redirect during pre-rendering, not an error
        }
        catch (Exception ex)
        {
            Fail($"Unexpected error: {ex.Message}");
            return false;
        }
        finally
        {
            Busy = false;
            Ready = true;
            UiBusy.End();
        }
    }
}
