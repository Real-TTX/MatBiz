using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Companies;

/// <summary>
/// The companies and their master data (K-02): create, change with a revision, take out of use and back; a company is never deleted. The
/// bank accounts and the logo are those of the actor's company. Rights: reading the own company is for every member, changing it needs
/// <see cref="KernelRights.CompanyManage"/>, every other company and creating and taking out of use need an administrator.
/// </summary>
public sealed partial class CompanyService
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IEnumerable<ICompanySetupStep> _steps;

    // the context is internal, so the constructor is too: KernelServices registers a factory
    internal CompanyService(IBizHost host, KernelDbContext db, IEnumerable<ICompanySetupStep> steps)
    {
        _host = host;
        _db = db;
        _steps = steps;
    }

    // ------------------------------------------------------------------------------------------------------------- companies

    /// <summary>All companies of the installation, by name (only for an administrator).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<CompanyListItemDto>> ListAsync(CompanyQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        RequireAdmin();
        var page = (query.Page ?? new PageQuery()).Normalized();
        var all = _db.Set<Company>().AsNoTracking();
        var matching = all;
        if (query.Active is { } active)
        {
            matching = matching.Where(c => c.IsActive == active);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            foreach (var word in query.Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var pattern = "%" + Like(word) + "%";
                matching = matching.Where(c => EF.Functions.ILike(c.Name, pattern, "\\")
                                               || EF.Functions.ILike(c.Slug, pattern, "\\")
                                               || (c.City != null && EF.Functions.ILike(c.City, pattern, "\\")));
            }
        }

        var total = await all.CountAsync(ct);
        var count = await matching.CountAsync(ct);
        var rows = await matching.OrderBy(c => c.Name).ThenBy(c => c.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return new PageResult<CompanyListItemDto>(
            [.. rows.Select(c => new CompanyListItemDto(c.AppId, c.Name, c.Slug, c.City, c.Country, c.IsActive))],
            total,
            count,
            page.Page,
            page.PageSize);
    }

    /// <summary>
    /// One company with its bank accounts: the actor's own for every member, any for an administrator; null when there is none with this id
    /// or the actor may not see it.
    /// </summary>
    public async Task<CompanyDto?> GetAsync(Guid appId, CancellationToken ct = default)
    {
        var actor = _host.Actor;
        var company = await _db.Set<Company>().AsNoTracking().FirstOrDefaultAsync(c => c.AppId == appId, ct);
        if (company is null || (!actor.IsAdmin && company.Id != actor.CompanyId))
        {
            return null;
        }

        return await DtoAsync(company, ct);
    }

    /// <summary>The key of a company (what <c>BizActor.CompanyId</c> carries); null when there is none with this id.</summary>
    public async Task<long?> IdOfAsync(Guid appId, CancellationToken ct = default)
    {
        var id = await _db.Set<Company>().AsNoTracking().Where(c => c.AppId == appId).Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);
        return id;
    }

    /// <summary>How many companies <paramref name="personId"/> created (only an administrator): the quota <c>companies</c> of the platform (C-01).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<int> CountCreatedByAsync(long personId, CancellationToken ct = default)
    {
        RequireAdmin();
        return await _db.Set<Company>().AsNoTracking().CountAsync(c => c.CreateUserId == personId, ct);
    }

    /// <summary>
    /// Creates a company (only an administrator), publishes <see cref="CompanyEvents.Created"/> and runs every <see cref="ICompanySetupStep"/>
    /// in the new company. Without a slug it is made from the name, with a number when that one is taken.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, or a rule of the input at its field (<c>required</c>, <c>too_long</c>, <c>invalid</c>, <c>taken</c>).</exception>
    public async Task<CompanyDto> CreateAsync(CompanyInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireAdmin();
        var company = new Company { AppId = Guid.CreateVersion7() };
        Apply(company, input);
        company.Slug = await SlugForAsync(input.Slug, company.Name, exceptId: null, ct);

        var actor = _host.Actor;
        await using (var tx = await _db.Database.BeginTransactionAsync(ct))
        {
            _db.Add(company);
            await _db.SaveChangesAsync(ct);

            // the event belongs to the new company (its webhooks, its change stream)
            using (_host.RunAs(actor with { CompanyId = company.Id }))
            {
                _db.Publish(CompanyEvents.Created, CompanyEvents.Version, Event(company));
                await _db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
        }

        foreach (var step in _steps.OrderBy(s => s.Order))
        {
            using (_host.RunAs(actor with { CompanyId = company.Id }))
            {
                await step.RunAsync(company.Id, ct);
            }
        }

        return await DtoAsync(company, ct);
    }

    /// <summary>
    /// Changes the master data of a company and publishes <see cref="CompanyEvents.Changed"/>: the actor's own with
    /// <see cref="KernelRights.CompanyManage"/>, any other only as an administrator. An empty slug keeps the one the company has.
    /// </summary>
    /// <param name="appId">The company.</param>
    /// <param name="input">The master data.</param>
    /// <param name="revision">The revision the caller saw; another one stored now is a <see cref="BizConflictException"/>. Null checks nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>, or a rule of the input at its field.</exception>
    public async Task<CompanyDto> SaveAsync(Guid appId, CompanyInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var company = await FindForChangeAsync(appId, ct);
        _db.ExpectRevision(company, revision);
        Apply(company, input);
        if (!string.IsNullOrWhiteSpace(input.Slug))
        {
            company.Slug = await SlugForAsync(input.Slug, company.Name, company.Id, ct);
        }

        await SaveWithEventAsync(company, CompanyEvents.Changed, ct);
        return await DtoAsync(company, ct);
    }

    /// <summary>
    /// Takes a company out of use (<paramref name="active"/> false, publishes <see cref="CompanyEvents.Deactivated"/>) or back into it
    /// (publishes <see cref="CompanyEvents.Changed"/>); only an administrator. Its data stay; an inactive company is offered to nobody.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<CompanyDto> SetActiveAsync(Guid appId, bool active, CancellationToken ct = default)
    {
        RequireAdmin();
        var company = await _db.Set<Company>().FirstOrDefaultAsync(c => c.AppId == appId, ct) ?? throw NotFound();
        if (company.IsActive != active)
        {
            company.IsActive = active;
            await SaveWithEventAsync(company, active ? CompanyEvents.Changed : CompanyEvents.Deactivated, ct);
        }

        return await DtoAsync(company, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- bank accounts

    /// <summary>The bank accounts of the actor's company, the default first, then by their order; none without a company.</summary>
    public async Task<IReadOnlyList<BankAccountDto>> BankAccountsAsync(CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null)
        {
            return [];
        }

        var accounts = await OrderedAccounts(_db.Set<CompanyBankAccount>().AsNoTracking()).ToListAsync(ct);
        return [.. accounts.Select(ToDto)];
    }

    /// <summary>
    /// Creates (<see cref="BankAccountInput.Id"/> null) or changes a bank account of the actor's company. The first account is the default;
    /// one marked as default takes that from every other; the default stays one until another takes it.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>invalid_iban</c>, <c>invalid_bic</c>, <c>taken</c>, <c>too_long</c>.</exception>
    public async Task<BankAccountDto> SaveBankAccountAsync(BankAccountInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var company = await RequireManageAsync(ct);

        var iban = Iban.Normalize(input.Iban);
        if (iban.Length == 0)
        {
            throw new BizException("required", "company.Error.IbanRequired") { Field = nameof(BankAccountInput.Iban) };
        }

        if (!Iban.IsValid(iban))
        {
            throw new BizException("invalid_iban", "company.Error.Iban") { Field = nameof(BankAccountInput.Iban) };
        }

        var bic = Bic.Normalize(input.Bic);
        if (bic.Length > 0 && !Bic.IsValid(bic))
        {
            throw new BizException("invalid_bic", "company.Error.Bic") { Field = nameof(BankAccountInput.Bic) };
        }

        var label = Text(input.Label, Company.TextLength, nameof(BankAccountInput.Label));
        var bankName = Text(input.BankName, Company.TextLength, nameof(BankAccountInput.BankName));
        var holder = Text(input.AccountHolder, Company.TextLength, nameof(BankAccountInput.AccountHolder));

        var accounts = await _db.Set<CompanyBankAccount>().ToListAsync(ct);
        CompanyBankAccount account;
        if (input.Id is { } id)
        {
            account = accounts.FirstOrDefault(a => a.AppId == id) ?? throw NotFound("company.Error.BankAccountNotFound");
            _db.ExpectRevision(account, revision);
        }
        else
        {
            account = new CompanyBankAccount
            {
                AppId = Guid.CreateVersion7(),
                SortOrder = input.SortOrder ?? (accounts.Count == 0 ? 1 : accounts.Max(a => a.SortOrder) + 1),
            };
            _db.Add(account);
        }

        if (accounts.Any(a => a != account && a.Iban == iban))
        {
            throw new BizException("taken", "company.Error.IbanTaken") { Field = nameof(BankAccountInput.Iban) };
        }

        account.Label = label;
        account.BankName = bankName;
        account.Iban = iban;
        account.Bic = bic.Length == 0 ? null : bic;
        account.AccountHolder = holder;
        if (input.Id is not null && input.SortOrder is { } order)
        {
            account.SortOrder = order;
        }

        var others = accounts.Where(a => a != account).ToList();
        if (input.IsDefault || others.Count == 0 || !others.Any(a => a.IsDefault) && !account.IsDefault)
        {
            account.IsDefault = true;
        }

        if (account.IsDefault)
        {
            foreach (var other in others.Where(a => a.IsDefault))
            {
                other.IsDefault = false;
            }
        }

        await SaveWithEventAsync(company, CompanyEvents.Changed, ct);
        return ToDto(account);
    }

    /// <summary>Deletes a bank account of the actor's company; when it was the default, the next one in order becomes it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteBankAccountAsync(Guid appId, long? revision = null, CancellationToken ct = default)
    {
        var company = await RequireManageAsync(ct);
        var accounts = await _db.Set<CompanyBankAccount>().ToListAsync(ct);
        var account = accounts.FirstOrDefault(a => a.AppId == appId) ?? throw NotFound("company.Error.BankAccountNotFound");
        _db.ExpectRevision(account, revision);
        _db.Remove(account);
        if (account.IsDefault && OrderedAccounts(accounts.Where(a => a != account).AsQueryable()).FirstOrDefault() is { } next)
        {
            next.IsDefault = true;
        }

        await SaveWithEventAsync(company, CompanyEvents.Changed, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- logo

    /// <summary>The logo of the actor's company; null when it has none or the actor works in no company.</summary>
    public async Task<CompanyLogoDto?> LogoAsync(CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null)
        {
            return null;
        }

        var logo = await _db.Set<CompanyLogo>().AsNoTracking().FirstOrDefaultAsync(ct);
        return logo is null ? null : new CompanyLogoDto(logo.Content, logo.ContentType, logo.Sha256, logo.Width, logo.Height);
    }

    /// <summary>
    /// Sets the logo of the actor's company: at most 1 MB and 4000 pixels a side, a PNG, a JPEG or an SVG recognised by its bytes (never by a file
    /// name), an SVG without a script or an <c>on…=</c> attribute. One the paper cannot draw is refused here: no issue shall fail at it.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, at the field <c>Logo</c>: <c>required</c>, <c>too_large</c>, <c>not_an_image</c>, <c>unsafe_svg</c>.</exception>
    public async Task<CompanyLogoDto> SetLogoAsync(byte[] content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var company = await RequireManageAsync(ct);
        var info = LogoImage.Inspect(content);
        switch (info.Verdict)
        {
            case LogoVerdict.Empty:
                throw new BizException("required", "company.Error.LogoRequired") { Field = LogoField };
            case LogoVerdict.TooLarge:
                throw new BizException("too_large", "company.Error.LogoTooLarge", LogoImage.MaxBytes / 1024 / 1024) { Field = LogoField };
            case LogoVerdict.TooManyPixels:
                throw new BizException("too_large", "company.Error.LogoPixels", LogoImage.MaxSide) { Field = LogoField };
            case LogoVerdict.Image when !Rendering.LetterFrame.CanDraw(new Rendering.LogoImage(content, info.ContentType == LogoImage.Svg)):
            case LogoVerdict.NotAnImage:
                throw new BizException("not_an_image", "company.Error.LogoNotImage") { Field = LogoField };
            case LogoVerdict.UnsafeSvg:
                throw new BizException("unsafe_svg", "company.Error.LogoUnsafe") { Field = LogoField };
        }

        // one row per company: a removed logo comes back to life
        var logo = await _db.Set<CompanyLogo>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).FirstOrDefaultAsync(ct);
        if (logo is null)
        {
            logo = new CompanyLogo();
            _db.Add(logo);
        }
        else if (logo.UpdateState == UpdateState.Deleted)
        {
            logo.UpdateState = UpdateState.Updated;
        }

        logo.Content = content;
        logo.ContentType = info.ContentType!;
        logo.Sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        logo.Width = info.Width;
        logo.Height = info.Height;
        await SaveWithEventAsync(company, CompanyEvents.Changed, ct);
        return new CompanyLogoDto(logo.Content, logo.ContentType, logo.Sha256, logo.Width, logo.Height);
    }

    /// <summary>Removes the logo of the actor's company (nothing happens when it has none).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task RemoveLogoAsync(CancellationToken ct = default)
    {
        var company = await RequireManageAsync(ct);
        var logo = await _db.Set<CompanyLogo>().FirstOrDefaultAsync(ct);
        if (logo is null)
        {
            return;
        }

        _db.Remove(logo);
        await SaveWithEventAsync(company, CompanyEvents.Changed, ct);
    }

    /// <summary>The name of the field of the logo in errors.</summary>
    public const string LogoField = "Logo";

    // ------------------------------------------------------------------------------------------------------------- the rest

    /// <summary>The DTO of <paramref name="company"/>, its bank accounts and logo read in that company.</summary>
    internal async Task<CompanyDto> DtoAsync(Company company, CancellationToken ct)
    {
        var actor = _host.Actor;
        using var scope = actor.CompanyId == company.Id ? null : _host.RunAs(actor with { CompanyId = company.Id });
        var accounts = await OrderedAccounts(_db.Set<CompanyBankAccount>().AsNoTracking()).ToListAsync(ct);
        var hasLogo = await _db.Set<CompanyLogo>().AsNoTracking().AnyAsync(ct);
        return new CompanyDto
        {
            Id = company.AppId,
            Name = company.Name,
            NameLine2 = company.NameLine2,
            Slug = company.Slug,
            Manager = company.Manager,
            Street = company.Street,
            PostalCode = company.PostalCode,
            City = company.City,
            Country = company.Country,
            Email = company.Email,
            Phone = company.Phone,
            Website = company.Website,
            ContactName = company.ContactName,
            ContactPhone = company.ContactPhone,
            ContactEmail = company.ContactEmail,
            TaxNumber = company.TaxNumber,
            VatId = company.VatId,
            Register = company.Register,
            SmallBusiness = company.SmallBusiness,
            Currency = company.Currency,
            Language = company.Language,
            TimeZone = company.TimeZone,
            IsActive = company.IsActive,
            BankAccounts = [.. accounts.Select(ToDto)],
            SenderLine = SenderLine.Build(company.Name, company.Street, company.PostalCode, company.City),
            HasLogo = hasLogo,
            Revision = company.Revision,
        };
    }

    /// <summary>The company of the actor, as a DTO; <c>no_company</c> without one.</summary>
    internal async Task<CompanyDto> CurrentAsync(CancellationToken ct)
    {
        var id = _host.Actor.CompanyId ?? throw NoCompany();
        var company = await _db.Set<Company>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw NoCompany();
        return await DtoAsync(company, ct);
    }

    private async Task<Company> FindForChangeAsync(Guid appId, CancellationToken ct)
    {
        var actor = _host.Actor;
        var company = await _db.Set<Company>().FirstOrDefaultAsync(c => c.AppId == appId, ct);
        if (company is not null && company.Id == actor.CompanyId)
        {
            return actor.Has(KernelRights.CompanyManage) ? company : throw Forbidden();
        }

        if (!actor.IsAdmin)
        {
            throw company is null ? NotFound() : Forbidden();
        }

        return company ?? throw NotFound();
    }

    /// <summary>The actor's company, tracked, when the actor may change its master data.</summary>
    private async Task<Company> RequireManageAsync(CancellationToken ct)
    {
        var actor = _host.Actor;
        var id = actor.CompanyId ?? throw NoCompany();
        if (!actor.Has(KernelRights.CompanyManage))
        {
            throw Forbidden();
        }

        return await _db.Set<Company>().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw NoCompany();
    }

    private void RequireAdmin()
    {
        if (!_host.Actor.IsAdmin)
        {
            throw Forbidden();
        }
    }

    /// <summary>Publishes <paramref name="type"/> for <paramref name="company"/>, in that company, and saves everything with it.</summary>
    private async Task SaveWithEventAsync(Company company, string type, CancellationToken ct)
    {
        var actor = _host.Actor;
        using var scope = actor.CompanyId == company.Id ? null : _host.RunAs(actor with { CompanyId = company.Id });
        _db.Publish(type, CompanyEvents.Version, Event(company));
        await _db.SaveChangesAsync(ct);
    }

    private static CompanyEvent Event(Company company) => new(company.AppId, company.Name, company.Slug, company.IsActive);

    private async Task<string> SlugForAsync(string? wanted, string name, long? exceptId, CancellationToken ct)
    {
        var companies = _db.Set<Company>().AsNoTracking().Where(c => exceptId == null || c.Id != exceptId);
        if (!string.IsNullOrWhiteSpace(wanted))
        {
            var slug = wanted.Trim();
            if (!Slug.IsValid(slug))
            {
                throw new BizException("invalid", "company.Error.Slug", Slug.MaxLength) { Field = nameof(CompanyInput.Slug) };
            }

            return await companies.AnyAsync(c => c.Slug == slug, ct)
                ? throw new BizException("taken", "company.Error.SlugTaken") { Field = nameof(CompanyInput.Slug) }
                : slug;
        }

        var stem = Slug.From(name);
        var taken = await companies.Where(c => c.Slug.StartsWith(stem)).Select(c => c.Slug).ToListAsync(ct);
        for (var n = 1; ; n++)
        {
            var candidate = Slug.Numbered(stem, n);
            if (!taken.Contains(candidate, StringComparer.Ordinal))
            {
                return candidate;
            }
        }
    }

    /// <summary>Checks the input and writes it to <paramref name="company"/> (everything but the slug).</summary>
    private static void Apply(Company company, CompanyInput input)
    {
        var name = Text(input.Name, Company.NameLength, nameof(CompanyInput.Name));
        if (name is null)
        {
            throw new BizException("required", "company.Error.NameRequired") { Field = nameof(CompanyInput.Name) };
        }

        var country = Text(input.Country, 2, nameof(CompanyInput.Country))?.ToUpperInvariant() ?? CompanyDefaults.Country;
        if (!country.All(c => c is >= 'A' and <= 'Z') || country.Length != 2)
        {
            throw new BizException("invalid", "company.Error.Country") { Field = nameof(CompanyInput.Country) };
        }

        var currency = Text(input.Currency, 3, nameof(CompanyInput.Currency))?.ToUpperInvariant() ?? TaxProfiles.Find(country)?.Currency ?? CompanyDefaults.Currency;

        // a new country brings its currency when the company kept the one its old country preset (X-04: DE/EUR changed to CH gives CHF); a
        // currency chosen on purpose stays, and a second save with the same country can still set EUR
        if (company.Id != 0 && country != company.Country && currency == company.Currency
            && TaxProfiles.Find(company.Country)?.Currency == company.Currency && TaxProfiles.Find(country)?.Currency is { } own)
        {
            currency = own;
        }
        if (!currency.All(c => c is >= 'A' and <= 'Z') || currency.Length != 3)
        {
            throw new BizException("invalid", "company.Error.Currency") { Field = nameof(CompanyInput.Currency) };
        }

        var language = Text(input.Language, 10, nameof(CompanyInput.Language))?.ToLowerInvariant() ?? CompanyDefaults.Language;
        if (!BizLanguages.IsSupported(language))
        {
            throw new BizException("invalid", "company.Error.Language") { Field = nameof(CompanyInput.Language) };
        }

        var timeZone = Text(input.TimeZone, 64, nameof(CompanyInput.TimeZone)) ?? CompanyDefaults.TimeZone;
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _))
        {
            throw new BizException("invalid", "company.Error.TimeZone") { Field = nameof(CompanyInput.TimeZone) };
        }

        var vatId = VatId.Normalize(input.VatId);
        if (vatId.Length > 0 && !VatId.LooksValid(vatId))
        {
            throw new BizException("invalid_vat_id", "company.Error.VatId") { Field = nameof(CompanyInput.VatId) };
        }

        company.Name = name;
        company.NameLine2 = Text(input.NameLine2, Company.TextLength, nameof(CompanyInput.NameLine2));
        company.Manager = Text(input.Manager, Company.TextLength, nameof(CompanyInput.Manager));
        company.Street = Text(input.Street, Company.TextLength, nameof(CompanyInput.Street));
        company.PostalCode = Text(input.PostalCode, Company.ShortLength, nameof(CompanyInput.PostalCode));
        company.City = Text(input.City, Company.TextLength, nameof(CompanyInput.City));
        company.Country = country;
        company.Email = Email(input.Email, nameof(CompanyInput.Email));
        company.Phone = Text(input.Phone, Company.ShortLength, nameof(CompanyInput.Phone));
        company.Website = Text(input.Website, Company.TextLength, nameof(CompanyInput.Website));
        company.ContactName = Text(input.ContactName, Company.TextLength, nameof(CompanyInput.ContactName));
        company.ContactPhone = Text(input.ContactPhone, Company.ShortLength, nameof(CompanyInput.ContactPhone));
        company.ContactEmail = Email(input.ContactEmail, nameof(CompanyInput.ContactEmail));
        company.TaxNumber = Text(input.TaxNumber, Company.ShortLength, nameof(CompanyInput.TaxNumber));
        company.VatId = vatId.Length == 0 ? null : vatId;
        company.Register = Text(input.Register, Company.TextLength, nameof(CompanyInput.Register));
        company.SmallBusiness = input.SmallBusiness;
        company.Currency = currency;
        company.Language = language;
        company.TimeZone = timeZone;
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    private static string? Email(string? value, string field)
    {
        var email = Text(value, Company.TextLength, field);
        return email is null || EmailRegex().IsMatch(email) ? email : throw new BizException("invalid", "company.Error.Email") { Field = field };
    }

    /// <summary>The text trimmed, null when empty; longer than <paramref name="max"/> is <c>too_long</c> at <paramref name="field"/>.</summary>
    private static string? Text(string? value, int max, string field)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length > max ? throw new BizException("too_long", "company.Error.TooLong", max) { Field = field } : text;
    }

    private static IQueryable<CompanyBankAccount> OrderedAccounts(IQueryable<CompanyBankAccount> accounts) =>
        accounts.OrderByDescending(a => a.IsDefault).ThenBy(a => a.SortOrder).ThenBy(a => a.Id);

    private static BankAccountDto ToDto(CompanyBankAccount a) =>
        new(a.AppId, a.Label, a.BankName, a.Iban, a.Bic, a.AccountHolder, a.IsDefault, a.SortOrder, a.Revision);

    private static string Like(string word) =>
        word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    internal static BizException Forbidden() => new("forbidden", "company.Error.Forbidden");

    internal static BizException NoCompany() => new("no_company", "kernel.Error.NoCompany");

    internal static BizException NotFound(string textKey = "company.Error.NotFound") => new("not_found", textKey);
}
