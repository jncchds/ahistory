using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Archive.Web.Components;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Archive.Web.Hosting;

/// <summary>The one password in front of everything.</summary>
/// <remarks>
/// One password and no user names, because a save is one person's archive (P5): there is nobody
/// else to be. Every address needs it unless it says otherwise, and only the sign-in page and the
/// style sheets do — a page somebody adds later is private without having to remember to be.
/// </remarks>
public static class SignIn
{
    public const string Path = "/sign-in";

    private const string RateLimit = "sign-in";
    private const string FingerprintClaim = "ahistory.password";

    public static void AddSignIn(this IServiceCollection services, WebOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var fingerprint = Fingerprint(options.Password!);

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(cookie =>
            {
                cookie.LoginPath = Path;
                cookie.Cookie.Name = "ahistory";
                cookie.Cookie.HttpOnly = true;

                // Strict, because the live connection behind the pages is a WebSocket, and a
                // browser will open one to here from any site it is visiting. This keeps the cookie
                // off that request.
                cookie.Cookie.SameSite = SameSiteMode.Strict;

                // Secure whenever the request was. A home network often has no certificate, and a
                // cookie the browser refuses to send back would be a sign-in that never sticks.
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

                cookie.ExpireTimeSpan = TimeSpan.FromDays(30);
                cookie.SlidingExpiration = true;

                // Changing the password signs every device out.
                cookie.Events.OnValidatePrincipal = async context =>
                {
                    if (context.Principal?.FindFirstValue(FingerprintClaim) != fingerprint)
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync().ConfigureAwait(false);
                    }
                };
            });

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(RateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
        });
    }

    public static void MapSignIn(this WebApplication app, WebOptions options)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);

        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(options.Password!));
        var fingerprint = Fingerprint(options.Password!);
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Archive.Web.SignIn");

        app.MapGet(Path, () => new RazorComponentResult<SignInPage>()).AllowAnonymous();

        app.MapPost(Path, async Task<IResult> (HttpContext context, [FromForm] string? password) =>
        {
            // Compared as hashes in constant time, so neither the length nor the first wrong
            // character can be read off how long the answer took.
            var given = SHA256.HashData(Encoding.UTF8.GetBytes(password ?? string.Empty));

            if (!CryptographicOperations.FixedTimeEquals(given, expected))
            {
                log.LogWarning("A sign-in was refused: wrong password.");

                return new RazorComponentResult<SignInPage>(new { Refused = true })
                {
                    StatusCode = StatusCodes.Status401Unauthorized,
                };
            }

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "owner"), new Claim(FingerprintClaim, fingerprint)],
                CookieAuthenticationDefaults.AuthenticationScheme);

            await context.SignInAsync(
                new ClaimsPrincipal(identity),
                new AuthenticationProperties { IsPersistent = true }).ConfigureAwait(false);

            log.LogInformation("Signed in.");

            return Results.LocalRedirect("/");
        }).AllowAnonymous().RequireRateLimiting(RateLimit);

        // A page of its own with a form on it, so that no link anywhere can sign somebody out.
        app.MapGet("/sign-out", () => new RazorComponentResult<SignOutPage>());

        app.MapPost("/sign-out", async (HttpContext context, [FromForm] string? _) =>
        {
            await context.SignOutAsync().ConfigureAwait(false);

            return Results.LocalRedirect(Path);
        });
    }

    /// <summary>
    /// Says which password a cookie was issued for, without saying what it was.
    /// </summary>
    /// <remarks>
    /// It travels inside the encrypted cookie, so this is a second line rather than the first: a
    /// slow hash, so that even a decrypted cookie is not a quick way to test guesses.
    /// </remarks>
    private static string Fingerprint(string password) => Convert.ToHexStringLower(
        Rfc2898DeriveBytes.Pbkdf2(password, "ahistory/web"u8, 210_000, HashAlgorithmName.SHA256, 16));
}
