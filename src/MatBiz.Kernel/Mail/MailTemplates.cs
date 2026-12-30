using MatBiz.Contracts;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Mail;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// The mail templates of the actor's company: the declared ones (<see cref="IMailTemplateSource"/>) with their default texts from the
/// catalogue, and what the company changed per language. Listing, reading, changing and resetting needs <see cref="KernelRights.MailManage"/>;
/// <see cref="RenderAsync"/> is for the modules that send and needs no right.
/// </summary>
public interface IMailTemplates
{
    /// <summary>The templates of the company by name, each with the languages the company changed it in.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    Task<IReadOnlyList<MailTemplateDto>> ListAsync(CancellationToken ct = default);

    /// <summary>The text of <paramref name="key"/> in <paramref name="language"/> as it holds in the company; null for an unknown template.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, <c>invalid</c> (a language other than <c>de</c>/<c>en</c>).</exception>
    Task<MailTemplateTextDto?> GetAsync(string key, string language, CancellationToken ct = default);

    /// <summary>Changes the company's text of <paramref name="key"/> in <paramref name="language"/>; <paramref name="revision"/> is the one <see cref="GetAsync"/> gave (0 for the default).</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, <c>not_found</c>, <c>invalid</c>; at a field: <c>required</c>, <c>too_long</c>.</exception>
    /// <exception cref="BizConflictException">Somebody changed it meanwhile.</exception>
    Task<MailTemplateTextDto> SaveAsync(string key, string language, string subject, string body, long revision, CancellationToken ct = default);

    /// <summary>Takes the company's text back: the default holds again.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, <c>not_found</c>, <c>invalid</c>.</exception>
    Task<MailTemplateTextDto> ResetAsync(string key, string language, CancellationToken ct = default);

    /// <summary>The template in <paramref name="language"/> (null: the actor's) with <paramref name="values"/> put in; unknown placeholders stay.</summary>
    /// <exception cref="BizException"><c>not_found</c>: no such template (or its module is off).</exception>
    Task<RenderedMail> RenderAsync(string key, string? language, IReadOnlyDictionary<string, string> values, CancellationToken ct = default);
}

/// <summary><see cref="IMailTemplates"/> over <c>kernel.MailTemplate</c>.</summary>
internal sealed class MailTemplateService(IBizHost host, KernelDbContext db, IMailTemplateSource source) : IMailTemplates
{
    /// <summary>The placeholder for the title of the paper: its example is the name of the template, in the language of the text.</summary>
    public const string TitlePlaceholder = "Title";

