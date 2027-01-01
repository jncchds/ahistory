using Archive.Ai;
using Archive.Core;
using Archive.Data;
using Archive.Presentation;
using Archive.Sync;
using Archive.Web.Components;
using Archive.Web.Hosting;
using Microsoft.AspNetCore.DataProtection;

namespace Archive.Web;

/// <summary>Builds the web head. Separate from <c>Main</c> so the tests start the real thing.</summary>
public static class WebHead
{
    public static WebApplication Create(
        WebApplicationBuilder builder,
        ArchiveOptions archive,
        ILoggerFactory loggerFactory,
        string settingsDirectory)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);

        // Finds the framework's script when run from a build folder; a published copy carries its own.
        builder.WebHost.UseStaticWebAssets();

        var options = WebOptions.Load(builder.Configuration);
        var services = builder.Services;

        // The factory the head already built, so everything logs to one file with one policy (P6).
        services.AddSingleton(loggerFactory);

        services.AddSingleton(options);
        services.AddArchive(archive, new Database(archive, loggerFactory.CreateLogger<Database>()));
        AddPages(services);

        // Said here rather than left to each store's own default, so that one argument decides
        // where everything goes: a test server must never read this machine's real settings, which
        // could point a model or an account at it.
        services.AddSingleton(new SyncSettingsStore(settingsDirectory, loggerFactory.CreateLogger<SyncSettingsStore>()));
        services.AddSingleton(new AiSettingsStore(settingsDirectory, loggerFactory.CreateLogger<AiSettingsStore>()));

        services.AddSignIn(options);
        services.AddAntiforgery(antiforgery => antiforgery.Cookie.Name = "ahistory.form");

        // Kept beside the other settings, so an update of the container does not sign everyone out.
        services.AddDataProtection()
            .SetApplicationName("ahistory")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(settingsDirectory, "keys")));

        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddCascadingAuthenticationState();

        var app = builder.Build();

        app.UseMiddleware<PageHeaders>();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        // The style sheet and the script, which the sign-in page needs before anyone has signed in.
        // Nothing here is from the archive.
        app.MapStaticAssets().AllowAnonymous();
        app.MapSignIn(options);
        app.MapMediaFiles();

        app.MapRazorComponents<App>().AddInteractiveServerRenderMode(server =>
            server.ContentSecurityFrameAncestorsPolicy = "'none'");

        Directory.CreateDirectory(archive.ResolveMediaDirectory());
        app.Services.GetRequiredService<OpenSave>().Open();

        return app;
    }

    /// <summary>
    /// Pages, by how long they live.
    /// </summary>
    /// <remarks>
    /// Import and Accounts are one per server, because what they show is happening on the server and
    /// carries on when the browser is closed. The rest are one per tab.
    /// </remarks>
    private static void AddPages(IServiceCollection services)
    {
        services.AddSingleton<OpenSave>();
        services.AddSingleton<ImportFolders>();
        services.AddSingleton<SharedThread>();
        services.AddSingleton<IFolderPicker, NoFolderPicker>();

        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<ImportViewModel>(
            provider, provider.GetRequiredService<SharedThread>()));
        services.AddSingleton<ConnectionsViewModel>();
        services.AddSingleton<IAccountFiles>(provider => provider.GetRequiredService<ConnectionsViewModel>());

        services.AddScoped<IUiThread, TabThread>();
        services.AddScoped<AttachmentLookup>();
        services.AddScoped<OverviewViewModel>();
        services.AddScoped<PersonViewModel>();
        services.AddScoped<SearchViewModel>();
        services.AddScoped<PeopleViewModel>();
        services.AddScoped<ThreadsViewModel>();
        services.AddScoped<AiSettingsViewModel>();
        services.AddScoped<AiStatsViewModel>();
        services.AddScoped<DiaryViewModel>();
        services.AddScoped<FactsPanelViewModel>();
    }
}
