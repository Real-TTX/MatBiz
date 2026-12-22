namespace MatBiz.Kernel.Data;

/// <summary>
/// An event waiting in the outbox of a schema (every <see cref="BizDbContext"/> has the table): stored with the change that caused it, in its
/// transaction, delivered by K-07 afterwards. Not a <see cref="BizEntity"/>: no app id, no revision, no audit, no change log.
/// </summary>
internal sealed class OutboxMessage
{
    public long Id { get; set; }

    /// <summary>The id of the event (unique): a handler that gets it twice knows it by this.</summary>
    public Guid EventId { get; set; }

    /// <summary>The type (<c>sample.note.saved</c>).</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>The version of the payload's contract.</summary>
    public int Version { get; set; } = 1;

    /// <summary>The payload as JSON (<c>BizJson.Options</c>), a <c>jsonb</c> column.</summary>
    public string Payload { get; set; } = "{}";

    /// <summary>The company the event happened in.</summary>
    public long? CompanyId { get; set; }

    /// <summary>The person who caused it; null for the system.</summary>
    public long? PersonId { get; set; }

    /// <summary>The correlation id of the call that caused it.</summary>
    public string? CorrelationId { get; set; }

    /// <summary>When it happened (UTC).</summary>
    public DateTime OccurredDate { get; set; }

    /// <summary>When every handler had it (UTC); null while it waits.</summary>
    public DateTime? ProcessedDate { get; set; }

    /// <summary>How often the delivery was tried.</summary>
    public int Attempts { get; set; }

    /// <summary>When the next try is due (UTC); null for now.</summary>
    public DateTime? NextAttemptDate { get; set; }

    /// <summary>The error of the last try.</summary>
    public string? LastError { get; set; }
}
