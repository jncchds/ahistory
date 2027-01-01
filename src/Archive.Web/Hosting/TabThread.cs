using Archive.Presentation;

namespace Archive.Web.Hosting;

/// <summary>
/// The thread one browser tab is drawn on.
/// </summary>
/// <remarks>
/// Captured when first asked for, which is while the tab's first page is being created and so is on
/// the right thread by construction. Without one — a page built outside a tab — work runs in place.
/// </remarks>
public sealed class TabThread : IUiThread
{
    private readonly SynchronizationContext? _tab = SynchronizationContext.Current;

    public void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (_tab is null || SynchronizationContext.Current == _tab)
        {
            action();
        }
        else
        {
            _tab.Post(_ => action(), null);
        }
    }
}
