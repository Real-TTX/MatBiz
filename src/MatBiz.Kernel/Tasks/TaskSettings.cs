using System.Globalization;
using System.Text;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Ai;

namespace MatBiz.Kernel.Tasks;

/// <summary>
/// The connection of a company with MatDo (C-08): settings of the kernel per company, shown on <c>/Settings/Connections/MatDo</c> alone
/// (<see cref="SettingDefinition.IsState"/>: no other form, no client and no other save takes them, for only <see cref="TaskBoardService"/> keeps the key from going to another
/// address). The key is a secret: kept encrypted, never given back.
/// </summary>
public static class TaskSettings
{
    /// <summary>The address of MatDo.</summary>
    public const string Address = "tasks.url";

    /// <summary>The key of the device (a secret).</summary>
    public const string Key = "tasks.key";

    /// <summary>The name of the project MatBiz makes.</summary>
    public const string Project = "tasks.project";

    /// <summary>The project the tasks go to.</summary>
    public const string ProjectId = "tasks.projectId";

    /// <summary>Whether points of "Zu erledigen" go to MatDo.</summary>
    public const string Push = "tasks.push";

    /// <summary>The name of the project as long as nobody chose another one.</summary>
    public const string DefaultProject = "MatBiz";

    /// <summary>The longest name of a project.</summary>
    public const int NameLength = 100;

    /// <summary>The person of MatBiz who connected: only what they see goes out.</summary>
    internal const string Person = "tasks.person";

    /// <summary>The name of this MatBiz in MatDo.</summary>
    internal const string Device = "tasks.device";

    /// <summary>The id of the account behind the key; empty until MatDo said it.</summary>
    internal const string AccountId = "tasks.seen.accountId";

    /// <summary>The name of that account.</summary>
    internal const string AccountName = "tasks.seen.account";

    /// <summary>The team of the project; empty for a personal one.</summary>
    internal const string Team = "tasks.seen.team";

    /// <summary>The account the tasks known here lie in (address and id); stays after "Trennen", so that the same account gets none twice.</summary>
    internal const string Owner = "tasks.owner";

    /// <summary>The revision of the key MatDo refused; another key has another one.</summary>
    internal const string Refused = "tasks.refused";

    /// <summary>Until when MatBiz waits (429).</summary>
    internal const string PausedUntil = "tasks.pausedUntil";

    /// <summary>Why somebody has to choose the project (<see cref="ProjectTaken"/>, <see cref="ProjectGone"/>).</summary>
    internal const string ProjectProblem = "tasks.projectProblem";

    /// <summary>MatDo has a project of this name already.</summary>
    internal const string ProjectTaken = "Taken";

    /// <summary>The project is not there any more.</summary>
    internal const string ProjectGone = "Gone";

    /// <summary>Every setting of the connection.</summary>
    internal static IReadOnlyList<SettingDefinition> All { get; } =
    [
        Of(Address, "tasks.Field.Address", SettingType.Text) with { Max = AiSettings.MaxAddress },
        Of(Key, "tasks.Field.Key", SettingType.Secret) with { Max = 500 },
        Of(Project, "tasks.Field.Project", SettingType.Text) with { Max = NameLength, Default = DefaultProject },
        Of(ProjectId, "tasks.Field.Project", SettingType.Text),
        Of(Push, "tasks.Field.Push", SettingType.Bool) with { Default = "true" },
        .. new[] { Person, Device, AccountId, AccountName, Team, Owner, Refused, PausedUntil, ProjectProblem }.Select(key => Of(key, "tasks.Field.Seen", SettingType.Text)),
    ];

    /// <summary>What belongs to the key and goes with it.</summary>
    internal static IReadOnlyList<string> OfKey { get; } = [Address, Key, Person, Device, AccountId, AccountName, Refused, PausedUntil];

    private static SettingDefinition Of(string key, string label, SettingType type) => new(key, label, type) { Scope = SettingScope.Company, IsState = true };
}

/// <summary>The connection as it holds now, from one reading.</summary>
/// <param name="Target">Where to and with which key.</param>
/// <param name="KeyRevision">Which key it is.</param>
internal sealed record TaskBinding(TaskTarget Target, long KeyRevision)
{
    /// <summary>The person who connected.</summary>
    public long Person { get; init; }

    public string? Device { get; init; }

    public string? AccountId { get; init; }

    public string? AccountName { get; init; }

    /// <summary>The account the known tasks lie in.</summary>
    public string? Owner { get; init; }

    public string Project { get; init; } = TaskSettings.DefaultProject;

    public string? ProjectId { get; init; }

    public string? Team { get; init; }

    public string? ProjectProblem { get; init; }

    public bool Push { get; init; }

    /// <summary>MatDo does not take the key.</summary>
    public bool IsRefused { get; init; }

    public DateTimeOffset? PausedUntil { get; init; }

    /// <summary>The account behind the key, once it is known.</summary>
    public string? OwnerNow => AccountId is null ? null : Target.Address + "|" + AccountId;

    /// <summary>Whether tasks can go out: the account is known, the known tasks lie in it, and there is a project.</summary>
    public bool IsReady => OwnerNow is { } owner && owner == Owner && ProjectId is not null;
}

/// <summary>Words of the other side for a page or a row: untrusted, so without control characters, in one line, cut, and without the key.</summary>
internal static class TaskWords
{
    /// <summary>The longest sentence of MatDo that is kept.</summary>
    public const int MaxSentence = 300;

    private const int ShortestSecret = 8;

    public static string? Clean(string? words, int length, string? secret = null)
    {
        if (string.IsNullOrWhiteSpace(words))
        {
            return null;
        }

        var text = secret is { Length: >= ShortestSecret } ? words.Replace(secret, "***", StringComparison.Ordinal) : words;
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
