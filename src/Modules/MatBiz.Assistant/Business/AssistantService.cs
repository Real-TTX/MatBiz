using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Assistant.Data;
using MatBiz.Assistant.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Files;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents.Reading;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Assistant.Business;

/// <summary>
/// The suggestions of the assistant (C-06): asks the language model, makes its answer harmless, keeps it as a proposal, and notes what a person decided. It writes
/// nowhere but in its own table and reads nothing of other modules: what goes to the model is what the caller hands in.
/// </summary>
public sealed class AssistantService
{
    /// <summary>The most characters that go to the model in one question.</summary>
    public const int MaxInput = 20_000;

    /// <summary>The largest file that is read.</summary>
    public const int MaxFile = 10 * 1024 * 1024;

    /// <summary>The longest time a person waits.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly IBizHost _host;
    private readonly AssistantDbContext _db;
    private readonly AssistantAccess _access;
    private readonly IAiGateway _gateway;
    private readonly AssistantFlights _flights;
    private readonly ICompanyClock _clock;
    private readonly ICompanyReader _companies;
    private readonly IPeopleReader _people;
    private readonly IInvoiceFileReader _files;
    private readonly IAuditLog _audit;

    // the context is internal, so the constructor is too: the module registers a factory
    internal AssistantService(
        IBizHost host, AssistantDbContext db, AssistantAccess access, IAiGateway gateway, AssistantFlights flights, ICompanyClock clock, ICompanyReader companies,
        IPeopleReader people, IInvoiceFileReader files, IAuditLog audit)
    {
        _host = host;
        _db = db;
        _access = access;
        _gateway = gateway;
        _flights = flights;
        _clock = clock;
        _companies = companies;
        _people = people;
        _files = files;
        _audit = audit;
    }

    /// <summary>How the assistant stands for the one who asks.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<AssistantStatusDto> StatusAsync(CancellationToken ct = default)
    {
        var (_, person) = _access.Demand();
        var service = await _gateway.ServiceAsync(ct);
        var used = await UsedAsync(person, await _clock.TodayAsync(ct), ct);
        return new AssistantStatusDto(
            service is not null,
            await _access.IsAvailableAsync(AssistantModule.TextsKey, ct),
            await _access.IsAvailableAsync(AssistantModule.DocumentsKey, ct),
            used,
            _access.DailyLimit)
        {
            Model = service is null ? null : _access.Model ?? service.Model,
            Host = _host.Actor.Has(AssistantRights.Manage) ? service?.Host : null,
        };
    }

    /// <summary>A text for a field, kept as a proposal; nothing else is written.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>invalid</c>, <see cref="AssistantErrors.NotConnected"/>, <see cref="AssistantErrors.Off"/>, <see cref="AssistantErrors.Limit"/>,
    /// <see cref="AssistantErrors.Unreachable"/>, <see cref="AssistantErrors.Failed"/>.
    /// </exception>
    public async Task<TextSuggestionDto> SuggestTextAsync(TextSuggestionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (company, person) = await _access.DemandAsync(AssistantModule.TextsKey, ct);
        if (!Enum.IsDefined(input.Kind) || input.Kind == ProposalKind.IncomingInvoice)
        {
            throw new BizException("invalid", "assistant.Error.Kind") { Field = "kind" };
        }

        // a client may leave the list out
        input = input with { Lines = input.Lines ?? [] };
        var target = TargetOf(input);

        // a text belongs to a record of the company, so it is written in the company's language, whatever language the person reads MatBiz in
        var language = BizLanguages.Normalize(input.Language ?? (await _companies.CurrentAsync(ct)).Language);
        var details = Prompts.Details(input, language);
        if (details.Length > MaxInput)
        {
            throw new BizException("invalid", "assistant.Error.TooLong", MaxInput) { Field = "text" };
        }

        var system = Prompts.Text(
            input.Kind, language, OneOf(AssistantModule.ToneKey, AssistantModule.Tones), OneOf(AssistantModule.AddressKey, AssistantModule.Addresses),
            _access.Settings.Get(AssistantModule.InstructionsKey));
        var request = new AiRequest(system, [new AiMessage(details)]) { Model = _access.Model, MaxTokens = 2000, Timeout = Timeout, Tag = "matbiz-text" };
        var proposal = await AskAsync(request, input.Kind, target, company, person, Encoding.UTF8.GetBytes(details), details.Length, (row, answer) =>
            row.Text = ModelText.Plain(answer.Text, answer.Truncated), ct);
        return proposal.Text is { } text
            ? new TextSuggestionDto(proposal.AppId, proposal.Kind, text, proposal.Model)
            : throw new BizException(AssistantErrors.Failed, "assistant.Error.Failed");
    }

