using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>
/// The links to a document for somebody without an account (V-11, after generation 2's <c>ShareService</c>): made and revoked by who may write the type of the
/// document, read by whoever has the link. The reading half (<see cref="ResolveAsync"/> and what follows it) checks no right: the token is the proof, it finds the
/// company, and nothing but this one document is read there.
/// </summary>
/// <remarks>
/// The token is in nothing but the row and the link: no log, no audit, no event. Whoever may only read the type, or may not see the prices on the paper, sees that there
/// is a share, never its link.
/// </remarks>
public sealed class DocumentShareService
{
    /// <summary>The setting: how many days a new link works.</summary>
    public const string DaysSetting = "doc.share.days";

    /// <summary>The days when the setting says nothing.</summary>
    public const int DefaultDays = 30;

    /// <summary>The most days a link works.</summary>
    public const int MaxDays = 365;

    /// <summary>The fewest characters of a password.</summary>
    public const int MinPassword = 6;

    /// <summary>The most characters of a password.</summary>
    public const int MaxPassword = 100;

    /// <summary>How many pages a link shows as pictures (never more than <see cref="IDocumentOutput.MaxPreviewPages"/>); the PDF has them all.</summary>
    public const int SharedPages = 10;

    /// <summary>The path of the page of a link.</summary>
    public const string Path = "/s/";

    /// <summary>The id of the list of all links of a company (saved views).</summary>
    public const string ListId = "kernel.shares";

    /// <summary>The page of that list.</summary>
    public const string ListPage = "/company/shares";

    /// <summary>The filter of that list by <see cref="ShareState"/>.</summary>
    public const string StateFilter = "state";

    private const int PageDpi = 130;

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly DispatchDocuments _documents;
    private readonly IDocumentTypes _types;
    private readonly IKernelSettings _settings;
    private readonly ICompanyReader _companies;
    private readonly ShareLock _lock;

    internal DocumentShareService(IBizHost host, KernelDbContext db, DispatchDocuments documents, IDocumentTypes types, IKernelSettings settings, ICompanyReader companies, ShareLock shareLock)
    {
        _host = host;
        _db = db;
        _documents = documents;
        _types = types;
        _settings = settings;
        _companies = companies;
        _lock = shareLock;
    }

    /// <summary>Whether links can be made at all: the installation says under which address it is reached from outside.</summary>
    public bool CanShare => KernelSettings.PublicUrlOf(_settings) is not null;

    /// <summary>How many days a new link works in the company.</summary>
    public int Days => Math.Clamp(_settings.GetInt(DaysSetting, DefaultDays), 1, MaxDays);

    private DateTime Now => _host.Clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------------------------------------------------- in the company

    /// <summary>Whether the one who acts may make and see links to the document: they may write its type, and its paper shows no price they may not see.</summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>module_off</c>, <c>forbidden</c>.</exception>
    public async Task<bool> MayShareAsync(Guid documentAppId, CancellationToken ct = default)
    {
        var type = await _documents.TypeAsync(documentAppId, write: false, ct);
        return _host.Actor.Has(type.WritePermission) && !await _documents.HidesPricesAsync(documentAppId, type, ct);
    }

    /// <summary>Makes a link to an issued document.</summary>
    /// <exception cref="BizException">
    /// <c>not_found</c>, <c>module_off</c>, <c>forbidden</c>, <c>not_sendable</c>, <c>document_not_issued</c>, <c>document_cancelled</c>, <c>public_url_missing</c>; at its field
    /// <c>too_long</c>, <c>too_short</c>, <c>invalid</c>.
    /// </exception>
    public async Task<ShareDto> CreateAsync(Guid documentAppId, ShareInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (document, type) = await _documents.SendableAsync(documentAppId, ct);
        if (await _documents.HidesPricesAsync(documentAppId, type, ct))
        {
            // the link would show them
            _host.Actor.Demand(type.PaperPricesPermission!);
        }

        var share = Add(document, input);
        await _db.SaveChangesAsync(ct);
        return ToDto(share, DocumentPhase.Issued, withLink: true);
    }

