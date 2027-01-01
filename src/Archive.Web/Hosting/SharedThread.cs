using Archive.Presentation;

namespace Archive.Web.Hosting;

/// <summary>
/// The thread the server-wide pages live on.
/// </summary>
/// <remarks>
/// <para>
/// Most pages belong to one browser tab and run on that tab's own thread. Import and Accounts
/// cannot: an import takes minutes and an account stays connected for as long as the server runs,
/// so both have to outlive the tab that started them and look the same from every device.
/// </para>
/// <para>
/// Their view models were written for one UI thread, so they are given one. Work runs on it in
/// order, one piece at a time, and a tab drawing one of them does it under the same lock — which is
/// what stops a page being drawn halfway through a list being refilled.
/// </para>
/// </remarks>
public sealed class SharedThread(ILogger<SharedThread> log) : SynchronizationContext, IUiThread
{
    private readonly Lock _queueLock = new();
    private readonly Lock _drawing = new();
    private readonly Queue<(SendOrPostCallback Work, object? State)> _queue = new();

    private bool _draining;

    public override SynchronizationContext CreateCopy() => this;

    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);

        lock (_queueLock)
        {
            _queue.Enqueue((d, state));

            if (_draining)
            {
                return;
            }

            _draining = true;
        }

        ThreadPool.QueueUserWorkItem(_ => Drain());
    }

    public void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (Current == this)
        {
            action();
        }
        else
        {
            Post(_ => action(), null);
        }
    }

    /// <summary>Runs work here from a tab's thread, and lets the tab wait for it without blocking.</summary>
    public Task InvokeAsync(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Post(async _ =>
        {
            try
            {
                await work().ConfigureAwait(true);
                done.SetResult();
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        }, null);

        return done.Task;
    }

    /// <inheritdoc cref="InvokeAsync(Func{Task})"/>
    public Task InvokeAsync(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return InvokeAsync(() =>
        {
            work();

            return Task.CompletedTask;
        });
    }

    /// <summary>Reads the shared pages while nothing is changing them.</summary>
    public void Read(Action read)
    {
        ArgumentNullException.ThrowIfNull(read);

        lock (_drawing)
        {
            read();
        }
    }

    private void Drain()
    {
        var previous = Current;
        SetSynchronizationContext(this);

        try
        {
            while (true)
            {
                (SendOrPostCallback Work, object? State) next;

                lock (_queueLock)
                {
                    if (!_queue.TryDequeue(out next))
                    {
                        _draining = false;
                        return;
                    }
                }

                lock (_drawing)
                {
                    try
                    {
                        next.Work(next.State);
                    }
                    catch (Exception ex)
                    {
                        // Nobody is waiting on this one, and an escape here would take the whole
                        // server down with it.
                        log.LogError(ex, "Work on a shared page failed.");
                    }
                }
            }
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }
}