    /// <summary>
    /// What stands in the file of an incoming invoice. A file with the data of an e-invoice is read by MatBiz and never goes to the model; one nothing can be read of
    /// gives no invoice, which is no error.
    /// </summary>
    /// <param name="fileName">Its name.</param>
    /// <param name="content">Its bytes.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">As <see cref="SuggestTextAsync"/>; at the field <c>file</c>: <c>empty</c>, <c>too_large</c>, <c>type_mismatch</c>, <c>type_not_allowed</c>.</exception>
    public async Task<DocumentSuggestionDto> RecognizeAsync(string fileName, byte[] content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        await _access.DemandAsync(AssistantModule.DocumentsKey, ct);
        if (content.Length > MaxFile)
        {
            throw new BizException("too_large", "files.Error.TooLarge", MaxFile / 1024 / 1024) { Field = "file" };
        }

        var name = FileNames.Clean(fileName);
        var detection = FileTypes.Detect(content.AsSpan(0, Math.Min(content.Length, FileTypes.HeadLength)), name);
        if (detection.Kind is not { Family: FileFamily.Pdf or FileFamily.Xml or FileFamily.Jpeg or FileFamily.Png } kind)
        {
            throw detection.Refusal switch
            {
                FileRefusal.Empty => new BizException("empty", "files.Error.Empty") { Field = "file" },
                FileRefusal.Mismatch => new BizException("type_mismatch", "files.Error.Mismatch", FileTypes.ExtensionOf(name)) { Field = "file" },
                _ => new BizException("type_not_allowed", "assistant.Error.FileType") { Field = "file" },
            };
        }

        var own = await OwnAsync(ct);
        var read = kind.Family is FileFamily.Pdf or FileFamily.Xml ? await _files.ReadAsync(content, own, ct) : null;
        if (read is { Exact: true } || !Reads(kind.ContentType))
        {
            return new DocumentSuggestionDto(read);
        }

        // what MatBiz guesses itself is left when the model has nothing
        return await ReadInvoiceAsync(new RecognizerFile(name, kind.ContentType, content) { Own = own, Guess = read }, ct) is { } proposal
            ? new DocumentSuggestionDto(proposal.Invoice ?? read, proposal.Id, proposal.Model)
            : new DocumentSuggestionDto(read);
    }

    /// <summary>The person takes it. Nothing is saved by that: the text goes into a form, and the audit log of the record says who took it from which model.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c> (none, or of somebody else), <see cref="AssistantErrors.Decided"/>.</exception>
    public async Task<ProposalDto> AcceptAsync(Guid proposalId, CancellationToken ct = default)
    {
        var (row, now) = await DecideAsync(proposalId, ProposalStatus.Accepted, ct);
        if (now)
        {
            var language = BizLanguages.Normalize(_host.Actor.Language);
            await _audit.WriteAsync(
                AssistantEvents.ProposalAccepted, AuditRecordOf(row), Text.In(language, "assistant.Audit.Accepted", Text.In(language, "assistant.Kind." + row.Kind), row.Model), ct);
        }

        return ToDto(row, _host.Actor.DisplayName);
    }

    /// <summary>The person does not want it; no record hears of it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c> (none, or of somebody else), <see cref="AssistantErrors.Decided"/>.</exception>
    public async Task<ProposalDto> DiscardAsync(Guid proposalId, CancellationToken ct = default) =>
        ToDto((await DecideAsync(proposalId, ProposalStatus.Discarded, ct)).Row, _host.Actor.DisplayName);

    /// <summary>The history of the company, newest first: one's own proposals, with <see cref="AssistantRights.Manage"/> everybody's.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<ProposalDto>> ProposalsAsync(ProposalQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (_, person) = _access.Demand();
        var page = (query.PageSize > 0 ? new PageQuery(query.Page, query.PageSize) : new PageQuery(query.Page)).Normalized();
        var all = _db.Proposal.AsNoTracking();
        if (!SeesAll)
        {
            all = all.Where(p => p.PersonId == person);
        }

        var total = await all.CountAsync(ct);
        var rows = all;
        if (query.Kind is { } kind)
        {
            rows = rows.Where(p => p.Kind == kind);
        }

        if (query.PersonId is { } wanted)
        {
            rows = rows.Where(p => p.PersonId == wanted);
        }

