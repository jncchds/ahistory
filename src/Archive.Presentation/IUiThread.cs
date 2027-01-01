namespace Archive.Presentation;

/// <summary>
/// Gets a change onto the thread that draws the page it changes.
/// </summary>
/// <remarks>
/// View models hear from background work — an import's progress, a finished AI job, a settings
/// change — on whichever thread that happened. The desktop has one UI thread for the whole app;
/// the web has one per open browser tab. This is the only thing a view model needs to know about
/// either.
/// </remarks>
public interface IUiThread
{
    /// <summary>
    /// Runs now when already on the right thread, and as soon as that thread is free otherwise.
    /// </summary>
    /// <remarks>
    /// "Now" matters: switching AI off takes its pages out of the rail in the same step, not a
    /// moment later (P1).
    /// </remarks>
    void Run(Action action);
}

/// <summary>For a page with no window around it, which is how most of the tests use one.</summary>
public sealed class InlineUiThread : IUiThread
{
    public static InlineUiThread Instance { get; } = new();

    public void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        action();
    }
}
