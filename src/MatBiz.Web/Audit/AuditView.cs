using MatBiz.Contracts.Audit;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Audit;

/// <summary>How the page "Audit-Log" and the partial <c>_History</c> show an entry: the action in words, the person, a value.</summary>
public static class AuditView
{
    /// <summary>The actions that have a text of their own (<c>audit.Action.&lt;action&gt;</c>); every other one shows as it is.</summary>
    public static IReadOnlyList<string> KnownActions { get; } = ["created", "updated", "deleted", "signin", "signout", "export", "issued", "cancelled", "sent", "copied", "enabled", "disabled"];

    /// <summary>The action in words in the language of the request (<c>updated</c> → „geändert“); an unknown one as it is.</summary>
    public static string ActionText(string action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return TextCatalog.Find("audit.Action." + action, BizLanguages.Current) ?? action;
    }

    /// <summary>Who did it: the name as it was then, else „System“.</summary>
    public static string Who(AuditEntryDto entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.ActorName ?? Text.T("audit.System");
    }

    /// <summary>A value of a changed field: „–“ for none.</summary>
    public static string Value(string? value) => string.IsNullOrEmpty(value) ? "–" : value;

    /// <summary>„1 Feld geändert“, „3 Felder geändert“; for a new or a deleted record, where nothing changed, „12 Angaben“.</summary>
    public static string ChangedFields(AuditChangeList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var count = list.Changes.Count;
        return list.IsWhole
            ? count == 1 ? Text.T("audit.Changes.ValueOne") : Text.T("audit.Changes.ValueMany", count)
            : count == 1 ? Text.T("audit.Changes.One") : Text.T("audit.Changes.Many", count);
    }
}

/// <summary>What the partial <c>_AuditChanges</c> folds under an entry: its action and its fields.</summary>
public sealed record AuditChangeList(string Action, IReadOnlyList<AuditChangeDto> Changes)
{
    /// <summary>Whether the record came or went as a whole, so every field has one value only.</summary>
    public bool IsWhole => Action is "created" or "deleted";
}
