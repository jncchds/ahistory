using System.Net;
using System.Text.Json;
using Allm;
using Archive.Ai.Llm;
using LlmProviderKind = Archive.Ai.LlmProviderKind;

namespace Archive.Ai.Tests;

/// <summary>
/// What this app's settings turn into, and what it makes of an answer.
/// </summary>
/// <remarks>
/// How each provider is spoken to is Allm's to test. What is checked here is the part Allm cannot
/// know: which address, which key, which shape, and what may not change under saves that exist.
/// </remarks>
public sealed class ProviderTests
{
    private const string OneWord = """
        {"choices":[{"message":{"content":"ready"},"finish_reason":"stop"}],"system_fingerprint":"fp_7",
         "usage":{"prompt_tokens":7,"completion_tokens":1,"total_tokens":8}}
        """;

    private static AiSettings Settings(
        string endpoint = "http://localhost:1234/v1", LlmProviderKind provider = LlmProviderKind.OpenAiCompatible) => new()
    {
        Enabled = true,
        Provider = provider,
        Endpoint = endpoint,
        MainModel = "test-model",
        EmbeddingModel = "nomic-embed-text",
        TranscriptionModel = "whisper",
        MaxRetries = 0,
        RetryBaseDelayMs = 1,
    };

    private static LlmRequest Ask(params LlmMessage[] messages) => new()
    {
        Model = "test-model",
        Messages = messages.Length > 0 ? messages : [LlmMessage.User("hello")],
    };

    private static AiClient Client(TempSave save, HttpMessageHandler endpoint) =>
        new(new LlmProviderFactory(endpoint), save.Interactions);

    [Theory]
    [InlineData(LlmProviderKind.OpenAiCompatible, "http://localhost:1234/v1/")]
    [InlineData(LlmProviderKind.Ollama, "http://localhost:11434/v1/")]
    [InlineData(LlmProviderKind.OpenAi, "https://api.openai.com/v1/")]
    [InlineData(LlmProviderKind.GoogleAiStudio, "https://generativelanguage.googleapis.com/v1beta/openai/")]
    public void A_blank_endpoint_means_the_familys_own(LlmProviderKind provider, string address) =>
        // Agreements to send text are recorded against these strings: changing one asks again.
        Assert.Equal(address, LlmProviderFactory.BaseUrl(Settings("  ", provider)).ToString());

    [Fact]
    public async Task A_configured_endpoint_wins_over_the_family_default()
    {
        using var save = new TempSave();
        var endpoint = new FakeEndpoint().Answers(OneWord);

        await Client(save, endpoint).ChatAsync(
            Settings("http://192.168.0.9:1234/v1/", LlmProviderKind.OpenAi), Ask(), AiPurpose.Test);

        Assert.Equal("http://192.168.0.9:1234/v1/chat/completions", endpoint.Requests[0].Uri.ToString());
    }

    /// <summary>Saved Ollama addresses end in /v1, and still have to reach Ollama's own API.</summary>
    [Fact]
    public async Task Ollama_is_spoken_to_in_its_own_language()
    {
        using var save = new TempSave();
        var endpoint = new FakeEndpoint().Answers("""
            {"model":"test-model","message":{"role":"assistant","content":"ready"},"done":true,"done_reason":"stop","prompt_eval_count":7,"eval_count":1}
            """);

        var answer = await Client(save, endpoint).ChatAsync(
            Settings("http://box:11434/v1", LlmProviderKind.Ollama), Ask(), AiPurpose.Test);

        Assert.Equal("http://box:11434/api/chat", endpoint.Requests[0].Uri.ToString());
        Assert.Equal("ready", answer.Text);
        Assert.Equal(8, save.Count("SELECT total_tokens FROM ai_interaction;"));
        Assert.Equal("http://box:11434/v1/", save.Text("SELECT endpoint FROM ai_interaction;"));
    }

