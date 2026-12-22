using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Texts;
using MatUi.Razor;

namespace MatBiz.Web.Areas.Contacts.Pages;

/// <summary>The words and marks the pages of contacts share: roles, kinds, states, kinds of addresses and of history entries.</summary>
public static class ContactView
{
    /// <summary>"Kunde", "Lieferant", "Kunde und Lieferant" or "Interessent".</summary>
    public static string Role(bool customer, bool supplier) => (customer, supplier) switch
    {
        (true, true) => Text.T("contacts.Role.Both"),
        (true, false) => Text.T("contacts.Role.Customer"),
        (false, true) => Text.T("contacts.Role.Supplier"),
        _ => Text.T("contacts.Role.Lead"),
    };

    /// <summary>The list a contact stands in, as the menu names it: title and address.</summary>
    public static (string Title, string Href) List(bool customer, bool supplier) => (customer, supplier) switch
    {
        (true, _) => (Text.T("contacts.Title.Customers"), "/contacts?role=" + ContactQuery.Customer),
        (false, true) => (Text.T("contacts.Title.Suppliers"), "/contacts?role=" + ContactQuery.Supplier),
        _ => (Text.T("contacts.Title"), "/contacts"),
    };

    /// <summary>"Firma" or "Person".</summary>
    public static string Kind(ContactKind kind) => Text.T(kind == ContactKind.Person ? "contacts.Kind.Person" : "contacts.Kind.Company");

    /// <summary>The word of a state.</summary>
    public static string Status(ContactStatus status) => Text.T("contacts.Status." + status);

    /// <summary>The badge class of a state.</summary>
    public static string StatusBadge(ContactStatus status) => status switch
    {
        ContactStatus.Active => "mat-badge mat-badge--ok",
        ContactStatus.Lead => "mat-badge mat-badge--info",
        ContactStatus.Locked => "mat-badge mat-badge--warn",
        _ => "mat-badge",
    };

    /// <summary>The word of a kind of address.</summary>
    public static string AddressKind(AddressKind kind) => Text.T("contacts.AddressKind." + kind);

    /// <summary>The word of a kind of history entry.</summary>
    public static string NoteKind(NoteKind kind) => Text.T("contacts.NoteKind." + kind);

    /// <summary>The icon of a kind of history entry.</summary>
    public static string NoteIcon(NoteKind kind) => kind switch
    {
        Contracts.Contacts.NoteKind.Call => "smartphone",
        Contracts.Contacts.NoteKind.Meeting => "calendar",
        Contracts.Contacts.NoteKind.Mail => "mail",
        _ => "edit",
    };

    /// <summary>The choices of the kinds of addresses.</summary>
    public static IReadOnlyList<Choice> AddressKinds() =>
        [.. Enum.GetValues<AddressKind>().Select(k => new Choice(k.ToString(), AddressKind(k)))];

    /// <summary>The choices of the kinds of history entries.</summary>
    public static IReadOnlyList<Choice> NoteKinds() =>
        [.. Enum.GetValues<NoteKind>().Select(k => new Choice(k.ToString(), NoteKind(k)))];

    /// <summary>The lines of an address (name, addition, street, postal code and city, country when it is not the company's).</summary>
    public static IReadOnlyList<string> Lines(string? name, string? addition, string? street, string? postalCode, string? city, string? country, string? home)
    {
        var place = string.Join(' ', new[] { postalCode, city }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return [.. new[] { name, addition, street, place, country == home ? null : PlaceChoices.CountryName(country) }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!)];
    }
}
