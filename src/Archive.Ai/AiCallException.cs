using Allm;
using Archive.Ai.Llm;

namespace Archive.Ai;

/// <summary>
/// A model call failed, in words that are safe anywhere.
/// </summary>
/// <remarks>
/// Allm's own exception puts the provider's sentence in its message, which is right for a log of
/// requests and wrong for this app's: a provider's error can quote the request, the request is
/// somebody's correspondence, and every exception here ends up in a log that gets attached to bug
/// reports (P6). So the sentence is carried in <see cref="ProviderWords"/>, for the person looking
/// at the page, and the original is not kept as an inner exception, which a log would print too.
/// </remarks>
public sealed class AiCallException : Exception
{
    public AiCallException()
    {
    }

    public AiCallException(string message)
        : base(message)
    {
    }

    public AiCallException(string message, Exception inner)
        : base(message, inner)
    {
    }

    public LlmErrorKind Kind { get; private init; }

    public int? HttpStatus { get; private init; }

    /// <summary>What the provider said. Shown to the user; never logged.</summary>
    public string? ProviderWords { get; private init; }

    /// <summary>How long to leave the provider alone, when more calls now would only fail as well.</summary>
    public TimeSpan? HoldFor { get; private init; }

    internal static AiCallException From(LlmException failure, AiSettings settings)
    {
        var host = LlmProviderFactory.BaseUrl(settings).Host;

        return new AiCallException(failure.Kind switch
        {
            // Said plainly, because "did not answer" alone sends people looking for a network
            // fault: a local model can take minutes to be read in from a hard drive.
            LlmErrorKind.Timeout =>
                $"{host} did not answer within {Math.Max(1, settings.TimeoutMs / 1000)} seconds. A local model may "
                + "still be loading — from a hard drive that can take minutes. Try again "
                + "shortly, or give it longer under \"Wait for an answer\" on the AI page.",
            LlmErrorKind.Unreachable => $"Could not reach {host}.",
            LlmErrorKind.QuotaExhausted => $"The quota for this key at {host} is spent.",
            LlmErrorKind.NotSupported => $"{host} does not offer this kind of call.",
            _ when failure.HttpStatus is >= 400 and var status => $"The provider returned {status}.",
            _ => "The provider's answer could not be used.",
        })
        {
            Kind = failure.Kind,
            HttpStatus = failure.HttpStatus,
            ProviderWords = failure.ProviderMessage ?? failure.ErrorBody,
            HoldFor = failure.Kind switch
            {
                LlmErrorKind.QuotaExhausted => failure.RetryAfter ?? TimeSpan.FromMinutes(10),
                LlmErrorKind.RateLimited => failure.RetryAfter ?? TimeSpan.FromMinutes(1),
                _ => null,
            },
        };
    }
}
