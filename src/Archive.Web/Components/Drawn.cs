using System.ComponentModel;
using Microsoft.AspNetCore.Components;

namespace Archive.Web.Components;

/// <summary>A component that follows something which announces its own changes.</summary>
/// <remarks>
/// The browser half of what a binding does on the desktop. Changes are gathered rather than drawn
/// one by one: loading a page sets a dozen properties, and each drawing crosses the network.
/// </remarks>
public abstract class Drawn : ComponentBase, IDisposable
{
    private readonly List<INotifyPropertyChanged> _followed = [];

    private int _queued;

    protected bool IsGone { get; private set; }

    protected void Follow(INotifyPropertyChanged source)
    {
        ArgumentNullException.ThrowIfNull(source);

        source.PropertyChanged += OnChanged;
        _followed.Add(source);
    }

    /// <summary>Draws again once the work going on now lets go of the thread. Safe from any thread.</summary>
    protected void Redraw()
    {
        if (IsGone || Interlocked.Exchange(ref _queued, 1) == 1)
        {
            return;
        }

        _ = InvokeAsync(async () =>
        {
            await Task.Yield();

            Volatile.Write(ref _queued, 0);

            if (!IsGone)
            {
                StateHasChanged();
            }
        });
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => Redraw();

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        IsGone = true;

        // What is followed can outlive the tab by as long as the server runs.
        foreach (var source in _followed)
        {
            source.PropertyChanged -= OnChanged;
        }

        _followed.Clear();
    }
}
