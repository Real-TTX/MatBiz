using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Areas.Payments;

/// <summary>The filter by contact of the lists: it is offered only for the contact the address or a saved view names, with its name for whoever may read it.</summary>
public static class ContactNames
{
    /// <summary>The right of the module contacts to read them.</summary>
    public const string Read = "contacts.read";

    /// <summary>The definition with the contact of the request, or without the filter when it names none.</summary>
    public static async Task<ListDefinitionDto> OfferAsync(
        ListDefinitionDto definition, ListViewState state, IContactReader contacts, bool mayRead, Func<(Guid Id, string Name)?, ListDefinitionDto> define, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(contacts);
        ArgumentNullException.ThrowIfNull(define);
        if (!Guid.TryParse(state.Request.Filters.GetValueOrDefault(DocumentLists.ContactFilter), out var chosen))
        {
            return definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
        }

        var found = mayRead && contacts.Available ? await contacts.FindAsync(chosen, ct) : null;
        return define((chosen, found?.Name ?? Text.T("doc.List.UnknownContact")));
    }
}
