using System.Globalization;
using System.Text;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Ai;

namespace MatBiz.Kernel.Archive;

/// <summary>
/// The connection of a company with MatPaper as it is entered on <c>/Settings/Connections/MatPaper</c> (C-07): settings of the kernel per company, shown on that page alone
/// (<see cref="SettingDefinition.IsState"/>: no other form, no client and no other save takes them, for only <see cref="PaperConnectionService"/> keeps the key from going
/// to another address). The key is a secret: kept encrypted, never given back.
/// </summary>
public static class PaperSettings
{
    /// <summary>The address of MatPaper.</summary>
    public const string Address = "paper.url";

    /// <summary>The personal key (a secret).</summary>
    public const string Key = "paper.key";

    /// <summary>Whether issued invoices are filed.</summary>
    public const string Files = "paper.file";

    /// <summary>The document type a filed document gets.</summary>
    public const string Type = "paper.type";

    /// <summary>The tag a filed document gets.</summary>
    public const string Tag = "paper.tag";

    /// <summary>The id of the storage location.</summary>
    public const string StorageLocation = "paper.storageLocation";

    /// <summary>Whether everybody in MatPaper sees the filed documents.</summary>
    public const string Common = "paper.common";

    /// <summary>The tag of the documents to fetch.</summary>
    public const string PullTag = "paper.pullTag";

    /// <summary>Only documents of this type.</summary>
    public const string PullType = "paper.pullType";

    /// <summary>Every how many hours they are fetched; 0 by the button only.</summary>
    public const string PullHours = "paper.pullHours";

    /// <summary>The tag as long as nobody chose another one.</summary>
    public const string DefaultTag = "MatBiz";

    /// <summary>The longest name of a type or a tag.</summary>
    public const int NameLength = 100;

    /// <summary>The longest time between two fetchings.</summary>
    public const int MaxPullHours = 168;

    // what the last check and the last fetching remember
    internal const string Person = "paper.seen.person";
    internal const string KeyName = "paper.seen.keyName";
    internal const string CanWrite = "paper.seen.canWrite";
    internal const string IsAdmin = "paper.seen.isAdmin";
    internal const string Types = "paper.seen.types";
    internal const string Locations = "paper.seen.locations";
    internal const string LastPull = "paper.pulled";

    /// <summary>What a person enters; its revisions count for the form.</summary>
    public static IReadOnlyList<SettingDefinition> Entered { get; } =
    [
        Of(Address, "archive.Field.Address", SettingType.Text) with { Max = AiSettings.MaxAddress },
        Of(Key, "archive.Field.Key", SettingType.Secret) with { Max = 500 },
        Of(Files, "archive.Field.Files", SettingType.Bool) with { Default = "true" },
        Of(Type, "archive.Field.Type", SettingType.Text) with { Max = NameLength, Default = "Rechnung" },
        Of(Tag, "archive.Field.Tag", SettingType.Text) with { Max = NameLength, Default = DefaultTag },
        Of(StorageLocation, "archive.Field.StorageLocation", SettingType.Text) with { Max = 20 },
        Of(Common, "archive.Field.Common", SettingType.Bool) with { Default = "false" },
        Of(PullTag, "archive.Field.PullTag", SettingType.Text) with { Max = NameLength, Default = DefaultTag },
        Of(PullType, "archive.Field.PullType", SettingType.Text) with { Max = NameLength },
        Of(PullHours, "archive.Field.PullHours", SettingType.Number) with { Min = 0, Max = MaxPullHours, Default = "0" },
    ];

    /// <summary>What the last check read over there; a new address or key forgets it.</summary>
    internal static IReadOnlyList<string> Seen { get; } = [Person, KeyName, CanWrite, IsAdmin, Types, Locations];

    /// <summary>Every setting of the connection.</summary>
    internal static IReadOnlyList<SettingDefinition> All { get; } = [.. Entered, .. Seen.Append(LastPull).Select(key => Of(key, "archive.Field.Seen", SettingType.Text))];

    /// <summary>The default of a setting.</summary>
    internal static string? DefaultOf(string key) => Entered.First(d => d.Key == key).Default;

    private static SettingDefinition Of(string key, string label, SettingType type) => new(key, label, type) { Scope = SettingScope.Company, IsState = true };
}

/// <summary>Where a question goes: the address and the key read together, so that a key never meets another address.</summary>
/// <param name="Address">The address without a slash at its end.</param>
/// <param name="Key">The key in plain text.</param>
public sealed record PaperTarget(string Address, string Key)
{
    /// <summary>The host, for a sentence.</summary>
    public string Host => new Uri(Address).Authority;

    /// <summary>Keeps the key out of logs.</summary>
    public override string ToString() => Host;
}

/// <summary>The connection of a company as it holds now, for the work with it.</summary>
/// <param name="Target">Where to.</param>
/// <param name="Files">Whether issued invoices are filed.</param>
/// <param name="CanWrite">Whether the key may write; null as long as nobody checked.</param>
internal sealed record PaperBinding(PaperTarget Target, bool Files, bool? CanWrite)
{
    public string? Type { get; init; }

    public string? Tag { get; init; }

    public long? StorageLocation { get; init; }

    public bool Common { get; init; }

    public string? PullTag { get; init; }

    public string? PullType { get; init; }

    public int PullHours { get; init; }

    public bool IsFiling => Files && CanWrite != false;
}

/// <summary>Words of the other side for a page or a row: untrusted, so without control characters, in one line, cut, and without the key.</summary>
internal static class PaperWords
{
    /// <summary>The longest sentence of MatPaper that is kept.</summary>
    public const int MaxSentence = 300;

    /// <summary>A key shorter than that would be found in ordinary words.</summary>
    private const int ShortestKey = 8;

    public static string? Clean(string? words, int length, string? key = null)
    {
        if (string.IsNullOrWhiteSpace(words))
        {
            return null;
        }

        var text = key is { Length: >= ShortestKey } ? words.Replace(key, "***", StringComparison.Ordinal) : words;
        var clean = new StringBuilder(Math.Min(text.Length, length));
        foreach (var rune in text.EnumerateRunes())
        {
            // format characters turn the direction of a line or hide in it
            var category = Rune.GetUnicodeCategory(rune);
            var isSpace = Rune.IsWhiteSpace(rune) || category == UnicodeCategory.Control;
            if (category is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned || rune == Rune.ReplacementChar || (isSpace && (clean.Length == 0 || clean[^1] == ' ')))
            {
                continue;
            }

            if (clean.Length + rune.Utf16SequenceLength > length)
            {
                break;
            }

            clean.Append(isSpace ? " " : rune.ToString());
        }

        return clean.ToString().Trim() is { Length: > 0 } result ? result : null;
    }
}
