using MatBiz.Assistant;
using MatBiz.Assistant.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Assistant.Pages;

/// <summary>The history of the assistant (<c>/assistant</c>): what was suggested to whom by which model, and what became of it. Only to read.</summary>
[RequireRight(AssistantRights.Use)]
public sealed class IndexModel(IBizHost host, AssistantService assistant, IPeopleReader people, IRecordLinks links, SettingsService settings) : UiPageModel
{
    /// <summary>The most characters of a text in the list.</summary>
    private const int MostText = 240;

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<ProposalDto> Items { get; private set; } = [];

    /// <summary>Whether everybody's proposals are here, not only one's own.</summary>
    public bool SeesAll => assistant.SeesAll;

    /// <summary>Whether the settings open: they also need the right to the settings of the company.</summary>
    public bool MaySet => SeesAll && (settings.MayChange(SettingScope.Company) || settings.MayChange(SettingScope.Global));

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        var kindText = ListQuery.Choice(Request, "kind", [.. Enum.GetNames<ProposalKind>()]);
        var kind = Enum.TryParse<ProposalKind>(kindText, out var parsed) ? parsed : (ProposalKind?)null;
        var personText = SeesAll ? ListQuery.Text(Request, "person") : null;
        var person = long.TryParse(personText, out var id) ? id : (long?)null;
        var page = await assistant.ProposalsAsync(new ProposalQuery(kind, person) { Page = ListQuery.Page(Request) }, ct);
        Items = page.Items;
        var filters = new List<FilterField>
        {
            new("kind", Text.T("assistant.Column.Kind"), [.. Enum.GetValues<ProposalKind>().Select(k => new FilterOption(k.ToString(), Text.T("assistant.Kind." + k)))], kindText),
        };
        if (SeesAll)
        {
            filters.Add(new("person", Text.T("assistant.Column.Person"), [.. (await people.MembersAsync(ct)).Select(p => new FilterOption(p.PersonId.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Name))], person is null ? null : personText));
        }

        Toolbar = new ToolbarModel
        {
            Id = "proposals",
            Action = AssistantModule.Pages,
            Label = Text.T("assistant.Title"),
            Noun = Text.T("assistant.Noun"),
            NounOne = Text.T("assistant.NounOne"),
            Total = page.Total,
            Matching = page.Matching,
            Filters = filters,
        };
        Pager = new PagerModel { Page = page.Page, PageSize = page.PageSize, Total = page.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }

    /// <summary>The page of the record a proposal was made for; null when there is none or its module is off.</summary>
    public string? HrefOf(ProposalDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item is { TargetType: { } type, TargetId: { } id } ? links.HrefOf(new RecordRef(type, id)) : null;
    }

    /// <summary>The proposal in one cell: the start of the text, of an invoice its number, seller and sum.</summary>
    public string Shown(ProposalDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Text is { } text)
        {
            return text.Length > MostText ? text[..MostText].TrimEnd() + " \u2026" : text;
        }

        var gross = item.Invoice?.Totals?.Gross;
        string?[] parts = item.Invoice is { } invoice
            ? [invoice.Seller?.Name, invoice.Number, gross is { } sum ? DocumentFormat.Money(sum, invoice.Currency ?? "EUR", BizLanguages.Normalize(host.Actor.Language)) : null]
            : [];
        return string.Join(" \u00b7 ", parts.Where(p => !string.IsNullOrWhiteSpace(p))) is { Length: > 0 } shown ? shown : Text.T("assistant.Nothing");
    }

    /// <summary>The tone of the pill of a state.</summary>
    public static string Tone(ProposalStatus status) => status switch
    {
        ProposalStatus.Accepted => "ok",
        ProposalStatus.Discarded => "plain",
        _ => "busy",
    };
}
