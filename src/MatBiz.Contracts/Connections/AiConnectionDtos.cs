namespace MatBiz.Contracts.Connections;

/// <summary>The connection with a language model (MatAi or another service with the API of OpenAI, C-06) for its page; never the key.</summary>
/// <param name="Connected">Whether there is one.</param>
/// <param name="IsFixed">Whether the variables of the environment set it: then nothing can be changed here. Without <paramref name="Connected"/> their address cannot be used.</param>
/// <param name="Address">The address as it was entered; only the host when it is fixed.</param>
/// <param name="HasKey">Whether a key is kept.</param>
/// <param name="Model">The model; null for the one of the service.</param>
/// <param name="Revision">For <see cref="AiConnectionInput.Revision"/>.</param>
public sealed record AiConnectionDto(bool Connected, bool IsFixed, string? Address, bool HasKey, string? Model, long Revision)
{
    /// <summary>The last check of this address; null for none.</summary>
    public ConnectionCheckDto? LastCheck { get; init; }
}

/// <summary>What an administrator enters.</summary>
/// <param name="Address">The address of the API, usually with <c>/v1</c> at its end.</param>
/// <param name="Key">The key; empty keeps the stored one while the address stays on the same server.</param>
/// <param name="Model">The model; empty for the one of the service.</param>
/// <param name="Revision">The revision the form was made with.</param>
public sealed record AiConnectionInput(string? Address, string? Key, string? Model, long? Revision = null)
{
    /// <summary>Keeps the key out of logs.</summary>
    public override string ToString() => nameof(AiConnectionInput);
}