    public async Task<IReadOnlyList<MailTemplateDto>> ListAsync(CancellationToken ct = default)
    {
        Require();
        var language = host.Actor.Language;
        var customized = (await db.Set<MailTemplate>().AsNoTracking().Select(t => new { t.Key, t.Language }).ToListAsync(ct))
            .GroupBy(t => t.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(t => t.Language).Order(StringComparer.Ordinal)], StringComparer.Ordinal);
        return [.. Definitions()
            .Select(d => new MailTemplateDto(d.Key, d.Module, Text.In(language, d.NameKey), Placeholders(d, language), customized.GetValueOrDefault(d.Key) ?? []))
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public async Task<MailTemplateTextDto?> GetAsync(string key, string language, CancellationToken ct = default)
    {
        Require();
        language = Language(language);
        return Find(key) is { } definition ? await TextAsync(definition, language, ct) : null;
    }

    public async Task<MailTemplateTextDto> SaveAsync(string key, string language, string subject, string body, long revision, CancellationToken ct = default)
    {
        Require();
        language = Language(language);
        var definition = Find(key) ?? throw NotFound();
        subject = (subject ?? string.Empty).Trim();
        body = (body ?? string.Empty).TrimEnd();
        if (subject.Length == 0)
        {
            throw new BizException("required", "mail.Error.SubjectRequired") { Field = "Subject" };
        }

        if (subject.Length > MailLimits.SubjectLength)
        {
            throw new BizException("too_long", "mail.Error.SubjectTooLong", MailLimits.SubjectLength) { Field = "Subject" };
        }

        if (body.Trim().Length == 0)
        {
            throw new BizException("required", "mail.Error.BodyRequired") { Field = "Body" };
        }

        if (body.Length > MailTemplate.BodyLength)
        {
            throw new BizException("too_long", "mail.Error.BodyTooLong", MailTemplate.BodyLength) { Field = "Body" };
        }

        var row = await db.Set<MailTemplate>().FirstOrDefaultAsync(t => t.Key == definition.Key && t.Language == language, ct);
        if ((row?.Revision ?? 0) != revision)
        {
            throw new BizConflictException(row?.Revision ?? 0);
        }

        if (row is null)
        {
            row = new MailTemplate { Key = definition.Key, Language = language };
            db.Add(row);
        }

        row.Subject = subject;
        row.Body = body;
        await db.SaveChangesAsync(ct);
        return await TextAsync(definition, language, ct);
    }

    public async Task<MailTemplateTextDto> ResetAsync(string key, string language, CancellationToken ct = default)
    {
        Require();
        language = Language(language);
        var definition = Find(key) ?? throw NotFound();
        if (await db.Set<MailTemplate>().FirstOrDefaultAsync(t => t.Key == definition.Key && t.Language == language, ct) is { } row)
        {
            db.Remove(row);
            await db.SaveChangesAsync(ct);
        }

        return await TextAsync(definition, language, ct);
    }

    public async Task<RenderedMail> RenderAsync(string key, string? language, IReadOnlyDictionary<string, string> values, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var definition = Find(key) ?? throw NotFound();
        var text = await TextAsync(definition, BizLanguages.Normalize(language ?? host.Actor.Language), ct);
        return new RenderedMail(MailText.Render(text.Subject, values), MailText.Render(text.Body, values));
    }

    /// <summary>The text that holds: the company's row, else the default of the catalogue.</summary>
    private async Task<MailTemplateTextDto> TextAsync(MailTemplateDefinition definition, string language, CancellationToken ct)
    {
        var row = host.Actor.CompanyId is null
            ? null
            : await db.Set<MailTemplate>().AsNoTracking().FirstOrDefaultAsync(t => t.Key == definition.Key && t.Language == language, ct);
        var subject = row?.Subject ?? Text.In(language, definition.DefaultSubjectKey);
        var body = row?.Body ?? Text.In(language, definition.DefaultBodyKey);
        var names = definition.Placeholders.Select(p => p.Name).ToList();
        var unknown = MailText.Unknown(subject + "\n" + body, names);
        return new MailTemplateTextDto(definition.Key, language, Text.In(host.Actor.Language, definition.NameKey), subject, body, row is not null, row?.Revision ?? 0, Placeholders(definition, language), unknown);
    }

    private static IReadOnlyList<MailPlaceholderDto> Placeholders(MailTemplateDefinition definition, string language) =>
        [.. definition.Placeholders.Select(p => p.Name == TitlePlaceholder ? p with { Example = Text.In(language, definition.NameKey) } : p)];

    private IEnumerable<MailTemplateDefinition> Definitions() =>
        source.Templates.GroupBy(d => d.Key, StringComparer.Ordinal).Select(g => g.Last());

    private MailTemplateDefinition? Find(string? key) => key is null ? null : Definitions().FirstOrDefault(d => d.Key == key);

    private void Require()
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        if (!actor.Has(KernelRights.MailManage))
        {
            throw new BizException("forbidden", "mail.Error.Forbidden");
        }
    }

    private static string Language(string? language) =>
        BizLanguages.IsSupported(language) ? language!.ToLowerInvariant() : throw new BizException("invalid", "mail.Error.Language") { Field = "Language" };

    private static BizException NotFound() => new("not_found", "mail.Error.TemplateNotFound");
}
