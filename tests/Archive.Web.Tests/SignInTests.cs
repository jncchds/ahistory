using System.Net;
using Archive.Web.Hosting;
using Microsoft.Extensions.Configuration;

namespace Archive.Web.Tests;

/// <summary>Nothing of the archive reaches anyone who has not given the password.</summary>
public sealed class SignInTests
{
    [Fact]
    public async Task Nothing_but_the_sign_in_page_answers_a_stranger()
    {
        await using var server = await TestServer.StartAsync();
        var (picture, _) = server.ImportMedia();
        using var stranger = server.Browser();

        string[] closed =
        [
            "/", "/import", "/accounts", "/conversations", "/conversations/0123456789abcdef", "/diary", "/search",
            "/people", "/threads", "/ai", "/ai-activity", "/sign-out", "/media/" + picture, "/_blazor/negotiate",
            "/nothing/by/this/name",
        ];

        foreach (var address in closed)
        {
            using var answer = await stranger.GetAsync(new Uri(address, UriKind.Relative));

            Assert.True(
                answer.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Unauthorized,
                $"{address} answered {answer.StatusCode}");

            if (answer.StatusCode == HttpStatusCode.Redirect)
            {
                Assert.Equal("/sign-in", answer.Headers.Location!.AbsolutePath);
            }
        }

        // The live connection is opened with a POST, which a redirect would turn into a page.
        using var negotiate = await stranger.PostAsync(new Uri("/_blazor/negotiate?negotiateVersion=1", UriKind.Relative), null);
        Assert.NotEqual(HttpStatusCode.OK, negotiate.StatusCode);
    }

    [Fact]
    public async Task The_sign_in_page_can_be_drawn_before_signing_in()
    {
        await using var server = await TestServer.StartAsync();
        using var stranger = server.Browser();

        foreach (var address in new[] { "/sign-in", "/app.css", "/theme.js", "/favicon.svg" })
        {
            using var answer = await stranger.GetAsync(new Uri(address, UriKind.Relative));

            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }
    }

    [Fact]
    public async Task The_password_opens_every_page()
    {
        await using var server = await TestServer.StartAsync();
        using var browser = await server.SignedInAsync();

        foreach (var address in new[] { "/", "/import", "/accounts", "/conversations", "/people", "/threads", "/search", "/ai" })
        {
            using var answer = await browser.GetAsync(new Uri(address, UriKind.Relative));

            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Contains("frame-ancestors 'none'", string.Join(' ', answer.Headers.GetValues("Content-Security-Policy")));
        }
    }

    [Fact]
    public async Task A_wrong_password_is_refused_and_guessing_is_slowed()
    {
        await using var server = await TestServer.StartAsync();
        using var browser = server.Browser();

        for (var i = 0; i < 10; i++)
        {
            using var refused = await TestServer.SignInAsync(browser, "not the password");
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        // Even the right one: otherwise the limit would only ever slow down somebody guessing badly.
        using var limited = await TestServer.SignInAsync(browser, TestServer.Password);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task A_form_from_another_site_cannot_sign_anyone_in()
    {
        await using var server = await TestServer.StartAsync();
        using var browser = server.Browser();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["password"] = TestServer.Password });

        using var answer = await browser.PostAsync(new Uri("/sign-in", UriKind.Relative), form);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    public void A_server_without_a_real_password_does_not_start(string? password)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Web:Password"] = password })
            .Build();

        Assert.Throws<InvalidOperationException>(() => WebOptions.Load(configuration));
    }

    [Fact]
    public void The_password_can_come_from_a_file()
    {
        var file = Path.Combine(TestServer.NewDirectory(), "password");
        File.WriteAllText(file, "from a docker secret\r\n");

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Web:PasswordFile"] = file })
            .Build();

        Assert.Equal("from a docker secret", WebOptions.Load(configuration).Password);
    }

    [Fact]
    public async Task Signing_in_and_reading_logs_no_password_and_no_names()
    {
        await using var server = await TestServer.StartAsync();
        server.ImportMedia();
        using var browser = await server.SignedInAsync();
        using var other = server.Browser();
        using var refused = await TestServer.SignInAsync(other, "a wrong guess");

        foreach (var address in new[] { "/conversations", "/people", "/media/" + new string('0', 64) })
        {
            using var answer = await browser.GetAsync(new Uri(address, UriKind.Relative));
        }

        Assert.NotEmpty(server.Log.Text);

        foreach (var secret in new[] { TestServer.Password, "a wrong guess", "harbour", "Sam Ruiz", "/conversations" })
        {
            Assert.DoesNotContain(secret, server.Log.Text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