        var matching = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(p => p.CreateDate).ThenByDescending(p => p.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var names = (await _people.FindAsync([.. items.Select(i => i.PersonId).Distinct()], ct)).ToDictionary(p => p.PersonId, p => p.Name);
        return new PageResult<ProposalDto>([.. items.Select(i => ToDto(i, names.GetValueOrDefault(i.PersonId)))], total, matching, page.Page, page.PageSize);
    }

    /// <summary>Whether the one who acts sees the proposals of everybody.</summary>
    public bool SeesAll => _host.Actor.Has(AssistantRights.Manage);

    /// <summary>Whether the model can read a file of this kind.</summary>
    internal static bool Reads(string contentType) => contentType is "application/pdf" or "image/jpeg" or "image/png";

    internal static BizException NotFound() => new("not_found", "assistant.Error.NotFound");

    /// <summary>
    /// Asks the model about a file that has no data: with its text, or with the picture. Null when there is nothing to ask about (a scan inside a PDF, a file that is
    /// no picture); a proposal without an invoice when the answer is of no use.
    /// </summary>
    internal async Task<ProposalDto?> ReadInvoiceAsync(RecognizerFile file, CancellationToken ct)
    {
        var (company, person) = await _access.DemandAsync(AssistantModule.DocumentsKey, ct);
        string? source = null;
        var partial = false;
        byte[] sent;
        AiMessage message;
        if (file.ContentType == "application/pdf")
        {
            // null for a PDF with the file of an e-invoice in it, also when that one could not be read
            if (await _files.TextAsync(file.Content.ToArray(), ct) is not { } text || string.IsNullOrWhiteSpace(text.Text))
            {
                return null;
            }

            partial = text.IsPartial || text.Text.Length > MaxInput;
            source = text.Text.Length > MaxInput ? text.Text[..MaxInput] : text.Text;
            (sent, message) = (Encoding.UTF8.GetBytes(source), new AiMessage(source));
        }
        else
        {
            if (file.Content.Length > MaxFile || PictureData.Bare(file.Content.Span, file.ContentType) is not { } picture)
            {
                return null;
            }

            (sent, message) = (picture, new AiMessage("The invoice is in the picture.", [new AiImage(file.ContentType, picture)]));
        }

        var request = new AiRequest(Prompts.Invoice, [message])
        {
            Model = _access.Model ?? (source is null ? AiRequest.VisionModel : null),
            MaxTokens = 8000,
            Timeout = Timeout,
            Json = true,
            Tag = "matbiz-invoice",
        };
        var row = await AskAsync(request, ProposalKind.IncomingInvoice, (null, null), company, person, sent, source?.Length ?? sent.Length, (proposal, answer) =>
        {
            using var json = ModelText.Json(answer.Text);
            try
            {
                if (json is not null && InvoiceAnswer.Read(json.RootElement, file.Own, source, file.Guess) is { } invoice)
                {
                    proposal.Result = JsonSerializer.Serialize(invoice with { IsPartial = invoice.IsPartial || partial }, BizJson.Options);
                }
            }
            catch (InvalidOperationException)
            {
                // a text in it that is none (half a character): nothing was read
            }
        }, ct);
        return ToDto(row, _host.Actor.DisplayName);
    }

    /// <summary>One question within the limit of the day, and its answer as a stored proposal; one of no use is discarded at once, but it counts.</summary>
    private async Task<Proposal> AskAsync(
        AiRequest request, ProposalKind kind, (string? Type, Guid? Id) target, long company, long person, byte[] sent, int length, Action<Proposal, AiResponse> read, CancellationToken ct)
    {
        using var flight = _flights.Begin(company, person, out var others);
        var day = await _clock.TodayAsync(ct);
        if (await UsedAsync(person, day, ct) + others >= _access.DailyLimit)
        {
            throw new BizException(AssistantErrors.Limit, "assistant.Error.Limit");
        }

        AiResponse answer;
        try
        {
            answer = await _gateway.CompleteAsync(request, ct);
        }
        catch (AiException ex)
        {
            throw ex.Problem switch
            {
                AiProblem.NotConnected => new BizException(AssistantErrors.NotConnected, "assistant.Error.NotConnected"),
                AiProblem.TooMany => new BizException(AssistantErrors.Limit, "assistant.Error.Busy"),
                AiProblem.Unreachable or AiProblem.Certificate => new BizException(AssistantErrors.Unreachable, "assistant.Error.Unreachable"),
                _ => new BizException(AssistantErrors.Failed, "assistant.Error.Failed"),
            };
        }

        var row = new Proposal
        {
            Kind = kind,
            TargetType = target.Type,
            TargetId = target.Id,
            PersonId = person,
            Day = day,
            Model = ModelText.Line(answer.Model, Proposal.ModelLength) ?? AiRequest.DefaultModel,
            TokensIn = answer.TokensIn,
            TokensOut = answer.TokensOut,
            InputHash = Convert.ToHexStringLower(SHA256.HashData(sent)),
            InputLength = length,
        };
        read(row, answer);
        if (row is { Text: null, Result: null })
        {
            (row.Status, row.DecidedAt) = (ProposalStatus.Discarded, _host.Clock.GetUtcNow().UtcDateTime);
        }

        _db.Proposal.Add(row);
        await _db.SaveChangesAsync(ct);
        return row;
    }