    /// <summary>Adds a share to the context without saving it; the caller has checked the right and the document.</summary>
    internal DocumentShare Add(DocumentDto document, ShareInput input)
    {
        if (!CanShare)
        {
            throw NoPublicUrl();
        }

        // as it was typed, blanks included; one of blanks only would be no password at all
        var password = string.IsNullOrEmpty(input.Password) ? null : input.Password;
        if (password is not null && (password.Length < MinPassword || string.IsNullOrWhiteSpace(password)))
        {
            throw new BizException("too_short", "dispatch.Error.PasswordShort", MinPassword) { Field = nameof(ShareInput.Password) };
        }

        if (password is { Length: > MaxPassword })
        {
            throw new BizException("too_long", "dispatch.Error.TooLong", MaxPassword) { Field = nameof(ShareInput.Password) };
        }

        var days = input.Days ?? Days;
        if (days is < 1 or > MaxDays)
        {
            throw new BizException("invalid", "dispatch.Error.Days", MaxDays) { Field = nameof(ShareInput.Days) };
        }

        var share = new DocumentShare
        {
            AppId = Guid.CreateVersion7(),

            // random through and through: an id with the time in it could be guessed
            Token = Guid.NewGuid(),
            DocumentAppId = document.Id,
            Title = Short(input.Title, DocumentShare.TitleLength, nameof(ShareInput.Title)),
            Message = Short(input.Message, DocumentShare.MessageLength, nameof(ShareInput.Message)),
            RecipientName = Short(input.RecipientName, DocumentShare.NameLength, nameof(ShareInput.RecipientName)),
            ExpiresDate = Now.AddDays(days),
            PasswordHash = password is null ? null : ShareLock.Hash(password),
        };
        _db.Add(share);
        _db.Publish(DocumentEvents.Shared, DocumentEvents.Version, new DocumentSharedEvent(document.Id, document.TypeId, document.Number, share.AppId, share.ExpiresDate, share.PasswordHash is not null));
        return share;
    }

    /// <summary>The shares of a document, newest first; the link only for who may make one (<see cref="MayShareAsync"/>).</summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>module_off</c>, <c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<ShareDto>> ListAsync(Guid documentAppId, CancellationToken ct = default)
    {
        var links = await MayShareAsync(documentAppId, ct);
        var phase = await _db.Set<Document>().AsNoTracking().Where(d => d.AppId == documentAppId).Select(d => d.Phase).FirstAsync(ct);
        var shares = await _db.Set<DocumentShare>().AsNoTracking().Where(s => s.DocumentAppId == documentAppId).OrderByDescending(s => s.Id).ToListAsync(ct);
        return [.. shares.Select(s => ToDto(s, phase, links))];
    }

