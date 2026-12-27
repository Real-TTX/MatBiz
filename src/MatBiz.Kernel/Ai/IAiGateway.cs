namespace MatBiz.Kernel.Ai;

/// <summary>
/// The way to a language model (C-06): the service the installation is connected with (capability <c>ai.openai</c>: MatAi or another one that speaks the API of
/// OpenAI). The host brings it; without one nothing is available. No module sees the address, the key or MatPlatform. What comes back is a text of a stranger:
/// whoever asks checks it.
/// </summary>
public interface IAiGateway
{
    /// <summary>Whether the installation is connected with a service. Asks nobody outside.</summary>
    Task<bool> IsAvailableAsync(CancellationToken ct = default);

    /// <summary>With what it is connected, without the key; null for nothing. Asks nobody outside.</summary>
    Task<AiService?> ServiceAsync(CancellationToken ct = default);

    /// <summary>
    /// Whether the environment decides, so that nobody can change anything on a page: also when its address cannot be used and there is no <see cref="ServiceAsync"/>.
    /// </summary>
    Task<bool> IsFixedAsync(CancellationToken ct = default);

    /// <summary>Asks once and waits for the whole answer.</summary>
    /// <exception cref="AiException">It did not work, whatever the reason; it says which kind of trouble, never what the other side wrote.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> ended the waiting.</exception>
    Task<AiResponse> CompleteAsync(AiRequest request, CancellationToken ct = default);
}

/// <summary>The service an installation is connected with.</summary>
/// <param name="Host">Host and port of its address, for a sentence.</param>
/// <param name="Model">The model that is asked when nobody names another.</param>
/// <param name="IsFixed">Whether the environment sets it, so that nobody can change it on a page.</param>
public sealed record AiService(string Host, string Model, bool IsFixed = false);

/// <summary>One question.</summary>
/// <param name="System">What the model is to do. Only this has instructions; what comes from people or files is a message.</param>
/// <param name="Messages">What it works on, in order.</param>
public sealed record AiRequest(string System, IReadOnlyList<AiMessage> Messages)
{
    /// <summary>The virtual models of MatAi: the one of the connection, and one that sees pictures.</summary>
    public const string DefaultModel = "default";

    /// <summary>The virtual model that sees pictures.</summary>
    public const string VisionModel = "vision";

    /// <summary>The model; null for the one of the connection.</summary>
    public string? Model { get; init; }

    /// <summary>The most tokens of the answer.</summary>
    public int MaxTokens { get; init; } = 1000;

    /// <summary>How long it may take in all.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Whether the answer is to be a JSON object.</summary>
    public bool Json { get; init; }

    /// <summary>What it is for, for the statistics of MatAi (header <c>X-MatAi-Tags</c>): letters, digits and dashes.</summary>
    public string? Tag { get; init; }
}

/// <summary>What the model works on.</summary>
/// <param name="Text">The text.</param>
/// <param name="Images">Pictures that go with it.</param>
public sealed record AiMessage(string Text, IReadOnlyList<AiImage>? Images = null);

/// <summary>A picture.</summary>
/// <param name="ContentType"><c>image/jpeg</c> or <c>image/png</c>.</param>
/// <param name="Content">Its bytes.</param>
public sealed record AiImage(string ContentType, ReadOnlyMemory<byte> Content);

/// <summary>The answer of the model.</summary>
/// <param name="Text">What it wrote, as it came: never trust it.</param>
/// <param name="Model">The model that answered, else the one that was asked.</param>
/// <param name="TokensIn">What the question used; 0 when the service does not say.</param>
/// <param name="TokensOut">What the answer used; 0 when the service does not say.</param>
public sealed record AiResponse(string Text, string Model, int TokensIn, int TokensOut)
{
    /// <summary>Whether the answer was cut at <see cref="AiRequest.MaxTokens"/>; then it may even be empty.</summary>
    public bool Truncated { get; init; }
}

/// <summary>Why there is no answer.</summary>
public enum AiProblem
{
    /// <summary>The installation is connected with no service.</summary>
    NotConnected,

    /// <summary>Nobody answered, or not in time.</summary>
    Unreachable,

    /// <summary>The certificate of the service is not trusted.</summary>
    Certificate,

    /// <summary>The key is wrong or may not do this.</summary>
    Refused,

    /// <summary>The service was asked too often.</summary>
    TooMany,

    /// <summary>The service has a problem of its own.</summary>
    Busy,

    /// <summary>What answered is no such service, or what it said cannot be used.</summary>
    Unusable,
}

/// <summary>There is no answer.</summary>
/// <param name="problem">Why.</param>
public sealed class AiException(AiProblem problem) : Exception("The language model gave no answer: " + problem)
{
    /// <summary>Why.</summary>
    public AiProblem Problem { get; } = problem;
}

/// <summary>The <see cref="IAiGateway"/> of an application that brings none.</summary>
internal sealed class NoAiGateway : IAiGateway
{
    public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(false);

    public Task<AiService?> ServiceAsync(CancellationToken ct = default) => Task.FromResult<AiService?>(null);

    public Task<bool> IsFixedAsync(CancellationToken ct = default) => Task.FromResult(false);

    public Task<AiResponse> CompleteAsync(AiRequest request, CancellationToken ct = default) => throw new AiException(AiProblem.NotConnected);
}
