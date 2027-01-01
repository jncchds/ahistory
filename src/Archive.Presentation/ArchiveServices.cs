using Archive.Ai;
using Archive.Core;
using Archive.Data;
using Archive.Import;
using Archive.Media;
using Archive.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Archive.Presentation;

/// <summary>Everything a page needs behind it, registered the same way by every head.</summary>
public static class ArchiveServices
{
    /// <summary>
    /// Registers one open save and the two optional layers on top of it.
    /// </summary>
    /// <remarks>
    /// Not the pages themselves: how long a page lives is the one thing the heads disagree about.
    /// The desktop keeps one of each for as long as it runs; the web head keeps one per browser
    /// tab, so a phone and a laptop can be reading two different conversations.
    /// </remarks>
    public static IServiceCollection AddArchive(
        this IServiceCollection services, ArchiveOptions options, Database database)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(database);

        services.AddSingleton(options);
        services.AddSingleton(database);

        // One store for everything that reads a file, which also finds the ones an import was told
        // to leave in its folder (D40). Where a folder is now is per machine, like sync.json.
        services.AddSingleton(provider => new MediaFolders(provider.GetRequiredService<SyncSettingsStore>().Directory));
        services.AddSingleton(provider => new ExternalMedia(
            new FileSystemMediaStore(options), database, provider.GetRequiredService<MediaFolders>()));
        services.AddSingleton<IMediaStore>(provider => provider.GetRequiredService<ExternalMedia>());
        services.AddSingleton<ArchiveQueries>();
        services.AddSingleton<IdentityMerger>();
        services.AddSingleton<MergeSuggestions>();
        services.AddSingleton<PersonConversation>();
        services.AddSingleton<ArchiveSearch>();
        services.AddSingleton<ArchiveAttachments>();
        services.AddSingleton<ImportRunner>();

        // Keeping the archive current. The settings are per machine (a watched folder is a path on
        // this one, which P7 keeps out of the save); which chats a connected account contributes
        // is per save, and lives in the save.
        services.AddSingleton<SyncSettingsStore>();

        // The seam that decides whether anything is contacted: with the connector switched off the
        // page never calls this, so no client of any platform's is ever constructed.
        services.AddSingleton<IAccountConnectionFactory>(provider =>
            new Archive.Sync.Telegram.TelegramSource.Factory(provider.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton(provider => new FolderWatcher(
            provider.GetRequiredService<ImportRunner>(),
            provider.GetRequiredService<SyncSettingsStore>(),
            database.DatabasePath,
            provider.GetRequiredService<ILogger<FolderWatcher>>()));

        // The optional half. Removing this line and the project reference leaves an app that
        // still builds and still opens every archive, which is AGENTS.md P1 as something a person
        // can check rather than something a document asserts.
        services.AddAi();

        return services;
    }
}
