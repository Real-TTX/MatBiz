using MatBiz.Contracts.Audit;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Audit;

/// <summary>How the page "Audit-Log" and the partial <c>_History</c> show an entry: the action in words, the person, a value.</summary>
public static class AuditView
{
    /// <summary>The actions that have a text of their own (<c>audit.Action.&lt;action&gt;</c>); every other one shows as it is.</summary>
    public static IReadOnlyList<string> KnownActions { get; } = ["created", "updated", "deleted", "signin", "signout", "export", "issued", "cancelled", "sent", "enabled", "disabled"];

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

    /// <summary>„1 Feld geändert“, „3 Felder geändert“.</summary>
    public static string ChangedFields(int count) =>
        count == 1 ? Text.T("audit.Changes.One") : Text.T("audit.Changes.Many", count);
}
