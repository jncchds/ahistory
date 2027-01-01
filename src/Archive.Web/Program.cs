using Archive.Data;
using Archive.Logging;
using Archive.Presentation;
using Archive.Sync;
using Archive.Web;
using Serilog.Events;

using var loggerFactory = ArchiveLog.Create(new LogSettings(
    LogSettings.DefaultDirectory,
    MinimumLevel: args.Contains("--verbose") ? LogEventLevel.Debug : LogEventLevel.Information,
    ToConsole: true,
    ConsoleMinimumLevel: LogEventLevel.Information,
    // The framework logs the address of every request, which would be a diary of who was read and
    // when. Its warnings still arrive (P6).
    QuietSources: ["Microsoft.AspNetCore"]));

var log = loggerFactory.CreateLogger("Archive.Web");

ArchiveLog.CatchUnhandled(log);

try
{
    var archive = SaveLocation.Resolve(args);
    var builder = WebApplication.CreateBuilder(args);

    // The same prefix every other setting uses. The plain variables stay too: ASPNETCORE_URLS and
    // its relatives are how a container is told where to listen.
    builder.Configuration.AddEnvironmentVariables("AHISTORY_");

    await using var app = WebHead.Create(builder, archive, loggerFactory, SyncSettingsStore.DefaultDirectory);

    log.LogInformation(
        "ahistory web starting. Save {SavePath}, media {MediaPath}, logs {LogPath}.",
        app.Services.GetRequiredService<Database>().DatabasePath,
        archive.ResolveMediaDirectory(),
        LogSettings.DefaultDirectory);

    await app.RunAsync();

    return 0;
}
catch (Exception ex)
{
    log.LogCritical(ex, "ahistory web failed to start.");

    return 1;
}