    private Task<int> UsedAsync(long person, DateOnly day, CancellationToken ct) => _db.Proposal.CountAsync(p => p.PersonId == person && p.Day == day, ct);

    /// <summary>Notes the decision of the person who asked. The same one again changes nothing; <c>Now</c> says whether it was made by this call.</summary>
    private async Task<(Proposal Row, bool Now)> DecideAsync(Guid id, ProposalStatus status, CancellationToken ct)
    {
        var (_, person) = _access.Demand();
        for (var again = false; ; again = true)
        {
            var row = await _db.Proposal.FirstOrDefaultAsync(p => p.AppId == id && p.PersonId == person, ct) ?? throw NotFound();
            if (row.Status == status)
            {
                return (row, false);
            }

            if (row.Status != ProposalStatus.Proposed)
            {
                throw new BizException(AssistantErrors.Decided, "assistant.Error.Decided");
            }

            (row.Status, row.DecidedAt) = (status, _host.Clock.GetUtcNow().UtcDateTime);
            if (status == ProposalStatus.Accepted)
            {
                _db.Publish(AssistantEvents.ProposalAccepted, 1, new ProposalEvent { ProposalId = row.AppId, Kind = row.Kind, TargetType = row.TargetType, TargetId = row.TargetId, Model = row.Model });
            }

            try
            {
                await _db.SaveChangesAsync(ct);
                return (row, true);
            }
            catch (BizConflictException) when (!again)
            {
                // a second click was faster: look what it decided
                _db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>The record a text is for: a kind the installation knows and the person may read. Whether it exists is not asked, a new one is not saved yet.</summary>
    private (string? Type, Guid? Id) TargetOf(TextSuggestionInput input)
    {
        if (input.TargetType is null || input.TargetId is not { } id || id == Guid.Empty)
        {
            return (null, null);
        }

        return _access.MayRead(input.TargetType) ? (input.TargetType, id) : throw new BizException("invalid", "assistant.Error.Target") { Field = "targetType" };
    }

    private RecordRef? AuditRecordOf(Proposal row) => row is { TargetType: { } type, TargetId: { } id } ? _access.HistoryOf(new RecordRef(type, id)) : null;

    private string OneOf(string key, IReadOnlyList<string> values) => _access.Settings.Get(key) is { } value && values.Contains(value) ? value : values[0];

    /// <summary>What is the company's own: never the supplier's.</summary>
    private async Task<IReadOnlyList<string>> OwnAsync(CancellationToken ct)
    {
        var company = await _companies.CurrentAsync(ct);
        string?[] own = [.. VatId.Spellings(company.VatId), company.VatId, company.TaxNumber, company.Name, company.NameLine2, .. company.BankAccounts.Select(b => b.Iban)];
        return [.. own.OfType<string>().Where(o => !string.IsNullOrWhiteSpace(o))];
    }

    private static ProposalDto ToDto(Proposal row, string? person) => new()
    {
        Id = row.AppId,
        Kind = row.Kind,
        Status = row.Status,
        TargetType = row.TargetType,
        TargetId = row.TargetId,
        PersonId = row.PersonId,
        PersonName = string.IsNullOrEmpty(person) ? null : person,
        Model = row.Model,
        TokensIn = row.TokensIn,
        TokensOut = row.TokensOut,
        Text = row.Text,
        Invoice = row.Result is null ? null : JsonSerializer.Deserialize<ReadInvoiceDto>(row.Result, BizJson.Options),
        CreatedAt = row.CreateDate,
        DecidedAt = row.DecidedAt,
    };
}
