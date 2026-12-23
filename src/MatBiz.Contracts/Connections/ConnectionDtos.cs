namespace MatBiz.Contracts.Connections;

/// <summary>How a connection stands on its card (the colour of the pill).</summary>
public enum ConnectionState
{
    /// <summary>Could be connected, is not.</summary>
    NotConnected = 0,

    /// <summary>Has to be set up first (a server of one's own, a drive).</summary>
    NotSetUp = 1,

    /// <summary>Connected and working as far as MatBiz knows.</summary>
    Connected = 2,

    /// <summary>Was connected, needs somebody: lost, switched off on the other side, not reachable at the last check.</summary>
    Problem = 3,
}

/// <summary>A line of a card: an icon of the MatUi sprite and a text that is already in the language of the reader.</summary>
/// <param name="Icon">The name of the icon (<c>clock</c>).</param>
/// <param name="Text">The text.</param>
public sealed record ConnectionFactDto(string Icon, string Text);

/// <summary>A connection on the page "Verbindungen" (C-04), described by its <c>IConnectionCard</c>.</summary>
/// <param name="Id">The id of the connection (<c>matcloud</c>).</param>
/// <param name="TitleKey">The text key of its name.</param>
/// <param name="TextKey">The text key of one line: what it is for.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="State">How it stands.</param>
/// <param name="StateText">The state in words, in the language of the reader (the pill).</param>
/// <param name="Href">The page of the connection.</param>
/// <param name="ActionKey">The text key of the button that leads there (<c>connections.Open</c>, <c>connections.MatCloud.Connect</c>).</param>
public sealed record ConnectionCardDto(
    string Id,
    string TitleKey,
    string TextKey,
    string Icon,
    ConnectionState State,
    string StateText,
    string Href,
    string ActionKey)
{
    /// <summary>The most facts a card shows; the page leaves out the rest.</summary>
    public const int MaxFacts = 4;

    /// <summary>The most rows a card shows; the others are on the page of the connection.</summary>
    public const int MaxRows = 3;

    /// <summary>The most days a card shows.</summary>
    public const int MaxDays = 7;

    /// <summary>The room it takes (C-10).</summary>
    public ConnectionCardSize Size { get; init; }

    /// <summary>Up to <see cref="MaxFacts"/> lines (the account, since when).</summary>
    public IReadOnlyList<ConnectionFactDto> Facts { get; init; } = [];

    /// <summary>Up to <see cref="MaxDays"/> days, the oldest first (C-10).</summary>
    public IReadOnlyList<ConnectionDayDto> Strip { get; init; } = [];

    /// <summary>Up to <see cref="MaxRows"/> of the things behind the connection (C-10).</summary>
    public IReadOnlyList<ConnectionRowDto> Rows { get; init; } = [];

    /// <summary>One short sentence that says what to do, in the language of the reader (C-10); null for nothing. It stands out while the state is <see cref="ConnectionState.Problem"/>.</summary>
    public string? Hint { get; init; }

    /// <summary>Whether "Prüfen" stands on the card itself, for a connection without a page of its own (C-10); shown only while <see cref="CanCheck"/>.</summary>
    public bool CheckHere { get; init; }

    /// <summary>The page inside MatBiz that ends the connection (C-10): "Trennen" on the card leads there, nothing ends on the card itself; null for none.</summary>
    public string? DisconnectHref { get; init; }

    /// <summary>Whether "Alle prüfen" can check this one now (a connection that is not there has nothing to check).</summary>
    public bool CanCheck { get; init; }

    /// <summary>When it was checked last; null for never.</summary>
    public DateTimeOffset? CheckedAt { get; init; }
}

/// <summary>What the page "Verbindungen" shows.</summary>
/// <param name="Cards">The cards in their order.</param>
/// <param name="Connected">How many are connected.</param>
/// <param name="Total">How many there are.</param>
public sealed record ConnectionsOverviewDto(IReadOnlyList<ConnectionCardDto> Cards, int Connected, int Total)
{
    /// <summary>Whether there is anything to check.</summary>
    public bool CanCheck => Cards.Any(c => c.CanCheck);
}

/// <summary>The last check of a connection as the database keeps it.</summary>
/// <param name="At">When it was checked.</param>
/// <param name="State">What came out, a short word of the connection (<c>Connected</c>, <c>SwitchedOff</c>).</param>
/// <param name="MessageKey">The text key of what went wrong; null for nothing.</param>
public sealed record ConnectionCheckDto(DateTimeOffset At, string State, string? MessageKey)
{
    /// <summary>What the check noted for its card in a short form of its own (which server it was, how many backups lie there; C-10); null for nothing. Never a secret, never the words of the other side.</summary>
    public string? Note { get; init; }
}
