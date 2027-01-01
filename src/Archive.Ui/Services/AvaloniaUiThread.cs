using Archive.Presentation;
using Avalonia.Threading;

namespace Archive.Ui.Services;

/// <summary>The desktop's one UI thread.</summary>
public sealed class AvaloniaUiThread : IUiThread
{
    public void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }
}
