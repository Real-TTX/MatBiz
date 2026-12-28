using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Documents.Editing;

/// <summary>
/// <see cref="IDocumentEditor"/> over <see cref="IDocuments"/>, the read contracts of contacts and items, the payment terms, the tax profile and the
/// price sources of the modules that are on. It checks the right to write the type (and that its module is on) before anything else.
/// </summary>
internal sealed class DocumentEditor(
    IBizHost host,
    IDocuments documents,
    IDocumentOrigins origins,
    IDocumentTypes types,
    IContactReader contacts,
    IItemReader items,
    IPaymentTerms terms,
    ITaxProfiles taxes,
    IKernelSettings settings,
    ILineExtensions extensions,
    IModules modules,
    ICompanyClock clock,
    IPurchaseReader purchasing,
    IServiceProvider services) : IDocumentEditor
{
    /// <summary>The setting that chooses among the prices of the sources: <see cref="PriceRuleSpecific"/> (the default) or <see cref="PriceRuleLowest"/>.</summary>
    public const string PriceRuleSetting = "doc.priceRule";

    /// <summary>The most specific price wins (a contact's over a group's over everybody's), on a tie the lower.</summary>
    public const string PriceRuleSpecific = "specific";

    /// <summary>The lowest price wins.</summary>
    public const string PriceRuleLowest = "lowest";

    /// <summary>The key of the item's own price among the offers.</summary>
    internal const string ItemSource = "items";

    /// <summary>The hint of an agreed price (a line made from a document before).</summary>
    internal const string AgreedKey = "doc.Line.Agreed";

    /// <summary>The code of the item's refusal when a price cannot be converted on a day without a tax rate.</summary>
    internal const string TaxRateMissing = "tax_rate_missing";

    private readonly SupplyProposal _supply = new(taxes, items, contacts);

    private BizActor Actor => host.Actor;

    public async Task<DocumentInput> NewAsync(string typeId, DocumentDefaults? defaults = null, CancellationToken ct = default)
    {
        var type = Write(typeId);
        defaults ??= DocumentDefaults.None;
        var today = await clock.TodayAsync(ct);

        // what our customers have to pay in is not what the paper of a supplier says (W-04), and a voucher is paid at once (E-01)
        var term = type.IsReceived || !type.HasPaymentTerm ? null : (await terms.ListAsync(ct)).FirstOrDefault(t => t.IsDefault);
        return new DocumentInput
        {
            DocumentDate = today,
            PriceMode = defaults.PriceMode,
            ValidUntil = defaults.ValidDays is { } days and > 0 ? today.AddDays(days) : null,
            IntroText = defaults.IntroText,
            ClosingText = defaults.ClosingText,
            Fields = defaults.Fields,
            PaymentTermDays = term?.NetDays ?? 0,
            CashDiscountPercent = term?.CashDiscountPercent ?? 0m,
            CashDiscountDays = term?.CashDiscountDays ?? 0,
        };
    }

    public async Task<DocumentInput> ApplyContactAsync(string typeId, DocumentInput input, Guid contactId, Guid? personId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = Write(typeId);
        var snapshot = await contacts.SnapshotAsync(contactId, personId, ct)
            ?? throw new BizException("not_found", "doc.Error.ContactNotFound") { Field = nameof(DocumentInput.ContactId) };

        var person = snapshot.Person?.Name;
        if (input.ContactId == snapshot.AppId && input.Contact is { } current)
        {
            // the same contact: the person, its e-mail and the e-mail for invoices are taken anew; addresses, tax case, terms and language stay
            return input with
            {
                Contact = current with { ContactPerson = person, Email = snapshot.Email, InvoiceEmail = snapshot.InvoiceEmail },
                BillingAddress = input.BillingAddress is { } b ? b with { ContactPerson = person } : null,
                ShippingAddress = input.ShippingAddress is { } s ? s with { ContactPerson = person } : null,
            };
        }

        var party = new DocumentPartyDto
        {
            Number = snapshot.Number,
            Name = snapshot.Name,
            NameLine2 = snapshot.Addition,
            ContactPerson = person,
            Email = snapshot.Email,
            Country = snapshot.Billing.Country,
            IsBusiness = snapshot.IsBusiness,
            VatId = snapshot.VatId,
            TaxNumber = snapshot.TaxNumber,
            BuyerReference = snapshot.BuyerReference,
            InvoiceEmail = snapshot.InvoiceEmail,
            Language = snapshot.Language,
        };

        // the goods go to the billing address unless the contact has another one for shipping; what a supplier sends goes to neither
        var bought = type.Direction == TaxDirection.Input;
        var billing = Address(snapshot.Billing, snapshot, person);
        var shipping = bought || snapshot.Shipping.AppId == snapshot.Billing.AppId ? null : Address(snapshot.Shipping, snapshot, person);

        var profile = await taxes.ForCompanyAsync(ct);
        var fixedCase = snapshot.TaxCase is { Length: > 0 } own && profile.Case(own) is { } known && known.Direction == type.Direction ? own : null;
        if (await _supply.AppliesAsync(type, SupplyProposal.IsStated(type, input), ct))
        {
            // the lines too: what is no proposal for the contact before stays
            input = await _supply.ProposeAsync(type, input.Contact, input with { Contact = party }, fixedCase, ct);
        }
        else
        {
            input = input with
            {
                TaxCase = profile.Case(type.DefaultTaxCase)?.Key ?? fixedCase ?? TaxEngine.Suggest(profile, await taxes.SituationAsync(type.Direction, party, ct: ct)),
            };
        }

        var taxCase = input.TaxCase;
        var result = input with
        {
            ContactId = snapshot.AppId,
            Contact = party,
            BillingAddress = billing,
            ShippingAddress = shipping,
            ExemptionReason = profile.Case(taxCase)?.Requires.HasFlag(TaxRequirement.ExemptionReason) == true ? input.ExemptionReason : null,
            Language = snapshot.Language,
        };

        // another contact brings its own terms (else the company's default), never the due date or the Leitweg-ID of the contact before (a cleared
        // picker has set the default already). The first contact of a document only fills what is untouched: terms still the company's default, and
        // no due date or Leitweg-ID typed before.
        var list = await terms.ListAsync(ct);
        var standard = list.FirstOrDefault(t => t.IsDefault);
        var first = input.ContactId is null;
        var untouched = !first || (input.PaymentTermDays == (standard?.NetDays ?? 0) && input.CashDiscountPercent == (standard?.CashDiscountPercent ?? 0m)
            && input.CashDiscountDays == (standard?.CashDiscountDays ?? 0));

        // what the contact has to pay us in is not what we have to pay a supplier in (W-03)
        var supplier = bought ? await purchasing.SupplierAsync(contactId, ct) : null;
        var ownDays = bought ? supplier?.PaymentTermDays : snapshot.PaymentTermDays;
        if (type.Fields.Any(f => f.Key == PurchasingDocuments.CustomerAccount))
        {
            result = result with { Fields = WithField(result.Fields, PurchasingDocuments.CustomerAccount, supplier?.CustomerAccount) };
        }

        if (bought && !first && type.Fields.Any(f => f.Key == PurchasingDocuments.SupplierReference))
        {
            // the number of a confirmation is one of the supplier before
            result = result with { Fields = WithField(result.Fields, PurchasingDocuments.SupplierReference, null) };
        }

        var term = ownDays is { } days
            ? list.Where(t => t.NetDays == days).OrderByDescending(t => t.IsDefault).ThenBy(t => t.SortOrder).FirstOrDefault()
            : standard;

        // the paper of a supplier has its own terms, whoever it turns out to be from: only where nobody stated any the days agreed with the supplier are
        // proposed (W-04)
        result = type.IsReceived ? ReceivedTerms.Propose(result, ownDays) : result with
        {
            PaymentTermDays = untouched ? ownDays ?? term?.NetDays ?? 0 : input.PaymentTermDays,
            CashDiscountPercent = untouched ? term?.CashDiscountPercent ?? 0m : input.CashDiscountPercent,
            CashDiscountDays = untouched ? term?.CashDiscountDays ?? 0 : input.CashDiscountDays,
            DueDate = first ? input.DueDate : null,
        };
        if (!type.HasPaymentTerm)
        {
            result = result with { PaymentTermDays = 0, CashDiscountPercent = 0m, CashDiscountDays = 0 };
        }

        if (type.Fields.Any(f => f.TextKey is not null))
        {
            // the language the document will have: that of the contact, else the company's
            var language = snapshot.Language ?? (await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct)).Language;
            result = result with { Fields = InLanguage(type, result.Fields, BizLanguages.Normalize(language)) };
        }

        return result with
        {
            BuyerReference = first ? input.BuyerReference : null,

            // another buyer gets the e-invoice this one can take (V-09)
            EInvoiceFormat = type.EInvoiceByContact ? EInvoiceDefaults.Of(party, first ? input.BuyerReference : null, settings) : input.EInvoiceFormat,
        };
    }

    public async Task<DocumentLineInput> ResolveLineAsync(string typeId, DocumentInput input, Guid itemId, decimal quantity, decimal? typed = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = Write(typeId);
        if (type.OnlyFromSource)
        {
            throw new BizException("invalid", "doc.Error.OnlyFromSource") { Field = nameof(LineRequest.ItemId) };
        }

        var group = await PriceGroupAsync(input, ct);

        // a module hears the case the item would get, not that of the services beside it: an export stays one, whatever came first (E-01)
        var supply = await SupplyCaseAsync(type, input, itemId, ct);
        var taxCase = await ProposedCaseAsync(type, supply is null ? input : input with { TaxCase = supply }, itemId, ct) ?? supply;
        var (line, offer) = await PriceAsync(type, input, input.PriceMode, itemId, quantity, group, taxCase, ct, strict: true);
        if (line is null)
        {
            throw new BizException("not_found", "doc.Error.ItemNotFound") { Field = nameof(LineRequest.ItemId) };
        }

        return new DocumentLineInput
        {
            Kind = DocumentLineKind.Item,
            ItemId = itemId,
            ItemNumber = line.Number,
            Name = line.Name,
            Description = line.Description,
            Quantity = typed is null && offer?.MinQuantity is { } least && quantity > 0m && quantity < least ? least : quantity,
            Unit = string.IsNullOrWhiteSpace(line.UnitLabel) ? line.Unit : line.UnitLabel,
            UnitPrice = typed ?? offer?.Price ?? 0m,
            RateClass = line.RateClass,
            TaxCase = taxCase,
            PriceSource = typed is null ? offer?.Label : null,
            PriceMissing = typed is null && offer is null,
            Fields = FieldsOf(type, offer),
        };
    }

    /// <summary>
    /// What the source of the price knows for the fields of the line. Of a document that buys every text of the line is named, empty without one: another item
    /// must not keep the supplier's number of the one before.
    /// </summary>
    private static Dictionary<string, JsonElement>? FieldsOf(DocumentTypeDefinition type, PriceOffer? offer)
    {
        var fields = type.LineFields
            .Where(f => offer?.Fields?.ContainsKey(f.Key) == true || (type.Direction == TaxDirection.Input && f is { Type: DocumentFieldType.Text, Lookup: null }))
            .ToDictionary(f => f.Key, f => JsonSerializer.SerializeToElement(offer?.Fields?.GetValueOrDefault(f.Key) ?? string.Empty), StringComparer.Ordinal);
        return fields.Count == 0 ? null : fields;
    }

    public async Task<DocumentInput> RepriceAsync(string typeId, DocumentInput input, bool recognise = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = Write(typeId);
        if (!type.ShowPrices || type.IsReceived)
        {
            // a price nobody sees, or the one a supplier wrote on its paper (W-04): nothing follows
            return input;
        }

        var group = await PriceGroupAsync(input, ct);
        var agreed = await AgreedAsync(input, ct);
        var lines = new List<DocumentLineInput>();
        foreach (var line in input.Lines ?? [])
        {
            if (agreed(line) is { } origin)
            {
                // the price agreed in the document before (an order, a quote) stays; it is no price of the item, and the hint says where it comes
                // from, but only to somebody who may read that document
                lines.Add(line with { PriceSource = origin.Readable ? Text.In(Actor.Language, AgreedKey) : string.Empty });
                continue;
            }

            if (line.Kind != DocumentLineKind.Item || line.ItemId is not { } item || (line.PriceSource is null && !recognise))
            {
                lines.Add(line);
                continue;
            }

            var (found, offer) = await PriceAsync(type, input, input.PriceMode, item, line.Quantity, group, line.TaxCase, ct);
            if (line.PriceSource is null)
            {
                // a stored line whose price is what the item gives now counts as the item's (its source is not stored)
                lines.Add(offer is not null && Rounding.Commercial(offer.Price, 4) == Rounding.Commercial(line.UnitPrice, 4) ? line with { PriceSource = offer.Label } : line);
                continue;
            }

            // the item's price follows quantity, contact, date and price mode; without one (the item gone, no price) it stays as typed
            lines.Add(found is not null && offer is not null ? line with { UnitPrice = offer.Price, PriceSource = offer.Label } : line with { PriceSource = null });
        }

        return input with { Lines = lines };
    }

    public async Task<PricesFollowed> FollowPricesAsync(string typeId, DocumentInput before, DocumentInput after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var type = Write(typeId);
        if (before.ContactId != after.ContactId)
        {
            // for another contact goods and services can be taxed in another way
            after = await _supply.FollowAsync(type, before.Contact, after, ct);
        }

        if (!type.ShowPrices || type.IsReceived)
        {
            // nobody sees a price here that could follow, or it is the one a supplier wrote (W-04): the ones of the document before stay
            return new PricesFollowed(after, []);
        }

        if (before.ContactId == after.ContactId && before.DocumentDate == after.DocumentDate && before.PriceMode == after.PriceMode
            && before.SupplyDate == after.SupplyDate && before.SupplyDateTo == after.SupplyDateTo
            && string.Equals(before.Currency, after.Currency, StringComparison.OrdinalIgnoreCase))
        {
            return new PricesFollowed(after, []);
        }

        var (groupBefore, groupAfter) = (await PriceGroupAsync(before, ct), await PriceGroupAsync(after, ct));
        var old = (before.Lines ?? []).Where(l => l.Id is not null).GroupBy(l => l.Id!.Value).ToDictionary(g => g.Key, g => g.First());
        var lines = new List<DocumentLineInput>();
        var changed = new List<Guid>();
        var missing = new List<Guid>();
        var bought = type.Direction == TaxDirection.Input;
        var otherCurrency = !string.Equals(before.Currency, after.Currency, StringComparison.OrdinalIgnoreCase);

        // a line keeps its price; of what is bought one typed in another currency is named, its number means something else now (W-03)
        void Keep(DocumentLineInput line)
        {
            lines.Add(line);
            if (bought && otherCurrency && line is { Kind: DocumentLineKind.Item, Id: { } kept } && line.UnitPrice != 0m)
            {
                missing.Add(kept);
            }
        }

        var agreed = await AgreedAsync(after with { Id = after.Id ?? before.Id }, ct);
        var percents = before.PriceMode != after.PriceMode && (after.Lines ?? []).Any(l => agreed(l) is not null) ? await PercentsAsync(typeId, after, ct) : null;
        foreach (var line in after.Lines ?? [])
        {
            if (agreed(line) is not null)
            {
                // an agreed price stays through quantity, date and contact; only the price mode converts it, with the core's decision of the line
                if (line.Id is { } sourced && old.TryGetValue(sourced, out var stored) && stored.UnitPrice == line.UnitPrice && percents is not null)
                {
                    var (converted, _) = Convert(line, after.PriceMode, percents);
                    lines.Add(converted);
                    if (converted.UnitPrice != line.UnitPrice)
                    {
                        changed.Add(sourced);
                    }
                }
                else
                {
                    lines.Add(line);
                }

                continue;
            }

            if (line.Kind != DocumentLineKind.Item || line.ItemId is not { } item || line.Id is not { } id || !old.TryGetValue(id, out var was)
                || was.ItemId != item || was.UnitPrice != line.UnitPrice)
            {
                Keep(line);
                continue;
            }

            var (_, then) = await PriceAsync(type, before, before.PriceMode, item, was.Quantity, groupBefore, was.TaxCase, ct);
            var late = bought && then is null && (was.UnitPrice == 0m || otherCurrency);
            if (!late && (then is null || Rounding.Commercial(then.Price, 4) != Rounding.Commercial(was.UnitPrice, 4)))
            {
                // a price typed by hand is not what the item gave before; it stays
                Keep(line);
                continue;
            }

            var (_, now) = await PriceAsync(type, after, after.PriceMode, item, line.Quantity, groupAfter, line.TaxCase, ct);
            if (late)
            {
                // the supplier or the currency that has a condition came only now: its price and number
                if (now is null)
                {
                    Keep(line);
                    continue;
                }

                lines.Add(line with { UnitPrice = now.Price, PriceSource = now.Label, Fields = Merged(line.Fields, FieldsOf(type, now), keep: true) });
                changed.Add(id);
                continue;
            }

            if (now is null)
            {
                // the item has no price under the new head (a price of the contact before): it stays, and the page says so
                lines.Add(line);
                missing.Add(id);
                continue;
            }

            if (Rounding.Commercial(now.Price, 4) == Rounding.Commercial(line.UnitPrice, 4))
            {
                lines.Add(line);
                continue;
            }

            lines.Add(line with { UnitPrice = now.Price, PriceSource = now.Label });
            changed.Add(id);
        }

        if (bought && before.ContactId != after.ContactId)
        {
            lines = await SupplierFieldsAsync(type, after, lines, first: before.ContactId is null, groupAfter, ct);
        }

        return new PricesFollowed(after with { Lines = lines }, changed) { Missing = missing };
    }

    /// <summary>
    /// The lines with what the supplier of <paramref name="input"/> calls their items: its number or none, whatever became of the price. A number of the
    /// supplier before is never right here; what was typed before there was one stays (<paramref name="first"/>). Conditions are net, so an order in
    /// gross gets the number too.
    /// </summary>
    private async Task<List<DocumentLineInput>> SupplierFieldsAsync(
        DocumentTypeDefinition type, DocumentInput input, IReadOnlyList<DocumentLineInput> lines, bool first, string? group, CancellationToken ct)
    {
        var result = new List<DocumentLineInput>();
        foreach (var line in lines)
        {
            if (line.Kind != DocumentLineKind.Item)
            {
                result.Add(line);
                continue;
            }

            var offer = line.ItemId is { } item ? (await PriceAsync(type, input, PriceMode.Net, item, line.Quantity, group, line.TaxCase, ct)).Offer : null;
            result.Add(line with { Fields = Merged(line.Fields, FieldsOf(type, offer), keep: first) });
        }

        return result;
    }

    /// <summary><paramref name="over"/> laid over <paramref name="fields"/>; with <paramref name="keep"/> only where they are empty.</summary>
    private static IReadOnlyDictionary<string, JsonElement>? Merged(IReadOnlyDictionary<string, JsonElement>? fields, IReadOnlyDictionary<string, JsonElement>? over, bool keep)
    {
        if (over is null)
        {
            return fields;
        }

        var all = new Dictionary<string, JsonElement>(fields ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
        foreach (var (key, value) in over)
        {
            if (!keep || !all.TryGetValue(key, out var own) || (own.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(own.GetString())))
            {
                all[key] = value;
            }
        }

        return all;
    }

    public async Task<DocumentDto> ChangeLineAsync(Guid documentId, long revision, LineChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        var stored = await documents.GetAsync(documentId, ct) ?? throw NotFound();
        Write(stored.TypeId);
        var input = DocumentInputs.From(stored);
        var lines = input.Lines.ToList();
        int Place() => change.LineId is { } wanted && lines.FindIndex(l => l.Id == wanted) is var at and >= 0
            ? at
            : throw new BizException("not_found", "doc.Error.LineNotFound") { Field = nameof(LineChange.LineId) };
        int Within(int? to, int count) => Math.Clamp(to ?? count, 0, count);
        DocumentLineInput Given() => change.Line ?? throw new BizException("invalid", "doc.Error.LineMissing") { Field = nameof(LineChange.Line) };

        switch (change.Kind)
        {
            case LineChangeKind.Add:
                var added = Given() with { Id = change.Line!.Id is { } own && own != Guid.Empty && lines.All(l => l.Id != own) ? own : Guid.CreateVersion7() };
                lines.Insert(Within(change.To, lines.Count), added);
                break;
            case LineChangeKind.Change:
                var place = Place();
                var given = Given();
                lines[place] = given with { Id = lines[place].Id, SourceLineId = given.SourceLineId ?? lines[place].SourceLineId };
                break;
            case LineChangeKind.Move:
                var from = Place();
                var line = lines[from];
                lines.RemoveAt(from);
                lines.Insert(Within(change.To, lines.Count), line);
                break;
            case LineChangeKind.Remove:
                lines.RemoveAt(Place());
                break;
        }

        return await documents.UpdateAsync(documentId, input with { Id = documentId, Lines = lines }, revision, ct);
    }

    public async Task<PriceModeResult> SwitchPriceModeAsync(string typeId, DocumentInput input, PriceMode priceMode, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = Write(typeId);
        if (!type.ShowPrices)
        {
            return new PriceModeResult(input, []);
        }

        if (type.IsReceived)
        {
            // the numbers of the paper stay, only what they mean changes (W-04)
            return new PriceModeResult(input with { PriceMode = priceMode }, []);
        }

        var group = await PriceGroupAsync(input, ct);
        var lines = new List<DocumentLineInput>();
        var kept = new List<Guid>();
        var numbered = input with { Lines = [.. (input.Lines ?? []).Select(l => l.Id is { } id && id != Guid.Empty ? l : l with { Id = Guid.CreateVersion7() })] };
        var agreed = await AgreedAsync(numbered, ct);
        var percents = input.PriceMode != priceMode && numbered.Lines.Any(l => agreed(l) is not null) ? await PercentsAsync(typeId, numbered, ct) : null;
        foreach (var line in numbered.Lines)
        {
            if (agreed(line) is not null && percents is not null)
            {
                // an agreed price is converted with the core's decision of the line (0 % stays as it is); without a decision it stays and is named
                var (converted, undecided) = Convert(line, priceMode, percents);
                if (undecided)
                {
                    kept.Add(line.Id!.Value);
                }

                lines.Add(converted);
                continue;
            }

            if (line.Kind == DocumentLineKind.Item && IsFinalPrice(line.TaxCase))
            {
                // the price is what the customer pays, net or gross
                lines.Add(line);
                continue;
            }

            if (line.Kind == DocumentLineKind.Item && line.ItemId is { } item && input.PriceMode != priceMode)
            {
                // the item's price (marked, or equal to what the item gives in the old mode) is taken in the new mode; a missing item keeps the line
                var (_, before) = await PriceAsync(type, input, input.PriceMode, item, line.Quantity, group, line.TaxCase, ct);
                if (line.PriceSource is not null || (before is not null && Rounding.Commercial(before.Price, 4) == Rounding.Commercial(line.UnitPrice, 4)))
                {
                    var (_, after) = await PriceAsync(type, input, priceMode, item, line.Quantity, group, line.TaxCase, ct);
                    if (after is not null)
                    {
                        lines.Add(line with { UnitPrice = after.Price, PriceSource = after.Label });
                        continue;
                    }
                }
            }

            if (line.Kind == DocumentLineKind.Item)
            {
                kept.Add(line.Id!.Value);
            }

            lines.Add(line.Kind == DocumentLineKind.Item && input.PriceMode != priceMode ? line with { PriceSource = null } : line);
        }

        return new PriceModeResult(input with { PriceMode = priceMode, Lines = lines }, kept);
    }

    public async Task<DocumentInput> CopyAsync(Guid appId, CancellationToken ct = default)
    {
        var original = await documents.GetAsync(appId, ct) ?? throw NotFound();
        var type = Write(original.TypeId);
        if (type.OnlyFromSource)
        {
            throw new BizException("source_required", "doc.Error.SourceRequired");
        }

        var today = await clock.TodayAsync(ct);
        var input = DocumentInputs.From(original);
        var applying = extensions.For(new LineScope(type.Id, type.MovesGoods));
        return input with
        {
            Id = null,
            Revision = null,
            DocumentDate = today,
            SupplyDate = null,
            SupplyDateTo = null,
            DueDate = null,
            BuyerReference = original.BuyerReference == original.Contact?.BuyerReference ? null : original.BuyerReference,
            Stated = null,
            ValidUntil = original.ValidUntil is { } until ? today.AddDays(Math.Max(0, until.DayNumber - original.DocumentDate.DayNumber)) : null,
            Fields = ForCopy(input.Fields, type.Fields),
            Lines = [.. input.Lines.Select(l => l with { Id = null, SourceLineId = null, StatedAmount = null, Fields = ForCopy(l.Fields, type.LineFields), Extensions = Kept(l.Extensions) })],
        };

        // what an extension of lines says may belong to the one document (E-02: serial numbers)
        IReadOnlyDictionary<string, JsonElement>? Kept(IReadOnlyDictionary<string, JsonElement>? data)
        {
            if (data is null || data.Count == 0)
            {
                return data;
            }

            var kept = new Dictionary<string, JsonElement>(data, StringComparer.Ordinal);
            foreach (var extension in applying.Where(e => kept.ContainsKey(e.Id)))
            {
                if (extension.ForCopy(kept[extension.Id]) is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } own)
                {
                    kept[extension.Id] = own;
                }
                else
                {
                    kept.Remove(extension.Id);
                }
            }

            return kept;
        }

        // a promised day or the number of a confirmation belongs to the one document
        static IReadOnlyDictionary<string, JsonElement>? ForCopy(IReadOnlyDictionary<string, JsonElement>? fields, IReadOnlyList<DocumentFieldDefinition> definitions) =>
            fields is null || !definitions.Any(d => d.OnlyThisDocument || d.Fixed)
                ? fields
                : fields.Where(f => !definitions.Any(d => (d.OnlyThisDocument || d.Fixed) && d.Key == f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
    }

    public async Task<DocumentInput> PrepareAsync(string typeId, PrepareInput prepare, DocumentDefaults? defaults = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(prepare);
        Write(typeId);
        DocumentInput input;
        if (prepare.CopyOf is { } copyOf)
        {
            var original = await documents.GetAsync(copyOf, ct);
            if (original is null || original.TypeId != typeId)
            {
                throw NotFound();
            }

            input = await CopyAsync(copyOf, ct);
        }
        else
        {
            input = await NewAsync(typeId, defaults, ct);
        }

        if (prepare.ContactId is not { } contact)
        {
            return input;
        }

        var applied = await ApplyContactAsync(typeId, input, contact, prepare.PersonId, ct);
        if (prepare.CopyOf is not { } source)
        {
            return applied;
        }

        // the prices of a copy follow the other contact like those of a draft (lines get ids for the comparison and lose them again)
        var from = (await documents.GetAsync(source, ct))!;
        var numbered = input with { DocumentDate = from.DocumentDate, SupplyDate = from.SupplyDate, SupplyDateTo = from.SupplyDateTo, Lines = [.. input.Lines.Select(l => l with { Id = Guid.CreateVersion7() })] };
        var followed = await FollowPricesAsync(typeId, numbered, applied with { Lines = numbered.Lines }, ct);
        return followed.Input with { Lines = [.. followed.Input.Lines.Select(l => l with { Id = null })] };
    }

    /// <summary>
    /// The percent of tax of each item line of <paramref name="input"/> as the core decides it (<c>IDocuments.CalculateAsync</c>: tax case of the line or
    /// the document, class, day of supply, country of the partner; 0 for a self-assessed case); null for a line the core cannot decide. Empty when the
    /// core refuses the input.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, decimal?>> PercentsAsync(string typeId, DocumentInput input, CancellationToken ct)
    {
        try
        {
            var calculated = await documents.CalculateAsync(typeId, input, ct);
            var profile = await taxes.ForCompanyAsync(ct);
            var undecided = calculated.Problems.Where(p => p.LineId is not null && p.Code.StartsWith("tax_", StringComparison.Ordinal)).Select(p => p.LineId!.Value).ToHashSet();

            // a self-assessed case (reverse charge) shows no tax on the document: its price is the same in both modes
            return calculated.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(
                l => l.Id,
                l => undecided.Contains(l.Id) ? null : profile.Case(l.TaxCase)?.SelfAssessed == true ? 0m : (decimal?)l.TaxPercent);
        }
        catch (BizException)
        {
            return new Dictionary<Guid, decimal?>();
        }
    }

    /// <summary>
    /// <paramref name="line"/> with its price converted into <paramref name="to"/> with the percent the core decides for it (<see cref="PercentsAsync"/>);
    /// at 0 % (exempt, intra-EU, reverse charge) it stays as it is. Undecided: it stays, and the caller names it.
    /// </summary>
    private static (DocumentLineInput Line, bool Undecided) Convert(DocumentLineInput line, PriceMode to, IReadOnlyDictionary<Guid, decimal?> percents)
    {
        if (line.Id is not { } id || !percents.TryGetValue(id, out var decided) || decided is not { } percent)
        {
            return (line, true);
        }

        if (percent == 0m)
        {
            return (line, false);
        }

        var factor = 1m + (percent / 100m);
        var price = to == PriceMode.Gross ? line.UnitPrice * factor : line.UnitPrice / factor;
        return (line with { UnitPrice = Rounding.Commercial(price, 4) }, false);
    }

    /// <summary>
    /// The line before that a line of <paramref name="input"/> has its agreed price from; null for a price that is not agreed. A line made from a
    /// line of a document before it (an order, a quote, the original of a counter document) keeps that price while it still has the item of that
    /// line, as both are stored in the chain of the document. Another item, or a source that is not in the chain, makes the price the item's again.
    /// The price is the same for every person: who may not read the quote does not change what was agreed in it, and is not told of it.
    /// </summary>
    private async Task<Func<DocumentLineInput, LineOrigin?>> AgreedAsync(DocumentInput input, CancellationToken ct)
    {
        if (input.Id is not { } id || (input.Lines ?? []).All(l => l.SourceLineId is null))
        {
            return _ => null;
        }

        var before = await origins.LinesBeforeAsync(id, ct);
        return line => line.SourceLineId is { } source && line.Kind == DocumentLineKind.Item && before.TryGetValue(source, out var origin) && origin.ItemId == line.ItemId ? origin : null;
    }

    public async Task<DocumentMarginDto?> MarginAsync(string typeId, DocumentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = Write(typeId);

        // what is bought has no margin
        var priced = type.ShowPrices && type.Direction == TaxDirection.Output;
        var itemLines = (input.Lines ?? []).Where(l => l.Kind == DocumentLineKind.Item && l.ItemId is not null).ToList();
        if (!priced || !Actor.Has(ItemRights.PurchasePrices) || !items.Available || itemLines.Count == 0)
        {
            return null;
        }

        // a line of an item without a known purchase price (none recorded, the item gone, the purchase prices off) is counted, not taken as free
        var found = (await items.FindManyAsync([.. itemLines.Select(l => l.ItemId!.Value).Distinct()], ct)).ToDictionary(i => i.AppId);
        var known = itemLines.Where(l => found.TryGetValue(l.ItemId!.Value, out var item) && item.PurchasePrice is not null).ToList();
        if (known.Count == 0)
        {
            return null;
        }

        var cost = Rounding.Commercial(known.Sum(l => l.Quantity * found[l.ItemId!.Value].PurchasePrice!.Value), 2);
        var net = (await documents.CalculateAsync(typeId, input, ct)).Totals.Net;
        var margin = MarginMath.Of(net, cost);
        return new DocumentMarginDto(net, cost, margin.Amount, margin.Percent, itemLines.Count - known.Count);
    }

    public async Task<IReadOnlyList<IReadOnlyList<DocumentLineExtensionField>>> LineFieldsAsync(string typeId, Guid? documentId, DocumentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = types.Require(typeId, Company()).Definition;
        Actor.Demand(type.ReadPermission);
        var applying = extensions.For(new LineScope(type.Id, type.MovesGoods));
        var all = new List<IReadOnlyList<DocumentLineExtensionField>>();
        foreach (var line in input.Lines ?? [])
        {
            var fields = new List<DocumentLineExtensionField>();
            if (line.Kind == DocumentLineKind.Item)
            {
                var context = new LineContext(type.Id, documentId ?? Guid.Empty, line.Id ?? Guid.Empty, line.ItemId, line.Quantity);
                foreach (var extension in applying)
                {
                    JsonElement? data = line.Extensions is not null && line.Extensions.TryGetValue(extension.Id, out var value) ? value : null;
                    fields.AddRange((await extension.FieldsAsync(context, data, ct)).Select(f => new DocumentLineExtensionField(extension.Id, f)));
                }
            }

            all.Add(fields);
        }

        return all;
    }

    // ------------------------------------------------------------------------------------------------------------- prices

    /// <summary>
    /// The item's line (null when the item is gone or the module is off) and the price that wins for it: the item's own (for everybody) and the offers of the price sources of the modules that are
    /// on, chosen by <c>doc.priceRule</c>; null when nobody has a price. What is bought (<paramref name="type"/>) never has the sales price. Under the margin
    /// scheme (<paramref name="taxCase"/>) it is the gross price whatever the mode: the tax is in it and is never added.
    /// </summary>
    private async Task<(ItemLine? Line, PriceOffer? Offer)> PriceAsync(
        DocumentTypeDefinition type, DocumentInput input, PriceMode mode, Guid itemId, decimal quantity, string? group, string? taxCase, CancellationToken ct, bool strict = false)
    {
        mode = IsFinalPrice(taxCase) ? PriceMode.Gross : mode;
        var day = input.DocumentDate ?? await clock.TodayAsync(ct);

        // a type without a date of supply stores none, whoever sends one: its tax is worked out for its own date
        var supply = type.HasSupplyDate ? SupplyDay.Of(day, input.SupplyDate, input.SupplyDateTo) : day;
        ItemLine? line;
        try
        {
            line = await items.LineAsync(new ItemLineRequest(itemId, quantity, group, day, mode) { SupplyDay = supply }, ct);
        }
        catch (BizException ex) when (!strict && ex.Code == TaxRateMissing)
        {
            // the price cannot be converted on that day: no price, the line keeps its own; the core names the missing rate
            return (null, null);
        }

        if (line is null)
        {
            return (null, null);
        }

        var offers = new List<PriceOffer>();
        if (type.Direction == TaxDirection.Output && line.UnitPrice is { } own)
        {
            // the label is the hint of the line: none for the sales price, "Sonderpreis" for a price of quantity, group or period
            offers.Add(new PriceOffer(own, ItemSource, line.FromTier ? Text.In(Actor.Language, "doc.Price.Tier") : string.Empty, PriceSpecificity.General));
        }

        var sources = RecordParts.Of<PriceSourceDefinition>(modules, Company(), d => d.ModuleId);
        if (sources.Count > 0)
        {
            var currency = string.IsNullOrWhiteSpace(input.Currency) ? (await taxes.ForCompanyAsync(ct)).Currency : input.Currency.Trim().ToUpperInvariant();
            var request = new PriceRequest(input.ContactId, itemId, quantity, day, mode, currency, group) { SupplyDay = supply };
            foreach (var source in sources)
            {
                var prices = RecordParts.Make<IPriceSource>(services, source.Implementation);
                if (prices.Direction == type.Direction && await prices.ResolveAsync(request, ct) is { } offer)
                {
                    offers.Add(offer);
                }
            }
        }

        return (line, Choose(offers, settings.Get(PriceRuleSetting)));
    }

    /// <summary>Whether the price of a line of <paramref name="taxCase"/> is the one the customer pays, also on a document with net prices (margin scheme, E-01).</summary>
    private static bool IsFinalPrice(string? taxCase) => string.Equals(taxCase, TaxCaseKeys.Margin, StringComparison.Ordinal);

    /// <summary>The tax case a module proposes for the line of <paramref name="itemId"/>; null for none, or one the profile of the company does not know for the direction.</summary>
    private async Task<string?> ProposedCaseAsync(DocumentTypeDefinition type, DocumentInput input, Guid itemId, CancellationToken ct)
    {
        foreach (var source in RecordParts.Of<LineTaxCaseSourceDefinition>(modules, Company(), d => d.ModuleId))
        {
            if (await RecordParts.Make<ILineTaxCaseSource>(services, source.Implementation).ProposeAsync(type, input, itemId, ct) is { Length: > 0 } proposed
                && (await taxes.ForCompanyAsync(ct)).Case(proposed) is { } known && known.Direction == type.Direction)
            {
                return known.Key;
            }
        }

        return null;
    }

    /// <summary>
    /// The own case of a line that sells <paramref name="itemId"/>, when the one proposed for the document is for the other kind (a service beside goods);
    /// null when it follows the document, also when somebody chose the case there or the contact has a fixed one.
    /// </summary>
    private async Task<string?> SupplyCaseAsync(DocumentTypeDefinition type, DocumentInput input, Guid itemId, CancellationToken ct)
    {
        if (!await _supply.AppliesAsync(type, SupplyProposal.IsStated(type, input), ct))
        {
            return null;
        }

        var cases = await _supply.CasesAsync(type, input.Contact, ct);
        if (!cases.Differ)
        {
            return null;
        }

        var sold = await _supply.SoldAsync([(itemId, null), .. SupplyProposal.Of(input)], differ: true, ct);
        var lines = sold.Skip(1).ToList();
        var head = string.IsNullOrWhiteSpace(input.TaxCase) ? cases.ForDocument(lines) : input.TaxCase.Trim();
        return cases.ForLine(head, sold[0].Kind, lines) is { } own && !await _supply.IsContactsAsync(input.ContactId, head, ct) ? own : null;
    }

    public Task<DocumentInput> MoveTaxCasesAsync(string typeId, DocumentInput before, DocumentInput after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return _supply.MoveAsync(Write(typeId), before, after, ct);
    }

    public async Task<string> SuggestTaxCaseAsync(string typeId, DocumentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var cases = await _supply.CasesAsync(Write(typeId), input.Contact, ct);
        return cases.ForDocument(await _supply.SoldAsync(SupplyProposal.Of(input), cases.Differ, ct));
    }

    /// <summary>The offer that wins by <paramref name="rule"/>: the most specific (on a tie the lower), or with <c>lowest</c> the lowest.</summary>
    internal static PriceOffer? Choose(IReadOnlyList<PriceOffer> offers, string? rule) =>
        string.Equals(rule, PriceRuleLowest, StringComparison.Ordinal)
            ? offers.OrderBy(o => o.Price).ThenByDescending(o => o.Specificity).FirstOrDefault()
            : offers.OrderByDescending(o => o.Specificity).ThenBy(o => o.Price).FirstOrDefault();

    /// <summary>The price group of the contact of <paramref name="input"/>: its price group, else its group (<c>contacts.group</c>); null without one.</summary>
    private async Task<string?> PriceGroupAsync(DocumentInput input, CancellationToken ct)
    {
        if (input.ContactId is not { } contact || !contacts.Available)
        {
            return null;
        }

        if (await contacts.SnapshotAsync(contact, null, ct) is { PriceGroup: { Length: > 0 } priceGroup })
        {
            return priceGroup;
        }

        return (await contacts.FindAsync(contact, ct))?.Group;
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>The fields with the standard texts (<see cref="DocumentFieldDefinition.TextKey"/>) in <paramref name="language"/>; what somebody wrote stays.</summary>
    private static IReadOnlyDictionary<string, JsonElement>? InLanguage(DocumentTypeDefinition type, IReadOnlyDictionary<string, JsonElement>? fields, string language)
    {
        foreach (var field in type.Fields)
        {
            if (field.TextKey is { } key && fields?.GetValueOrDefault(field.Key) is { ValueKind: JsonValueKind.String } value && BizLanguages.Codes.Any(l => value.GetString() == Text.In(l, key)))
            {
                fields = WithField(fields, field.Key, Text.In(language, key));
            }
        }

        return fields;
    }

    private static Dictionary<string, JsonElement> WithField(IReadOnlyDictionary<string, JsonElement>? fields, string key, string? value)
    {
        var all = new Dictionary<string, JsonElement>(fields ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
        all.Remove(key);
        if (!string.IsNullOrWhiteSpace(value))
        {
            all[key] = JsonSerializer.SerializeToElement(value.Trim());
        }

        return all;
    }

    private static DocumentAddressDto Address(ContactAddressRef address, ContactSnapshot contact, string? person) => new()
    {
        Name = string.IsNullOrWhiteSpace(address.Name) ? contact.Name : address.Name,
        NameLine2 = address.AppId is null ? contact.Addition : address.Addition,
        ContactPerson = person,
        Street = address.Street,
        PostalCode = address.PostalCode,
        City = address.City,
        Country = address.Country,
    };

    private DocumentTypeDefinition Write(string? typeId)
    {
        var type = types.Require(typeId, Company()).Definition;
        Actor.Demand(type.ReadPermission);
        Actor.Demand(type.WritePermission);
        return type;
    }

    private long Company() => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    private static BizException NotFound() => new("not_found", "doc.Error.NotFound");
}