    /// <summary>
    /// A blank key omits the header rather than sending an empty one.
    /// </summary>
    /// <remarks>
    /// Some local servers reject <c>Authorization: Bearer</c> with nothing after it, which would
    /// make "leave the key empty for a local model" advice that does not work.
    /// </remarks>
    [Theory]
    [InlineData("  ", null)]
    [InlineData("  sk-abc  ", "Bearer sk-abc")]
    public async Task A_key_is_sent_only_when_there_is_one(string key, string? header)
    {
        using var save = new TempSave();
        var endpoint = new FakeEndpoint().Answers(OneWord);
        var settings = Settings();
        settings.ApiKey = key;

        await Client(save, endpoint).ChatAsync(settings, Ask(), AiPurpose.Test);

        Assert.Equal(header, endpoint.Requests[0].Authorization);
    }

    /// <summary>What a run records as the version of the model that wrote its facts (§6.6).</summary>
    [Fact]
    public async Task The_version_the_endpoint_reports_comes_back()
    {
        using var save = new TempSave();

        var answer = await Client(save, new FakeEndpoint().Answers(OneWord)).ChatAsync(Settings(), Ask(), AiPurpose.Test);

        Assert.Equal("fp_7", answer.SystemFingerprint);
    }

    /// <summary>
    /// Texts are embedded as they are, in the order given.
    /// </summary>
    /// <remarks>
    /// This model is one Allm would add a task prefix for. The vectors already in saves have none,
    /// and mixing the two breaks search without an error anywhere.
    /// </remarks>
    [Fact]
    public async Task Embeddings_are_of_the_bare_text_and_come_back_in_order()
    {
        using var save = new TempSave();
        var endpoint = new FakeEndpoint().Answers("""
            {"data":[{"index":1,"embedding":[0.5,0.5]},{"index":0,"embedding":[0.1,0.2]}]}
            """);

        var vectors = await Client(save, endpoint).EmbedAsync(Settings(), ["first", "second"]);

        Assert.Equal([0.1f, 0.5f], vectors.Select(v => v[0]));

        using var sent = JsonDocument.Parse(endpoint.Requests[0].Body);
        Assert.Equal(["first", "second"], sent.RootElement.GetProperty("input").EnumerateArray().Select(t => t.GetString()));
    }

