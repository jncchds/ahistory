using Allm;
using Allm.Http;

namespace Archive.Ai.Llm;

/// <summary>
/// Turns the settings into an Allm client, and nothing else.
/// </summary>
/// <remarks>
/// Every wire format, timeout, retry and provider quirk is Allm's (decisions.md D38). No provider
/// code belongs here: what is missing is added to Allm, where the sibling apps get it too.
/// </remarks>
/// <param name="handler">A transport to use instead of the network. Only tests pass this.</param>
public sealed class LlmProviderFactory(HttpMessageHandler? handler = null)
{
    // Kept for as long as the app runs, so a parameter an endpoint refused once is not offered to
    // it half a million times, and a spent quota stops the calls rather than each one finding out.
    private readonly ParamMemory _refused = new();
    private readonly QuotaGate _quota = new();

    /// <summary>
    /// Where the calls go, defaults filled in: scheme, host and path.
    /// </summary>
    /// <remarks>
    /// Without the query string, where some gateways carry a key. It is what the user is shown
    /// before agreeing to anything and what that agreement is recorded against, so its form must
    /// not change: every agreement already given would be asked for again.
    /// </remarks>
    public static Uri BaseUrl(AiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var configured = new Uri(string.IsNullOrWhiteSpace(settings.Endpoint)
            ? settings.Provider switch
            {
                LlmProviderKind.OpenAi => "https://api.openai.com/v1",
                LlmProviderKind.Ollama => "http://localhost:11434/v1",
                LlmProviderKind.GoogleAiStudio => "https://generativelanguage.googleapis.com/v1beta/openai",
                _ => "http://localhost:1234/v1",
            }
            : settings.Endpoint.Trim());

        return new Uri(configured.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
    }

    /// <param name="recorder">Told about the call once it is over, however it ended.</param>
    /// <param name="forSpeech">
    /// Transcription is one endpoint of the OpenAI shape. Allm offers it for the servers that are
    /// known to have it; asking the others through the same shape keeps a server that has since
    /// learned it working.
    /// </param>
    public LlmClient Create(AiSettings settings, ILlmCallRecorder? recorder = null, bool forSpeech = false)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var retries = Math.Max(0, settings.MaxRetries);

        return AllmFactory.Create(
            new LlmEndpoint
            {
                Kind = settings.Provider switch
                {
                    LlmProviderKind.OpenAi => Allm.LlmProviderKind.OpenAi,
                    LlmProviderKind.Ollama when !forSpeech => Allm.LlmProviderKind.Ollama,
                    // Google's OpenAI layer rather than its own API: it is the address already in
                    // people's settings, and what their stored vectors were made through.
                    LlmProviderKind.GoogleAiStudio when !forSpeech => Allm.LlmProviderKind.GeminiOpenAi,
                    _ => Allm.LlmProviderKind.OpenAiCompatible,
                },
                BaseUrl = BaseUrl(settings),
                ApiKey = settings.ApiKey.Trim(),
                Timeout = TimeSpan.FromMilliseconds(settings.TimeoutMs > 0 ? settings.TimeoutMs : 120_000),
                MaxRetries = retries,
                MaxRateLimitRetries = retries,
                RetryBaseDelay = TimeSpan.FromMilliseconds(Math.Max(0, settings.RetryBaseDelayMs)),
                RecordBodies = settings.RecordPromptBodies,
            },
            new AllmClientOptions
            {
                Handler = handler,
                Recorder = recorder,
                ParamMemory = _refused,
                QuotaGate = _quota,

                // A number nobody counted would be added up as though somebody had.
                EstimateMissingUsage = false,
            });
    }
}
