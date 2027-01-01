using Archive.Data;
using Archive.Presentation;
using Archive.Sync;

namespace Archive.Web.Hosting;

/// <summary>
/// The save this server has open, and the work that runs beside it.
/// </summary>
/// <remarks>
/// A save made by an older version is not opened until someone says so, exactly as on the desktop:
/// every page is replaced by the question, and nothing is started in the background, because
/// everything there reads tables that are not in their final shape yet.
/// </remarks>
public sealed class OpenSave(IServiceProvider services, ILogger<OpenSave> log)
{
    /// <summary>The question to ask first, or null when the save is ready.</summary>
    public UpgradeViewModel? Upgrade { get; private set; }

    public bool IsReady => Upgrade is null;

    /// <summary>
    /// Raised when something other than the page being looked at changed the archive: an import on
    /// another device, a watched folder, a connected account.
    /// </summary>
    public event Action? Changed;

    /// <summary>Raised once an upgrade has been done and the archive can be read.</summary>
    public event Action? Opened;

    /// <summary>Creates or checks the save, and starts the background work if it is usable now.</summary>
    public void Open()
    {
        var database = services.GetRequiredService<Database>();
        var status = database.Inspect();

        if (status.CanUpgrade)
        {
            log.LogInformation(
                "The save is behind by {Count} migration(s); asking before upgrading.", status.Pending.Count);

            var upgrade = new UpgradeViewModel(
                database,
                status.Pending,
                SaveLocation.BackupPathFor(database.DatabasePath, status.Pending),
                services.GetRequiredService<ILogger<UpgradeViewModel>>());

            upgrade.Completed += (_, _) =>
            {
                Upgrade = null;
                StartBackgroundWork();
                Opened?.Invoke();
            };

            Upgrade = upgrade;

            return;
        }

        // Creates a new save, or refuses one this build cannot open, with the reason.
        database.Migrate();
        StartBackgroundWork();
    }

    private void StartBackgroundWork()
    {
        var shared = services.GetRequiredService<SharedThread>();
        var watcher = services.GetRequiredService<FolderWatcher>();
        var import = services.GetRequiredService<ImportViewModel>();
        var accounts = services.GetRequiredService<ConnectionsViewModel>();

        import.Imported += Announce;
        accounts.Imported += Announce;

        watcher.Checked += check =>
        {
            if (check.Outcome == FolderCheckOutcome.Imported)
            {
                Changed?.Invoke();
            }
        };

        // Started with or without folders, so the first one added is watched from that moment.
        watcher.Start();

        AiStartup.Start(services, log);

        // A server restarts by itself — an update, a power cut — and nobody is there to press the
        // button again. Only when both switches are on: reading the account at all, and keeping at
        // it. With no stored session this stops at asking for a phone number.
        if (accounts.IsEnabled && accounts.KeepReading)
        {
            _ = shared.InvokeAsync(() => accounts.SignInCommand.ExecuteAsync(null));
        }
    }

    private Task Announce()
    {
        Changed?.Invoke();

        return Task.CompletedTask;
    }
}
