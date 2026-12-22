using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Companies;
using MatBiz.Rendering;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>The company as the letterhead names it: from the master data (a draft, the sample) or from the snapshot <c>Seller</c> of an issued document.</summary>
internal sealed record PrintCompany
{
    public string? Name { get; init; }

    public string? NameLine2 { get; init; }

    public string? Manager { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public string? Country { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Website { get; init; }

    public string? TaxNumber { get; init; }

    public string? VatId { get; init; }

    public string? Register { get; init; }

    public string? BankName { get; init; }

    public string? Iban { get; init; }

    public string? Bic { get; init; }

    public string? AccountHolder { get; init; }

    public string? Bank2Name { get; init; }

    public string? Bank2Iban { get; init; }

    public string? Bank2Bic { get; init; }

    /// <summary>The master data of the company, its default account and its second one.</summary>
    public static PrintCompany Of(CompanyDto company)
    {
        ArgumentNullException.ThrowIfNull(company);
        var first = company.DefaultBankAccount;
        var second = company.BankAccounts.FirstOrDefault(b => b != first);
        return new PrintCompany
        {
            Name = company.Name,
            NameLine2 = company.NameLine2,
            Manager = company.Manager,
            Street = company.Street,
            PostalCode = company.PostalCode,
            City = company.City,
            Country = company.Country,
            Email = company.Email,
            Phone = company.Phone,
            Website = company.Website,
            TaxNumber = company.TaxNumber,
            VatId = company.VatId,
            Register = company.Register,
            BankName = first?.BankName,
            Iban = first?.Iban,
            Bic = first?.Bic,
            AccountHolder = first?.AccountHolder,
            Bank2Name = second?.BankName,
            Bank2Iban = second?.Iban,
            Bank2Bic = second?.Bic,
        };
    }

    /// <summary>The snapshot of an issued document; its second account (which the snapshot does not keep) from <paramref name="company"/>, as at the issue.</summary>
    public static PrintCompany Of(DocumentSellerDto seller, CompanyDto? company)
    {
        ArgumentNullException.ThrowIfNull(seller);
        var second = company is null ? null : Of(company);
        return new PrintCompany
        {
            Name = seller.Name,
            NameLine2 = seller.NameLine2,
            Manager = seller.Manager,
            Street = seller.Street,
            PostalCode = seller.PostalCode,
            City = seller.City,
            Country = seller.Country,
            Email = seller.Email,
            Phone = seller.Phone,
            Website = seller.Website,
            TaxNumber = seller.TaxNumber,
            VatId = seller.VatId,
            Register = seller.Register,
            BankName = seller.BankName,
            Iban = seller.Iban,
            Bic = seller.Bic,
            AccountHolder = seller.AccountHolder,
            Bank2Name = second?.Bank2Name,
            Bank2Iban = second?.Bank2Iban,
            Bank2Bic = second?.Bank2Bic,
        };
    }

    /// <summary>The values of the placeholders of the footer (<see cref="DocumentFooter.Placeholders"/>); an IBAN in groups of four.</summary>
    public IReadOnlyDictionary<string, string?> Placeholders() => new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["Name"] = Name,
        ["NameLine2"] = NameLine2,
        ["Street"] = Street,
        ["PostalCode"] = PostalCode,
        ["City"] = City,
        ["Country"] = Country,
        ["Manager"] = Manager,
        ["Phone"] = Phone,
        ["Email"] = Email,
        ["Website"] = Website,
        ["BankName"] = BankName,
        ["Iban"] = string.IsNullOrWhiteSpace(Iban) ? null : Domain.Companies.Iban.Format(Iban),
        ["Bic"] = Bic,
        ["AccountHolder"] = AccountHolder,
        ["Bank2Name"] = Bank2Name,
        ["Bank2Iban"] = string.IsNullOrWhiteSpace(Bank2Iban) ? null : Domain.Companies.Iban.Format(Bank2Iban),
        ["Bank2Bic"] = Bank2Bic,
        ["TaxNumber"] = TaxNumber,
        ["VatId"] = VatId,
        ["Register"] = Register,
    };
}

/// <summary>The stationery as chosen (or not) by a company: null for a value never chosen.</summary>
internal sealed record StationeryValues(string? Design, string? Layout, string? LogoSize, string? AccentColor, string? Signature, IReadOnlyList<string>? FooterColumns)
{
    public static StationeryValues None { get; } = new(null, null, null, null, null, null);

