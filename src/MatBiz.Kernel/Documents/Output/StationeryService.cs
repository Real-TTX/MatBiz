using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// The stationery of the company of the one who acts (V-07): design, layout of the head, size of the logo, accent, signature and footer, and a
/// sample of it as a picture. Everything here needs <see cref="KernelRights.CompanyManage"/>; the logo itself is master data (K-02).
/// </summary>
public sealed class StationeryService
{
    /// <summary>The field of the design in errors.</summary>
    public const string DesignField = nameof(StationeryInput.Design);

    /// <summary>The field of the layout in errors.</summary>
    public const string LayoutField = nameof(StationeryInput.Layout);

    /// <summary>The field of the logo size in errors.</summary>
    public const string LogoSizeField = nameof(StationeryInput.LogoSize);

    /// <summary>The field of the accent in errors.</summary>
    public const string AccentColorField = nameof(StationeryInput.AccentColor);

    /// <summary>The field of the signature in errors.</summary>
    public const string SignatureField = nameof(StationeryInput.Signature);

    /// <summary>The field of the footer in errors.</summary>
    public const string FooterField = nameof(StationeryInput.FooterColumns);

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly ICompanyReader _companies;

    // the context is internal, so the constructor is too: DocumentOutputServices registers a factory
    internal StationeryService(IBizHost host, KernelDbContext db, ICompanyReader companies, StationeryDefaults defaults)
    {
        Defaults = defaults;
        _host = host;
        _db = db;
        _companies = companies;
    }

    /// <summary>The stationery of the company; the defaults while it has chosen nothing.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<StationeryDto> GetAsync(CancellationToken ct = default)
    {
        RequireManage();
        var row = await RowAsync(tracking: false, ct);
        var language = (await _companies.CurrentAsync(ct)).Language;
        var values = ValuesOf(row);
        return new StationeryDto
        {
            Design = values.DesignOrDefault,
            Layout = values.LayoutOrDefault,
            LogoSize = values.LogoSizeOrDefault,
            AccentColor = values.AccentOr(Defaults.AccentColor),
            Signature = values.Signature,
            FooterColumns = values.FooterColumns ?? [],
            DefaultFooterColumns = DocumentFooter.Default(language),
            FooterPlaceholders = DocumentFooter.Placeholders,
            IsSaved = row is not null,
            Revision = row?.Revision ?? 0,
        };
    }

    /// <summary>Saves the stationery of the company.</summary>
    /// <param name="input">The values; empty ones take the default.</param>
    /// <param name="revision">The revision the caller saw (0 while nothing was saved); another one stored now is a <see cref="BizConflictException"/>. Null checks nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>conflict</c>, at its field <c>invalid</c>, <c>invalid_color</c>, <c>too_long</c>, <c>too_many</c>.</exception>
    public async Task<StationeryDto> SaveAsync(StationeryInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireManage();
        var values = Check(input);
        var language = (await _companies.CurrentAsync(ct)).Language;
        var row = await RowAsync(tracking: true, ct);
        if (row is null)
        {
            if (revision is { } seen && seen != 0)
            {
                throw new BizConflictException(null);
            }

            row = new Stationery();
            _db.Add(row);
        }
        else
        {
            _db.ExpectRevision(row, revision);
        }

        row.Design = values.Design;
        row.Layout = values.Layout;
        row.LogoSize = values.LogoSize;
        row.AccentColor = values.AccentColor;
        row.Signature = values.Signature;

        // the standard footer is kept as none, so it follows the standard (and the language) later
        var footer = values.FooterColumns;
        row.FooterColumns = footer is null || footer.All(string.IsNullOrWhiteSpace) || DocumentFooter.IsDefault(footer, language)
            ? null
            : JsonSerializer.Serialize(footer);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(ct);
    }

    /// <summary>A sample invoice drawn with <paramref name="input"/> (not saved), the master data and the logo of the company: page 1 as PNG.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, or a rule of the input at its field.</exception>
    public async Task<byte[]> SampleAsync(StationeryInput input, int dpi = 96, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireManage();
        var values = Check(input);
        var company = await _companies.CurrentAsync(ct);
        var logo = await _companies.LogoAsync(ct);
        var (document, stationery) = Sample(company, values, logo);
        return DocumentPdf.RenderImages(document, stationery, Math.Clamp(dpi, 48, 200))[0];
    }