    /// <summary>Every share of the company, for who manages it. It names the document only to who may read its type, and never shows a link.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c> (needs <c>kernel.company.manage</c>).</exception>
    public async Task<PageResult<ShareListItem>> ListAllAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _documents.RequireCompany();
        _host.Actor.Demand(KernelRights.CompanyManage);
        var page = await ListRunner.RunAsync(_db.Set<DocumentShare>().AsNoTracking(), request, Spec(), s => s, ct);
        var ids = page.Items.Select(s => s.DocumentAppId).Distinct().ToList();
        var documents = await _db.Set<Document>().AsNoTracking().Where(d => ids.Contains(d.AppId)).Select(d => new { d.AppId, d.TypeId, d.Number, d.Phase }).ToDictionaryAsync(d => d.AppId, ct);
        var items = page.Items.Select(s =>
        {
            var document = documents.GetValueOrDefault(s.DocumentAppId);
            var type = _types.Find(document?.TypeId)?.Definition;
            var reads = type is not null && Readable().Contains(type.Id);
            return new ShareListItem
            {
                Id = s.AppId,
                DocumentId = s.DocumentAppId,
                TypeName = type is null ? document?.TypeId ?? string.Empty : Text.In(_host.Actor.Language, type.NameKey),
                Number = reads ? document?.Number : null,
                Href = reads && type?.PagePath is { } path ? path + "/Details?id=" + s.DocumentAppId.ToString("D") : null,
                RecipientName = s.RecipientName,
                State = StateOf(s, document?.Phase ?? DocumentPhase.Cancelled),
                HasPassword = s.PasswordHash is not null,
                Created = s.CreateDate,
                Expires = s.ExpiresDate,
                ViewCount = s.ViewCount,
                LastView = s.LastViewDate,
            };
        });
        return new PageResult<ShareListItem>([.. items], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>What the list of all shares offers.</summary>
    public ListDefinitionDto ListDefinition() => Spec().Describe(_host.Actor.Language);

    /// <summary>Revokes a share; one that is revoked stays as it is. For who may write the type of its document or manages the company.</summary>
    /// <param name="shareId">The share.</param>
    /// <param name="documentAppId">Its document, when the caller names one; another one's share is not found then.</param>
    /// <param name="ct">Stops the call.</param>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>, <c>forbidden</c>.</exception>
    public async Task<ShareDto> RevokeAsync(Guid shareId, Guid? documentAppId = null, CancellationToken ct = default)
    {
        _documents.RequireCompany();
        var share = await _db.Set<DocumentShare>().FirstOrDefaultAsync(s => s.AppId == shareId, ct);
        if (share is null || (documentAppId is { } wanted && share.DocumentAppId != wanted))
        {
            throw new BizException("not_found", "dispatch.Error.ShareNotFound");
        }

        var document = await _db.Set<Document>().AsNoTracking().Where(d => d.AppId == share.DocumentAppId).Select(d => new { d.TypeId, d.Phase }).FirstOrDefaultAsync(ct);
        var writes = _types.Find(document?.TypeId)?.Definition is { } type && _host.Actor.Has(type.WritePermission);
        if (!writes)
        {
            _host.Actor.Demand(KernelRights.CompanyManage);
        }

        if (share.RevokedDate is null)
        {
            share.RevokedDate = Now;
            await _db.SaveChangesAsync(ct);
        }

        return ToDto(share, document?.Phase ?? DocumentPhase.Cancelled, withLink: false);
    }

    // ------------------------------------------------------------------------------------------------------------- for who has the link

    /// <summary>
    /// What the link with <paramref name="token"/> leads to. The document is only in it when the share is active and, with a password,
    /// <paramref name="ticket"/> opens it.
    /// </summary>
    public async Task<SharedDocumentDto> ResolveAsync(Guid token, string? ticket, CancellationToken ct = default)
    {
        if (await FindAsync(token, ct) is not { } found)
        {
            return SharedDocumentDto.Unknown;
        }

        using var system = _host.RunAs(BizActor.System(found.CompanyId));
        var company = await _companies.CurrentAsync(ct);
        var shared = new SharedDocumentDto { State = found.State, Language = found.Language, CompanyName = company.Name, HasLogo = company.HasLogo };
        if (found.State != ShareState.Active)
        {
            return shared;
        }

        if (!Opens(found.Share, ticket))
        {
            return shared with { NeedsPassword = true, LockedMinutes = _lock.LockedMinutes(found.Share.AppId) };
        }

        var document = await _documents.ReadAsync(found.Share.DocumentAppId, ct) ?? throw DocumentService.NotFound();
        var format = DocFmt.For(found.Language);
        return shared with
        {
            Document = new SharedDocumentContentDto
            {
                Title = found.Share.Title ?? (Text.In(found.Language, found.Type.NameKey) + " " + document.Number).Trim(),
                Message = found.Share.Message,
                Date = format.Date(document.DocumentDate),
                Amount = AmountOf(document, found.Type, format),
                DueDate = found.Type.HasDueDate && document.DueDate is { } due ? format.Date(due) : null,
                ValidUntil = found.Type.HasValidUntil && document.ValidUntil is { } until ? format.Date(until) : null,
                PageCount = await PagesAsync(document.Id, ct),
                HasXml = document.EInvoiceFormat != EInvoiceFormat.None,
            },
        };
    }

    /// <summary>
    /// Tries <paramref name="password"/> at the link. After ten wrong ones it takes none for a quarter of an hour, not even the right one.
    /// </summary>
    public async Task<ShareGate> CheckPasswordAsync(Guid token, string? password, CancellationToken ct = default)
    {
        if (await FindAsync(token, ct) is not { State: ShareState.Active, Share: { PasswordHash: { } hash } share })
        {
            return new ShareGate(false);
        }

        if (!_lock.TryEnter(share.AppId))
        {
            return new ShareGate(false, _lock.LockedMinutes(share.AppId));
        }

        if (password is null or { Length: 0 or > MaxPassword } || !ShareLock.Verify(password, hash))
        {
            return new ShareGate(false, _lock.LockedMinutes(share.AppId));
        }

        _lock.Forget(share.AppId);
        return new ShareGate(true, null, _lock.Ticket(share.AppId, hash), ShareLock.TicketFor);
    }

    /// <summary>
    /// One of the first <see cref="SharedPages"/> pages of the paper (PNG); null when the link shows nothing (unknown, not active, the password missing) or there is no such
    /// page. The link is looked at before every picture, also before one that was drawn already.
    /// </summary>
    public async Task<DocumentPreview?> PageAsync(Guid token, string? ticket, int page, CancellationToken ct = default) =>
        page is >= 1 and <= SharedPages
        && await OpenAsync(token, ticket, share => _documents.PicturesAsync(share.DocumentAppId, PageDpi, ct), ct) is { } paper
        && page <= paper.Png.Count
            ? new DocumentPreview(paper.Png[page - 1], page, paper.Pages, PageDpi)
            : null;

    /// <summary>The stored PDF, or with <paramref name="xml"/> the XML of the e-invoice; null when the link shows nothing or there is no such file.</summary>
    public Task<DocumentFile?> FileAsync(Guid token, string? ticket, bool xml, CancellationToken ct = default) =>
        OpenAsync(token, ticket, share => _documents.FileAsync(share.DocumentAppId, xml, ct), ct);

    /// <summary>The logo of the company of the link; null when there is none.</summary>
    public async Task<CompanyLogoDto?> LogoAsync(Guid token, CancellationToken ct = default)
    {
        if (await FindAsync(token, ct) is not { } found)
        {
            return null;
        }

        using var system = _host.RunAs(BizActor.System(found.CompanyId));
        return await _companies.LogoAsync(ct);
    }

    /// <summary>Somebody read the document with the link. It is no change of the share: no revision, no audit.</summary>
    public async Task CountViewAsync(Guid token, CancellationToken ct = default)
    {
        if (await FindAsync(token, ct) is not { State: ShareState.Active } found)
        {
            return;
        }

        using var system = _host.RunAs(BizActor.System(found.CompanyId));
        var now = Now;
        await _db.Set<DocumentShare>().Where(s => s.Id == found.Share.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ViewCount, x => x.ViewCount + 1).SetProperty(x => x.LastViewDate, now), ct);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>The amount of a document for the customer: what is to be paid, of a counter document what comes back; null for a type without prices.</summary>
    internal static string? AmountOf(DocumentDto document, DocumentTypeDefinition type, DocFmt format) =>
        type.ShowPrices ? format.Money(document.CounterOfId is null ? document.Totals.Payable : -document.Totals.Payable, document.Currency) : null;

    /// <summary>The link of a share; null while there is no public address.</summary>
    internal string? UrlOf(DocumentShare share) => KernelSettings.PublicUrlOf(_settings) is { } url ? url + Path + share.Token.ToString("D") : null;

    internal static BizException NoPublicUrl() => new("public_url_missing", "dispatch.Error.NoPublicUrl");

    private async Task<T?> OpenAsync<T>(Guid token, string? ticket, Func<DocumentShare, Task<T>> read, CancellationToken ct)
        where T : class
    {
        if (await FindAsync(token, ct) is not { State: ShareState.Active } found || !Opens(found.Share, ticket))
        {
            return null;
        }

        using var system = _host.RunAs(BizActor.System(found.CompanyId));
        try
        {
            return await read(found.Share);
        }
        catch (BizException)
        {
            // no such page, no e-invoice: for a reader without an account there is nothing there
            return null;
        }
    }

    /// <summary>How many pages the paper has; 0 when it cannot be drawn, and the page offers the PDF alone.</summary>
    private async Task<int> PagesAsync(Guid documentAppId, CancellationToken ct)
    {
        try
        {
            return (await _documents.PicturesAsync(documentAppId, PageDpi, ct)).Pages;
        }
        catch (BizException)
        {
            return 0;
        }
    }

    private bool Opens(DocumentShare share, string? ticket) => share.PasswordHash is not { } hash || _lock.Opens(ticket, share.AppId, hash);

    /// <summary>
    /// The share of a token with its document: null for a token nobody has, a share or a document that is gone, a company out of use and a module that is off, so that
    /// they all look the same from outside.
    /// </summary>
    private async Task<Found?> FindAsync(Guid token, CancellationToken ct)
    {
        if (token == Guid.Empty)
        {
            return null;
        }

        // the token names its company: one look across the companies at the unique token, then everything else inside that company
#pragma warning disable EF1003 // the schema is the host's fixed layout (BizDataOptions), never input; the value goes as a parameter
        var companies = await _db.Database
            .SqlQueryRaw<long>("SELECT \"CompanyId\" AS \"Value\" FROM \"" + _db.DatabaseSchema + "\".\"DocumentShare\" WHERE \"Token\" = {0}", token)
            .ToListAsync(ct);
#pragma warning restore EF1003
        if (companies.Count != 1)
        {
            return null;
        }

        var companyId = companies[0];
        using var system = _host.RunAs(BizActor.System(companyId));
        if (!await _db.Set<Company>().AsNoTracking().AnyAsync(c => c.Id == companyId && c.IsActive, ct)
            || await _db.Set<DocumentShare>().AsNoTracking().FirstOrDefaultAsync(s => s.Token == token, ct) is not { } share
            || await _db.Set<Document>().AsNoTracking().Where(d => d.AppId == share.DocumentAppId).Select(d => new { d.TypeId, d.Phase, d.Language }).FirstOrDefaultAsync(ct) is not { } document
            || _types.On(companyId).FirstOrDefault(t => t.Definition.Id == document.TypeId) is not { } type)
        {
            return null;
        }

        return new Found(companyId, share, type.Definition, BizLanguages.Normalize(document.Language), StateOf(share, document.Phase));
    }

    private ShareState StateOf(DocumentShare share, DocumentPhase phase) =>
        share.RevokedDate is not null ? ShareState.Revoked
        : phase != DocumentPhase.Issued ? ShareState.Cancelled
        : share.ExpiresDate <= Now ? ShareState.Expired
        : ShareState.Active;

    private ShareDto ToDto(DocumentShare share, DocumentPhase phase, bool withLink)
    {
        var state = StateOf(share, phase);
        return new ShareDto
        {
            Id = share.AppId,
            DocumentId = share.DocumentAppId,
            State = state,
            Title = share.Title,
            Message = share.Message,
            RecipientName = share.RecipientName,
            HasPassword = share.PasswordHash is not null,
            Url = withLink && state == ShareState.Active ? UrlOf(share) : null,
            Created = share.CreateDate,
            Expires = share.ExpiresDate,
            Revoked = share.RevokedDate,
            ViewCount = share.ViewCount,
            LastView = share.LastViewDate,
        };
    }

    private List<string> Readable() =>
        [.. _types.On(_host.Actor.CompanyId).Where(t => _host.Actor.Has(t.Definition.ReadPermission)).Select(t => t.Definition.Id)];

    private ListSpec<DocumentShare> Spec()
    {
        var now = Now;
        var readable = Readable();
        var documents = _db.Set<Document>().AsNoTracking();
        return new ListSpec<DocumentShare>
        {
            Id = ListId,
            Title = "dispatch.Shares.Title",
            PageSize = 25,

            // a number only finds what the person may read
            Search = (shares, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return shares.Where(s => EF.Functions.ILike(s.RecipientName!, pattern, SqlLike.Escape)
                                         || documents.Any(d => d.AppId == s.DocumentAppId && readable.Contains(d.TypeId) && EF.Functions.ILike(d.Number!, pattern, SqlLike.Escape)));
            },
            Filters =
            [
                new FilterSpec<DocumentShare>(
                    StateFilter,
                    "dispatch.Column.State",
                    [.. Enum.GetValues<ShareState>().Where(s => s != ShareState.Unknown).Select(s => new FilterOptionDto(s.ToString(), "dispatch.ShareState." + s))],
                    (shares, value) => value switch
                    {
                        nameof(ShareState.Revoked) => shares.Where(s => s.RevokedDate != null),
                        nameof(ShareState.Cancelled) => shares.Where(s => s.RevokedDate == null && !documents.Any(d => d.AppId == s.DocumentAppId && d.Phase == DocumentPhase.Issued)),
                        nameof(ShareState.Expired) => shares.Where(s => s.RevokedDate == null && s.ExpiresDate <= now && documents.Any(d => d.AppId == s.DocumentAppId && d.Phase == DocumentPhase.Issued)),
                        _ => shares.Where(s => s.RevokedDate == null && s.ExpiresDate > now && documents.Any(d => d.AppId == s.DocumentAppId && d.Phase == DocumentPhase.Issued)),
                    }),
            ],
            Sorts =
            [
                SortSpec<DocumentShare>.By("created", "dispatch.Column.Created", s => s.CreateDate),
                SortSpec<DocumentShare>.By("expires", "dispatch.Column.Expires", s => s.ExpiresDate),
                SortSpec<DocumentShare>.By("views", "dispatch.Column.Views", s => s.ViewCount),
            ],
            DefaultSort = "created",
            DefaultDescending = true,
            Columns =
            [
                new ColumnSpec("document", "dispatch.Column.Document", Fixed: true),
                new ColumnSpec("recipient", "dispatch.Column.Recipient"),
                new ColumnSpec("state", "dispatch.Column.State"),
                new ColumnSpec("created", "dispatch.Column.Created", Visible: false),
                new ColumnSpec("expires", "dispatch.Column.Expires"),
                new ColumnSpec("views", "dispatch.Column.Views", Numeric: true),
            ],
        };
    }

    private static string? Short(string? text, int length, string field) => DispatchDocuments.Clean(text) is not { } clean ? null
        : clean.Length <= length ? clean
        : throw new BizException("too_long", "dispatch.Error.TooLong", length) { Field = field };

    private sealed record Found(long CompanyId, DocumentShare Share, DocumentTypeDefinition Type, string Language, ShareState State);
}
