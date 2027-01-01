using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Archive.Core;
using Archive.Data;
using Archive.Import;
using Archive.Import.Synthetic;
using Archive.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Archive.Web.Tests;

/// <summary>The real web head on a port of its own, over a throwaway save.</summary>
internal sealed class TestServer : IAsyncDisposable
{
    internal const string Password = "a long enough password";

    private readonly WebApplication _app;
    private readonly ILoggerFactory _logs;

    private TestServer(string directory, WebApplication app, ILoggerFactory logs, CapturedLog log)
    {
        Directory = directory;
        _app = app;
        _logs = logs;
        Log = log;
        Address = new Uri(app.Urls.First());
    }

    internal string Directory { get; }

    internal Uri Address { get; }

    internal CapturedLog Log { get; }

    internal T Service<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    internal static async Task<TestServer> StartAsync()
    {
        var directory = NewDirectory();
        var log = new CapturedLog();

        var logs = LoggerFactory.Create(builder => builder.AddProvider(log).SetMinimumLevel(LogLevel.Debug)
            .AddFilter("Microsoft.AspNetCore", LogLevel.Warning));

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebHead).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = "Production",
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Web:Password"] = Password,
            ["Web:ImportRoot"] = directory,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = WebHead.Create(
            builder,
            new ArchiveOptions { DatabasePath = Path.Combine(directory, "archive.db") },
            logs,
            Path.Combine(directory, "settings"));

        await app.StartAsync();

        return new TestServer(directory, app, logs, log);
    }

    internal static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ahistory-tests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);

        return directory;
    }

    /// <summary>Imports an export with one picture and one HTML file in it. Returns their hashes.</summary>
    internal (string Picture, string Page) ImportMedia(bool leaveFiles = false)
    {
        var folder = Path.Combine(Directory, "export");
        System.IO.Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "view.png"), [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6]);
        File.WriteAllText(Path.Combine(folder, "page.html"), "<script>steal()</script>");

        var sam = TelegramAccount.User(5001, "Sam Ruiz");
        var at = DateTimeOffset.FromUnixTimeSeconds(1554221523);

        TelegramExportBuilder.Full()
            .Owner(777001, "Owner", "Synthetic")
            .Chat("Sam Ruiz", "personal_chat", 100, c => c
                .Message(1, at, sam, "the harbour was freezing", m => m.Photo("view.png", 64, 48))
                .Message(2, at, sam, "read this", m => m.File("page.html")))
            .Write(folder);

        Service<ImportRunner>().Run(folder, leaveFiles: leaveFiles);

        var extensions = Service<ArchiveAttachments>()
            .ForMessages([1, 2])
            .ToDictionary(a => a.Extension!, a => a.Hash!);

        return (extensions[".png"], extensions[".html"]);
    }

    /// <summary>A browser with its own cookies, that reports a redirect rather than following it.</summary>
    internal HttpClient Browser() => new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = Address };

    internal async Task<HttpClient> SignedInAsync()
    {
        var browser = Browser();
        using var answer = await SignInAsync(browser, Password);

        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);

        return browser;
    }

    /// <summary>Signs in the way a person does: opens the page, fills in the form, sends it.</summary>
    internal static async Task<HttpResponseMessage> SignInAsync(HttpClient browser, string password)
    {
        var page = await browser.GetStringAsync(new Uri("/sign-in", UriKind.Relative));
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["password"] = password,
        });

        return await browser.PostAsync(new Uri("/sign-in", UriKind.Relative), form);
    }

    public async ValueTask DisposeAsync()
    {
        var connectionString = Service<Database>().ConnectionString;

        await _app.StopAsync();
        await _app.DisposeAsync();
        _logs.Dispose();

        // This save's handles and nobody else's; never ClearAllPools.
        using (var connection = new SqliteConnection(connectionString))
        {
            SqliteConnection.ClearPool(connection);
        }

        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // Temp directory; the OS will reclaim it.
        }
    }

    internal sealed class CapturedLog : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _lines = new();

        internal string Text => string.Join('\n', _lines);

        public ILogger CreateLogger(string categoryName) => new Logger(_lines);

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => lines.Enqueue(formatter(state, exception) + exception);
        }
    }
}