    [Theory]
    [InlineData(LlmProviderKind.OpenAiCompatible)]
    [InlineData(LlmProviderKind.Ollama)]
    public async Task Speech_goes_to_the_transcriptions_address_whatever_the_family(LlmProviderKind provider)
    {
        using var save = new TempSave();
        var endpoint = new FakeEndpoint().Answers("""{"text":"see you thursday"}""");

        var text = await Client(save, endpoint).TranscribeAsync(Settings("http://box/v1", provider), [1, 2], "message.ogg");

        Assert.Equal("see you thursday", text);
        Assert.Equal("http://box/v1/audio/transcriptions", endpoint.Requests[0].Uri.ToString());
        Assert.Contains("message.ogg", endpoint.Requests[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_transient_failure_is_retried_and_a_client_error_is_not()
    {
        using var save = new TempSave();
        var flaky = new FakeEndpoint().Answers("busy", HttpStatusCode.TooManyRequests).Answers(OneWord);
        var settings = Settings();
        settings.MaxRetries = 2;

        await Client(save, flaky).ChatAsync(settings, Ask(), AiPurpose.Test);

        Assert.Equal(2, flaky.Requests.Count);
        Assert.Equal(2, save.Count("SELECT attempt FROM ai_interaction;"));

        var refused = new FakeEndpoint()
            .Answers("""{"error":{"message":"no such model"}}""", HttpStatusCode.BadRequest);

        var failure = await Assert.ThrowsAsync<AiCallException>(
            () => Client(save, refused).ChatAsync(settings, Ask(), AiPurpose.Test));

        Assert.Equal(400, failure.HttpStatus);
        Assert.Contains("no such model", failure.ProviderWords!, StringComparison.Ordinal);
        Assert.Single(refused.Requests);
    }

    /// <summary>A provider's words can quote the request, and a log prints all of an exception (P6).</summary>
    [Fact]
    public async Task What_a_provider_said_is_kept_out_of_anything_a_log_would_print()
    {
        using var save = new TempSave();
        var endpoint = new FakeEndpoint()
            .Answers("""{"error":{"message":"cannot read: meet me in Zanzibar"}}""", HttpStatusCode.BadRequest);

        var failure = await Assert.ThrowsAsync<AiCallException>(
            () => Client(save, endpoint).ChatAsync(Settings(), Ask(), AiPurpose.Test));

        Assert.Contains("Zanzibar", failure.ProviderWords!, StringComparison.Ordinal);
        Assert.DoesNotContain("Zanzibar", failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_is_neither_retried_nor_recorded_as_a_failure()
    {
        using var save = new TempSave();
        var endpoint = new FakeEndpoint().Answers(OneWord);
        var settings = Settings();
        settings.MaxRetries = 5;

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(save, endpoint)
            .ChatAsync(settings, Ask(), AiPurpose.Test, cancellationToken: cancelled.Token));

        Assert.Empty(endpoint.Requests);
        Assert.Equal(0, save.Count("SELECT count(*) FROM ai_interaction;"));
    }

    [Theory]
    [InlineData("""{"object":"list"}""")]
    [InlineData("""{"data":[{"id":"zeta"},{"id":"alpha"},{"nope":true}]}""", "alpha", "zeta")]
    public async Task Models_are_listed_by_name_and_listing_none_is_not_an_error(string body, params string[] names)
    {
        using var save = new TempSave();

        var models = await Client(save, new FakeEndpoint().Answers(body)).ListModelsAsync(Settings());

        Assert.Equal(names, models.Select(m => m.Id));
    }

    /// <summary>
    /// Recording keeps what went over the wire, tool schemas and all, and no picture.
    /// </summary>
    /// <remarks>
    /// Debugging a prompt means seeing what the endpoint was sent. A photo in the statistics table
    /// would be the largest and most private thing in it.
    /// </remarks>
    [Fact]
    public async Task A_recorded_call_holds_the_real_request_without_its_pictures()
    {
        using var save = new TempSave();
        var settings = Settings();
        settings.RecordPromptBodies = true;
        byte[] photo = [0xFF, 0xD8, 0xFF, 1, 2, 3, 4, 5, 6, 7, 8, 9];

        await Client(save, new FakeEndpoint().Answers(OneWord)).ChatAsync(
            settings,
            Ask(LlmMessage.User("The image:", LlmImage.FromBytes(photo))) with
            {
                Tools = [LlmToolDefinition.Create("record_fact", "Record it.", """{"type":"object","properties":{"claim":{"type":"string"}}}""")],
            },
            AiPurpose.Ocr);

        var request = save.Text("SELECT request_json FROM ai_interaction;")!;

        Assert.Contains("\"claim\"", request, StringComparison.Ordinal);
        Assert.Contains("The image:", request, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(photo), request, StringComparison.Ordinal);
        Assert.Contains("fp_7", save.Text("SELECT response_json FROM ai_interaction;")!, StringComparison.Ordinal);
    }

    /// <summary>Never answers: a stand-in for a model still being read in from disk.</summary>
    private sealed class Silent : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);

            throw new InvalidOperationException("Never reached: the delay only ends by cancellation.");
        }
    }

    /// <summary>
    /// A timeout says the model may still be loading, and where to give it longer.
    /// </summary>
    /// <remarks>
    /// A local model on a hard drive can take minutes to answer the first call after it was
    /// unloaded. "Did not answer within the timeout" on its own sends people looking for a network
    /// fault that is not there.
    /// </remarks>
    [Fact]
    public async Task A_timeout_says_the_model_may_still_be_loading()
    {
        using var save = new TempSave();
        var settings = Settings();
        settings.TimeoutMs = 50;

        var failure = await Assert.ThrowsAsync<AiCallException>(
            () => Client(save, new Silent()).ChatAsync(settings, Ask(), AiPurpose.Test));

        Assert.Contains("loading", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Wait for an answer", failure.Message, StringComparison.Ordinal);
        Assert.Equal("timeout", save.Text("SELECT failure_kind FROM ai_interaction;"));
    }
}
