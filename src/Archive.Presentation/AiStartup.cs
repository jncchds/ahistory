using Archive.Ai;
using Archive.Ai.Jobs;
using Archive.Ai.Llm;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Archive.Presentation;

/// <summary>What a head does about AI when it opens a save.</summary>
public static class AiStartup
{
    /// <summary>
    /// Looks for work and starts on it, if the user has switched AI on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Composition, which is the head's job and the reason it is allowed to know AI exists at all
    /// (decisions.md D31). Nothing in the UI asks for this; work is enqueued by invalidation, and
    /// opening a save is one of the things that can have invalidated some.
    /// </para>
    /// <para>
    /// An import is another, so the runner is told about those too. Without it, everything
    /// imported today would sit unread until the app was next restarted.
    /// </para>
    /// </remarks>
    public static void Start(IServiceProvider services, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(log);

        var state = services.GetRequiredService<AiState>();
        var work = services.GetRequiredService<AiWork>();
        var runner = services.GetRequiredService<AiRunner>();
        var factory = services.GetRequiredService<ILlmProviderFactory>();

        // Wired whether or not AI is on right now, and each asks at the moment it runs: the user
        // can switch AI on halfway through a session, and what they imported before that should
        // not wait for a restart to be read.
        services.GetRequiredService<ImportViewModel>().Imported += () =>
        {
            if (state.Current.Enabled)
            {
                work.PlanSegmentation();
            }

            return Task.CompletedTask;
        };

        state.Changed += (_, _) =>
        {
            if (!state.Current.Enabled)
            {
                return;
            }

            work.PlanSegmentation();

            // A settings change is one of the invalidations §11.1 lists — a new embedding model, a
            // vision model switched on — so what it made out of date is queued now, not at the next
            // restart. Off the UI thread: it is a pass over the archive.
            if (AiConsent.CoversExtraction(state.Current, factory))
            {
                _ = Task.Run(work.PlanAll);
            }
        };

        // Segmentation needs nobody's permission. Everything that sends text to a model does, so
        // it is queued on its own only for an endpoint the user has already said yes to
        // (ai-plan.md §11.2). Until then the activity page's Start button is where it begins.
        runner.Replan = () => AiConsent.CoversExtraction(state.Current, factory) ? work.PlanAll() : 0;

        if (!state.Current.Enabled)
        {
            return;
        }

        var queued = work.PlanSegmentation();

        log.LogInformation("AI is on; {Queued} job(s) queued at startup.", queued);

        runner.Start();
    }
}
