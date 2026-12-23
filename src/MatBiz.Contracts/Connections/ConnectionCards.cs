namespace MatBiz.Contracts.Connections;

/// <summary>How much room a card takes on the page (C-10); on a phone every card is as wide as the screen.</summary>
public enum ConnectionCardSize
{
    /// <summary>One place.</summary>
    Normal = 0,

    /// <summary>Two rows high.</summary>
    Tall = 1,

    /// <summary>Two columns wide (a card with <see cref="ConnectionCardDto.Rows"/>).</summary>
    Wide = 2,
}

/// <summary>What happened on a day of <see cref="ConnectionCardDto.Strip"/>.</summary>
public enum ConnectionDayState
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>It worked.</summary>
    Ok = 1,

    /// <summary>It failed.</summary>
    Failed = 2,
}

/// <summary>A day of the strip of a card (C-10), its texts in the language of the reader.</summary>
/// <param name="Name">Its short name (<c>Mo</c>).</param>
/// <param name="State">What happened.</param>
/// <param name="Text">The same in words, for the tip and for screen readers (<c>21. Dez.: gesichert</c>).</param>
public sealed record ConnectionDayDto(string Name, ConnectionDayState State, string Text);

/// <summary>The button of a <see cref="ConnectionRowDto"/>: a form that asks first and then posts to a page of MatBiz.</summary>
/// <param name="Text">The word on the button (<c>Trennen</c>).</param>
/// <param name="PostHref">The address inside MatBiz it posts to, with the handler and the id; that page asks for the right itself.</param>
/// <param name="Confirm">The question before.</param>
/// <param name="Label">The name for screen readers (<c>ANNA-PC trennen</c>).</param>
public sealed record ConnectionRowActionDto(string Text, string PostHref, string Confirm, string Label);

/// <summary>A row of a card (C-10): one of the things behind the connection (a device), its texts in the language of the reader.</summary>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Title">What it is.</param>
/// <param name="Sub">The line below.</param>
public sealed record ConnectionRowDto(string Icon, string Title, string Sub)
{
    /// <summary>Whose it is (an e-mail address); null for nobody's.</summary>
    public string? Person { get; init; }

    /// <summary>What can be done with it; null for nothing.</summary>
    public ConnectionRowActionDto? Action { get; init; }
}
