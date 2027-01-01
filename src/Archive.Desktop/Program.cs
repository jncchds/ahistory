using Archive.Core;
using Archive.Data;
using Archive.Logging;
using Archive.Presentation;
using Archive.Sync;
using Archive.Ui;
using Archive.Ui.Services;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Events;

namespace Archive.Desktop;

/// <summary>
/// The desktop head: build the container, migrate the save, start Avalonia.
/// </summary>
/// <remarks>
/// Deliberately thin. Every view lives in Archive.Ui and every view model in Archive.Presentation,
/// which the web head shares.
/// </remarks>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var loggerFactory = ArchiveLog.Create(new LogSettings(
            LogSettings.DefaultDirectory,
            MinimumLevel: args.Contains("--verbose") ? LogEventLevel.Debug : LogEventLevel.Information));

        var log = loggerFactory.CreateLogger("Archive.Desktop");

        // A desktop app has no console anyone is watching, so a crash without this is a window
        // that vanishes and a user with nothing to report.
        ArchiveLog.CatchUnhandled(log);

        try
        {
            var options = SaveLocation.Resolve(args);

            // Migrating before the window opens means a schema problem is a message in the log
            // rather than a half-drawn window bound to tables that do not exist.
            var database = new Database(options, loggerFactory.CreateLogger<Database>());

            // The resolved path, not the raw argument: a relative path in the log is a path
            // nobody can find again.
            log.LogInformation(
                "ahistory starting. Save {SavePath}, media {MediaPath}, logs {LogPath}.",
                database.DatabasePath, options.ResolveMediaDirectory(), LogSettings.DefaultDirectory);

            // Inspected rather than migrated outright: a save made by an older version is carried
            // forward only if someone says so, and the only way to ask is to have a window. So the
            // question is handed to the UI and the app starts either way.
            var status = database.Inspect();

            if (status.CanUpgrade)
            {
                log.LogInformation(
                    "The save is behind by {Count} migration(s); asking before upgrading.",
                    status.Pending.Count);

                App.PendingUpgrade = new UpgradeViewModel(
                    database,
                    status.Pending,
                    SaveLocation.BackupPathFor(database.DatabasePath, status.Pending),
                    loggerFactory.CreateLogger<UpgradeViewModel>());
            }
            else
            {
                // Creates a new save, or refuses one this build cannot open, with the reason.
                database.Migrate();
            }

            Directory.CreateDirectory(options.ResolveMediaDirectory());

            App.Services = BuildContainer(options, database, loggerFactory);

            StartWatchingFolders(App.Services, log);
            AiStartup.Start(App.Services, log);

            var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

            log.LogInformation("ahistory exiting with code {ExitCode}.", exitCode);

            return exitCode;
        }
        catch (Exception ex)
        {
            log.LogCritical(ex, "ahistory failed to start.");
            Console.Error.WriteLine($"ahistory failed to start: {ex.Message}");
            Console.Error.WriteLine($"Details in {LogSettings.DefaultDirectory}");

            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    private static ServiceProvider BuildContainer(
        ArchiveOptions options, Database database, ILoggerFactory loggerFactory)
    {
        var services = new ServiceCollection();

        // The factory the head already built, so everything logs to one file with one policy.
        services.AddSingleton(loggerFactory);
        services.AddLogging();

        services.AddArchive(options, database);
        services.AddSingleton<IFolderPicker, StorageFolderPicker>();

        // Only here: the conversation pages take it when it exists, and in a browser the page
        // itself shows the file.
        services.AddSingleton<IFileOpener, SystemFileOpener>();
        services.AddSingleton<MessageAttachments>();
        services.AddSingleton<IAccountFiles>(provider => provider.GetRequiredService<ConnectionsViewModel>());
        services.AddSingleton<IUiThread, AvaloniaUiThread>();

        // Pages are singletons: they hold the reader's place — which conversation is open, how
        // far back they have scrolled — and navigating away and back should not discard it.
        //
        // Each is also registered as a ViewModelBase, which is how the window receives them: it
        // takes a collection rather than a list of named pages, so a feature can contribute one
        // without the window being able to depend on that feature existing.
        AddPage<OverviewViewModel>(services);
        AddPage<ImportViewModel>(services);
        AddPage<PersonViewModel>(services);
        AddPage<SearchViewModel>(services);
        AddPage<PeopleViewModel>(services);
        AddPage<ThreadsViewModel>(services);
        AddPage<ConnectionsViewModel>(services);
        AddPage<AiSettingsViewModel>(services);
        AddPage<AiStatsViewModel>(services);
        AddPage<DiaryViewModel>(services);

        // Not a page: the panel beside a conversation. Registered so the conversation page can
        // take it, and simply absent from a build without the AI layer.
        services.AddSingleton<FactsPanelViewModel>();

        services.AddSingleton<MainWindowViewModel>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Starts re-reading watched folders, if any have been named.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Composition again, and the reason the head is allowed to know this exists. The first pass
    /// runs as the window opens, which is what catches up on the exports that landed while the app
    /// was closed — the watcher lives and dies with the app, exactly like the AI runner, and
    /// nothing here reads the archive while it is shut.
    /// </para>
    /// <para>
    /// Every other page counts something out of the archive, so a folder that brought messages in
    /// has made all of them stale.
    /// </para>
    /// </remarks>
    private static void StartWatchingFolders(IServiceProvider services, ILogger log)
    {
        var watcher = services.GetRequiredService<FolderWatcher>();
        var window = services.GetRequiredService<MainWindowViewModel>();

        // Reading an account changes the archive the same way an import does, and every other page
        // counts something out of it.
        services.GetRequiredService<ConnectionsViewModel>().Imported += window.ReloadAsync;

        watcher.Checked += check =>
        {
            if (check.Outcome != FolderCheckOutcome.Imported)
            {
                return;
            }

            Avalonia.Threading.Dispatcher.UIThread.Post(async () => await window.ReloadAsync());
        };

        // Started with or without folders, so the first one added is watched from that moment rather
        // than from the next launch.
        log.LogInformation("Watching {Count} folder(s) for new exports.", watcher.Folders.Count);

        watcher.Start();
    }

    /// <summary>Registers a page once, and again under the base type the window asks for.</summary>
    private static void AddPage<TPage>(IServiceCollection services)
        where TPage : ViewModelBase
    {
        services.AddSingleton<TPage>();
        services.AddSingleton<ViewModelBase>(provider => provider.GetRequiredService<TPage>());
    }
}
