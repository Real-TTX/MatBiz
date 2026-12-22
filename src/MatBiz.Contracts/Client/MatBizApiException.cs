using System.Text.Json;

namespace MatBiz.Contracts.Client;

/// <summary>
/// The client API said no (<see cref="MatBizClient"/>): the status, the fixed code (<see cref="ApiCodes"/>), the sentence in the person's language,
/// the field of the input and, for <c>409 conflict</c>, the record as it is stored now.
/// </summary>
public sealed class MatBizApiException : Exception
{
    /// <param name="status">The HTTP status.</param>
    /// <param name="code">The fixed, English code; <c>http_&lt;status&gt;</c> when the answer had none.</param>
    /// <param name="message">The sentence for people.</param>
    /// <param name="field">The field of the input; null for the whole.</param>
    /// <param name="current">The record as it is stored now (<c>409 conflict</c>); null otherwise.</param>
    public MatBizApiException(int status, string code, string message, string? field = null, JsonElement? current = null)
        : base(message)
    {
        Status = status;
        Code = code;
        Field = field;
        Current = current;
    }

    /// <summary>The HTTP status.</summary>
    public int Status { get; }

    /// <summary>The fixed, English code.</summary>
    public string Code { get; }

    /// <summary>The field of the input; null for the whole.</summary>
    public string? Field { get; }

    /// <summary>The record as it is stored now (<c>409 conflict</c>); null otherwise.</summary>
    public JsonElement? Current { get; }
}