    /// <summary>
    /// The sample invoice and its letterhead in the words of the company's country, as on a real document (X-04): the VAT number under its name
    /// in the footer, MWST in Switzerland.
    /// </summary>
    internal (PrintDocument Document, PrintStationery Stationery) Sample(CompanyDto company, StationeryValues values, CompanyLogoDto? logo)
    {
        var profile = TaxProfiles.Find(company.Country) ?? TaxProfiles.Germany;
        var stationery = PrintStationeryFactory.Build(PrintCompany.Of(company, profile), values, Defaults, logo, company.Language,
            needsVatId: !profile.TaxNumberReplacesVatId, vatIdLabel: profile.VatIdLabelKey is { } label ? TaxTexts.Get(label, company.Language) : null);
        var document = SampleDocument.Build(company.Language, company.Currency) with
        {
            TaxName = profile.TaxNameKey is { } name ? TaxTexts.Get(name, company.Language) : null,
        };
        return (document, stationery);
    }

    /// <summary>What holds before the company chooses.</summary>
    internal StationeryDefaults Defaults { get; }

    /// <summary>The values the company chose, without a check of rights (the document core prints with them).</summary>
    internal async Task<StationeryValues> ValuesAsync(CancellationToken ct) => ValuesOf(await RowAsync(tracking: false, ct));

    /// <summary>Sets what the company has not chosen yet (an industry, <see cref="StationeryEditionStep"/>); the rest stays.</summary>
    internal async Task SetUnchosenAsync(StationeryValues values, CancellationToken ct)
    {
        var row = await RowAsync(tracking: true, ct);
        if (row is null)
        {
            row = new Stationery();
            _db.Add(row);
        }

        row.Design ??= values.Design;
        row.Layout ??= values.Layout;
        row.LogoSize ??= values.LogoSize;
        row.AccentColor ??= values.AccentColor;
        row.Signature ??= values.Signature;
        await _db.SaveChangesAsync(ct);
    }

    private async Task<Stationery?> RowAsync(bool tracking, CancellationToken ct)
    {
        _ = _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        var query = _db.Set<Stationery>();
        return await (tracking ? query : query.AsNoTracking()).FirstOrDefaultAsync(ct);
    }

    private void RequireManage()
    {
        var actor = _host.Actor;
        if (actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        if (!actor.Has(KernelRights.CompanyManage))
        {
            throw new BizException("forbidden", "company.Error.Forbidden");
        }
    }

    private static StationeryValues ValuesOf(Stationery? row) => row is null
        ? StationeryValues.None
        : new StationeryValues(row.Design, row.Layout, row.LogoSize, row.AccentColor, row.Signature, row.FooterColumns is null ? null : JsonSerializer.Deserialize<List<string>>(row.FooterColumns));

    /// <summary>The input checked and cleaned: every value one of its choices, a colour a colour; empty is null (the default).</summary>
    internal static StationeryValues Check(StationeryInput input)
    {
        static string? Choice(string? value, IReadOnlyList<string> choices, string field)
        {
            var text = value?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            return choices.Contains(text) ? text : throw new BizException("invalid", "company.Error.Choice") { Field = field };
        }

        var accent = input.AccentColor?.Trim();
        if (string.IsNullOrEmpty(accent))
        {
            accent = null;
        }
        else if (!Rendering.DocumentDesigns.IsColour(accent))
        {
            throw new BizException("invalid_color", "company.Error.Color") { Field = AccentColorField };
        }

        var signature = input.Signature?.Trim();
        if (signature is { Length: > Stationery.SignatureLength })
        {
            throw new BizException("too_long", "company.Error.TooLong", Stationery.SignatureLength) { Field = SignatureField };
        }

        var footer = input.FooterColumns?.Select(c => (c ?? string.Empty).ReplaceLineEndings("\n").Trim()).ToList();
        while (footer is { Count: > 0 } && footer[^1].Length == 0)
        {
            footer.RemoveAt(footer.Count - 1);
        }

        if (footer is { Count: > StationeryChoices.MaxFooterColumns })
        {
            throw new BizException("too_many", "company.Error.FooterColumns", StationeryChoices.MaxFooterColumns) { Field = FooterField };
        }

        if (footer is not null && footer.Any(c => c.Length > Stationery.FooterColumnLength))
        {
            throw new BizException("too_long", "company.Error.TooLong", Stationery.FooterColumnLength) { Field = FooterField };
        }

        // the footer stands on every page: with more lines than these no room is left for the document, and it cannot be drawn
        if (footer is not null && footer.Any(c => c.Split('\n').Count(l => !string.IsNullOrWhiteSpace(l)) > Stationery.FooterLines))
        {
            throw new BizException("too_many", "company.Error.FooterLines", Stationery.FooterLines) { Field = FooterField };
        }

        return new StationeryValues(
            Choice(input.Design, StationeryChoices.Designs, DesignField),
            Choice(input.Layout, StationeryChoices.Layouts, LayoutField),
            Choice(input.LogoSize, StationeryChoices.LogoSizes, LogoSizeField),
            accent?.ToLowerInvariant(),
            string.IsNullOrEmpty(signature) ? null : signature,
            footer is { Count: > 0 } ? footer : null);
    }
}
