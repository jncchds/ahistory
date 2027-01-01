using System.Text.Json;
using Allm;
using Archive.Ai.Llm;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Archive.Ai;

/// <summary>
/// Every model call the app makes goes through here, and every one of them is recorded.
/// </summary>
/// <remarks>
/// <para>
/// Allm knows how to talk to an endpoint; this knows what a call was for, and what to write down
/// about it. Keeping those apart means the statistics cannot be bypassed by a caller that reaches
/// for a provider directly — there is nothing else to reach for.
/// </para>
/// <para>
/// Recording happens after the call, never around it: <see cref="AiInteractions.Record"/> opens
/// its own connection and writes one row, so a model call is never inside a transaction (P1).
/// </para>
/// </remarks>
public sealed class AiClient(
    LlmProviderFactory factory, AiInteractions interactions, ILogger<AiClient>? logger = null)
{
    private readonly LlmProviderFactory _factory =
        factory ?? throw new ArgumentNullException(nameof(factory));

    private readonly AiInteractions _interactions =
        interactions ?? throw new ArgumentNullException(nameof(interactions));

    private readonly ILogger _log = logger ?? NullLogger<AiClient>.Instance;

    public Task<LlmResponse> ChatAsync(
        AiSettings settings,
        LlmRequest request,
        AiPurpose purpose,
        AiSubject subject = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(request);

        return CallAsync(settings, () => _factory
            .Create(settings, new Recorder(this, settings, purpose, subject))
            .CompleteAsync(request, cancellationToken));
    }

    public async Task<IReadOnlyList<float[]>> EmbedAsync(
        AiSettings settings,
        IReadOnlyList<string> texts,
        AiSubject subject = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(texts);

        var answer = await CallAsync(settings, () => _factory
            .Create(settings, new Recorder(this, settings, AiPurpose.Embed, subject))
            .EmbedAsync(
                new EmbeddingRequest
                {
                    Inputs = texts,
                    Model = settings.EmbeddingModel.Trim(),

                    // The vectors already in people's saves were made from the bare text. With a
                    // prefix the same words land somewhere else, and search would quietly compare
                    // two different spaces.
                    ApplyTaskPrefix = false,
                },
                cancellationToken)).ConfigureAwait(false);

        return answer.Vectors;
    }

    /// <summary>Speech to text with the configured transcription model.</summary>
    public async Task<string> TranscribeAsync(
        AiSettings settings,
        byte[] audio,
        string fileName,
        AiSubject subject = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(audio);

        var answer = await CallAsync(settings, () => _factory
            .Create(settings, new Recorder(this, settings, AiPurpose.Transcribe, subject), forSpeech: true)
            .TranscribeAsync(
                new TranscriptionRequest
                {
                    Audio = audio,
                    FileName = fileName,
                    Model = settings.TranscriptionModel.Trim(),
                },
                cancellationToken)).ConfigureAwait(false);

        return answer.Text;
    }

    /// <summary>
    /// The catalogue behind the Load models button, by name.
    /// </summary>
    /// <remarks>
    /// Failure returns an empty list rather than throwing: this is a convenience on a settings
    /// page, and an endpoint that serves completions but not <c>/models</c> is common enough that
    /// treating it as an error would be wrong. The caller reports what it got.
    /// </remarks>
    public async Task<IReadOnlyList<LlmModelInfo>> ListModelsAsync(
        AiSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            var models = await _factory
                .Create(settings, new Recorder(this, settings, AiPurpose.ListModels, default))
                .ListModelsAsync(cancellationToken).ConfigureAwait(false);

            return [.. models.OrderBy(model => model.Id, StringComparer.OrdinalIgnoreCase)];
        }
        catch (LlmException)
        {
            return [];
        }
    }

    private static async Task<T> CallAsync<T>(AiSettings settings, Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (LlmException ex)
        {
            throw AiCallException.From(ex, settings);
        }
    }

    /// <summary>Writes one call down, with what this app knows about it that Allm does not.</summary>
    private sealed class Recorder(AiClient owner, AiSettings settings, AiPurpose purpose, AiSubject subject)
        : ILlmCallRecorder
    {
        public ValueTask RecordAsync(LlmCallRecord record, CancellationToken cancellationToken = default)
        {
            // Pausing is not a failure, and a call nobody waited for cost nothing anyone can count.
            if (record.Status == LlmCallStatus.Cancelled)
            {
                return ValueTask.CompletedTask;
            }

            try
            {
                owner._interactions.Record(new AiInteraction
                {
                    Purpose = purpose,
                    Provider = settings.Provider,
                    Endpoint = LlmProviderFactory.BaseUrl(settings).ToString(),
                    Model = record.RequestedModel ?? settings.MainModel,
                    SubjectKind = subject.Kind,
                    SubjectId = subject.Id,
                    Attempt = Math.Max(1, record.Attempts),
                    DurationMs = (long)record.Duration.TotalMilliseconds,
                    PromptTokens = record.Usage?.InputTokens,
                    CompletionTokens = record.Usage?.OutputTokens,
                    TotalTokens = record.Usage?.Total,
                    ToolCallCount = record.ToolCallCount,
                    FinishReason = record.FinishReason is { } reason
                        ? JsonNamingPolicy.SnakeCaseLower.ConvertName(reason.ToString())
                        : null,
                    HttpStatus = record.Status == LlmCallStatus.Failed ? record.HttpStatus : null,
                    Failed = record.Status == LlmCallStatus.Failed,
                    FailureKind = record.Status == LlmCallStatus.Failed ? KindOf(record) : null,

                    // What the endpoint was actually sent and actually said. Allm fills these only
                    // when the setting asks for it, and never with an image in them.
                    RequestJson = record.WireRequest ?? record.RequestBody,
                    ResponseJson = record.WireResponse ?? record.ResponseBody,
                });
            }
            catch (Exception ex)
            {
                // Statistics are not worth failing a run over. A call that succeeded and then could
                // not be written down is still a call that succeeded.
                owner._log.LogWarning(ex, "An AI interaction could not be recorded.");
            }

            return ValueTask.CompletedTask;
        }

        /// <summary>
        /// The kind of a failure, in the handful of words the statistics page groups by.
        /// </summary>
        /// <remarks>
        /// Deliberately not the message. A provider's error text can quote the request that caused
        /// it, which would put correspondence into a table that is meant to be safe to look at (P6).
        /// </remarks>
        private static string KindOf(LlmCallRecord record) => record switch
        {
            { HttpStatus: >= 400 and var status } => $"http_{status}",
            { ErrorKind: LlmErrorKind.Unreachable } => "unreachable",
            { ErrorKind: LlmErrorKind.Timeout } => "timeout",
            { ErrorKind: LlmErrorKind.NotSupported } => "not_supported",
            _ => "bad_response",
        };
    }
}

/// <summary>What a call was about, for the statistics row.</summary>
/// <param name="Kind">"session" or "person"; null for a call the settings page made.</param>
public readonly record struct AiSubject(string? Kind, string? Id)
{
    public static AiSubject Session(string id) => new("session", id);

    public static AiSubject Person(string id) => new("person", id);

    public static AiSubject Thread(string id) => new("thread", id);

    public static AiSubject Media(string hash) => new("media", hash);
}