    public string DesignOrDefault => Rendering.DocumentDesigns.Of(Design);

    public string LayoutOrDefault => DocumentLayouts.Of(Layout);

    public string LogoSizeOrDefault => DocumentLogoSizes.Of(LogoSize);

    /// <summary>The accent, or <paramref name="fallback"/> while none is chosen.</summary>
    public string AccentOr(string fallback) => Rendering.DocumentDesigns.IsColour(AccentColor) ? AccentColor! : fallback;
}

/// <summary>Builds the <see cref="PrintStationery"/> of a company.</summary>
internal static class PrintStationeryFactory
{
    /// <summary>
    /// The letterhead of <paramref name="company"/> with <paramref name="values"/> (else <paramref name="defaults"/>) and <paramref name="logo"/>, the default
    /// footer in <paramref name="language"/>; with <paramref name="needsVatId"/> the paper has to name the VAT ID of the company, not just its tax number.
    /// </summary>
    public static PrintStationery Build(PrintCompany company, StationeryValues values, StationeryDefaults defaults, CompanyLogoDto? logo, string language, bool needsVatId = false) => new()
    {
        CompanyLines = [.. new[] { company.Name, company.NameLine2 }.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l!.Trim())],
        SenderLine = SenderLine.Build(company.Name, company.Street, company.PostalCode, company.City),
        FooterColumns = WithTaxId(DocumentFooter.Fill(company.Placeholders(), values.FooterColumns, language), company, language, needsVatId),
        LogoImage = Drawable(logo),
        AccentColor = values.AccentOr(defaults.AccentColor),
        Design = values.DesignOrDefault,
        Layout = values.LayoutOrDefault,
        LogoSize = values.LogoSizeOrDefault,
        Signature = string.IsNullOrWhiteSpace(values.Signature) ? null : values.Signature.Trim(),
    };

    /// <summary>The logo as the paper takes it; null for none and for one stored before the limits of today (<see cref="Domain.Companies.LogoImage.MaxSide"/>).</summary>
    private static Rendering.LogoImage? Drawable(CompanyLogoDto? logo) =>
        logo is null || Domain.Companies.LogoImage.Inspect(logo.Content).Verdict != LogoVerdict.Image
            ? null
            : new Rendering.LogoImage(logo.Content, logo.ContentType == Domain.Companies.LogoImage.Svg);

    /// <summary>
    /// An invoice names the VAT ID or the tax number of the seller (§ 14 (4) no. 2 UStG), and only the footer has them: when the company's own footer
    /// shows neither (typed by hand counts too), the line of the VAT ID, else of the tax number, comes under its last column. With
    /// <paramref name="needsVatId"/> the tax number is no substitute (§ 14a (1) and (3) UStG): the VAT ID comes even beside it.
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<string>> WithTaxId(IReadOnlyList<IReadOnlyList<string>> columns, PrintCompany company, string language, bool needsVatId)
    {
        static string Plain(string? text) => new([.. (text ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

        var vatId = Plain(company.VatId);
        string[] ids = needsVatId && vatId.Length > 0 ? [vatId] : [vatId, Plain(company.TaxNumber)];
        if (Array.FindIndex(ids, id => id.Length > 0) is not (>= 0 and var first)
            || columns.SelectMany(c => c).Select(Plain).Any(line => ids.Any(id => id.Length > 0 && line.Contains(id, StringComparison.Ordinal))))
        {
            return columns;
        }

        var (placeholder, value) = first == 0 ? ("{VatId}", company.VatId!) : ("{TaxNumber}", company.TaxNumber!);
        var line = DocumentFooter.Default(language).SelectMany(c => c.Split('\n')).First(l => l.Contains(placeholder, StringComparison.Ordinal))
            .Replace(placeholder, value.Trim(), StringComparison.Ordinal);
        return columns.Count == 0 ? [[line]] : [.. columns.SkipLast(1), [.. columns[^1], line]];
    }
}
