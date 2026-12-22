namespace MatBiz.Contracts.Client;

/// <summary>
/// An answer that carries something that is shown once (a new secret, E-14): the server keeps the answer of a call with an
/// <c>Idempotency-Key</c> for a repeat, and keeps <see cref="ForReplay"/> instead, so the secret never lands in that store. A repeat gets the
/// answer without it.
/// </summary>
public interface IReplayRedacted
{
    /// <summary>The answer as a repeat may get it: without what is shown only once.</summary>
    object ForReplay();
}
