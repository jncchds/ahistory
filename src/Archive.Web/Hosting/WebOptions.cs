using Microsoft.Extensions.Configuration;

namespace Archive.Web.Hosting;

/// <summary>How the web head is reached, from <c>AHISTORY_Web__*</c>.</summary>
public sealed class WebOptions
{
    public const string SectionName = "Web";

    /// <summary>Short enough to type on a phone, long enough that ten guesses a minute get nowhere.</summary>
    public const int MinimumPasswordLength = 10;

    /// <summary>The one password. Required.</summary>
    public string? Password { get; set; }

    /// <summary>A file holding the password, for a Docker secret. Wins over <see cref="Password"/>.</summary>
    public string? PasswordFile { get; set; }

    /// <summary>
    /// The folder exports are put in on the server. Import offers what is inside it and nothing else.
    /// </summary>
    public string? ImportRoot { get; set; }

    /// <summary>
    /// Reads the settings, and refuses to go on without a password.
    /// </summary>
    /// <remarks>
    /// Refused at startup rather than asked for on the first visit: a server waiting for its first
    /// visitor to choose a password belongs to whoever on the network gets there first, and what is
    /// behind it is somebody's whole correspondence.
    /// </remarks>
    public static WebOptions Load(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(SectionName).Get<WebOptions>() ?? new WebOptions();

        if (!string.IsNullOrWhiteSpace(options.PasswordFile))
        {
            if (!File.Exists(options.PasswordFile))
            {
                throw new InvalidOperationException(
                    $"AHISTORY_{SectionName}__{nameof(PasswordFile)} names '{options.PasswordFile}', which does not exist.");
            }

            // An editor ends a file with a newline nobody typed as part of a password.
            options.Password = File.ReadAllText(options.PasswordFile).TrimEnd('\r', '\n');
        }

        if (string.IsNullOrWhiteSpace(options.Password))
        {
            throw new InvalidOperationException(
                $"The web version needs a password. Set AHISTORY_{SectionName}__{nameof(Password)}, "
                + $"or AHISTORY_{SectionName}__{nameof(PasswordFile)} to a file holding it.");
        }

        if (options.Password.Length < MinimumPasswordLength)
        {
            throw new InvalidOperationException(
                $"The web password has to be at least {MinimumPasswordLength} characters long.");
        }

        return options;
    }
}
