using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Fields;

/// <summary>
/// The definitions of the custom fields of the actor's company (the administration's side, <c>/Settings/Fields</c> and the API): which kinds of
/// record carry them (those the modules that are on declared), the fields of a kind, add and change one. The key and the kind of a field are
/// fixed once it exists, because the values in the records depend on them (<c>type_fixed</c>); a field is switched off instead of deleted and
/// keeps its values. Reading needs a company only, changing <see cref="KernelRights.FieldsManage"/>.
/// </summary>
public sealed class CustomFieldService
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IModules _modules;
    private readonly LookupService _lookups;

    internal CustomFieldService(IBizHost host, KernelDbContext db, IModules modules, LookupService lookups)
    {
        _host = host;
        _db = db;
        _modules = modules;
        _lookups = lookups;
    }

    /// <summary>The kinds of record that carry custom fields in the company (of the modules that are on), by name.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public Task<IReadOnlyList<CustomFieldTargetDto>> TargetsAsync(CancellationToken ct = default)
    {
        var companyId = RequireCompany();
        var language = _host.Actor.Language;
        IReadOnlyList<CustomFieldTargetDto> targets =
        [
            .. _modules.Contributions<FieldTargetDefinition>(companyId)
                .Select(t => new CustomFieldTargetDto(t.Type, Text.In(language, t.LabelKey), t.ModuleId))
                .OrderBy(t => t.Label, StringComparer.CurrentCultureIgnoreCase),
        ];
        return Task.FromResult(targets);
    }

    /// <summary>Every field of <paramref name="recordType"/>, the inactive ones included, in their sections and order.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<IReadOnlyList<CustomFieldDto>> ListAsync(string recordType, CancellationToken ct = default)
    {
        RequireCompany();
        return await FieldsAsync(_db, recordType, includeInactive: true, ct);
    }

    /// <summary>One field; null when the company has none with this id.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<CustomFieldDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        RequireCompany();
        var row = await _db.Set<CustomField>().AsNoTracking().FirstOrDefaultAsync(f => f.AppId == id, ct);
        return row is null ? null : ToDto(row);
    }

    /// <summary>The field <paramref name="key"/> of <paramref name="recordType"/>; null when there is none.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<CustomFieldDto?> FindAsync(string recordType, string key, CancellationToken ct = default)
    {
        RequireCompany();
        var row = await _db.Set<CustomField>().AsNoTracking().FirstOrDefaultAsync(f => f.RecordType == recordType && f.Key == key, ct);
        return row is null ? null : ToDto(row);
    }

    /// <summary>
    /// Adds a field (<see cref="CustomFieldInput.Id"/> null; the key from the input or the label) or changes one; <paramref name="revision"/>,
    /// when given, has to be the one stored.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>type_fixed</c> (at <c>Type</c>); at their field:
    /// <c>unknown_target</c>, <c>required</c>, <c>too_long</c>, <c>invalid</c>, <c>key_taken</c>, <c>lookup_required</c>, <c>reference_required</c>.
    /// </exception>
    public async Task<CustomFieldDto> SaveAsync(CustomFieldInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var companyId = RequireManage();
        CustomField? field = null;
        if (input.Id is { } id)
        {
            field = await _db.Set<CustomField>().FirstOrDefaultAsync(f => f.AppId == id, ct) ?? throw NotFound();
            if (revision is { } seen && seen != field.Revision)
            {
                throw new BizConflictException(field.Revision);
            }

            if (field.Type != input.Type)
            {
                throw new BizException("type_fixed", "fields.Error.TypeFixed") { Field = nameof(CustomFieldInput.Type) };
            }
        }
        else if (!_modules.Contributions<FieldTargetDefinition>(companyId).Any(t => t.Type == input.RecordType))
        {
            throw new BizException("unknown_target", "fields.Error.UnknownTarget", input.RecordType ?? string.Empty) { Field = nameof(CustomFieldInput.RecordType) };
        }

        field = await ApplyAsync(field, input, companyId, ct);
        await _db.SaveChangesAsync(ct);
        return ToDto(field);
    }

    /// <summary>Switches a field on or off; one that is off is in no form and no filter, the records keep its values.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<CustomFieldDto> SetActiveAsync(Guid id, bool active, CancellationToken ct = default)
    {
        RequireManage();
        var field = await _db.Set<CustomField>().FirstOrDefaultAsync(f => f.AppId == id, ct) ?? throw NotFound();
        field.Active = active;
        await _db.SaveChangesAsync(ct);
        return ToDto(field);
    }

    /// <summary>
    /// Adds <paramref name="field"/> to <paramref name="recordType"/> unless a field with its key (or the key of its label) is there; an existing
    /// field stays exactly as the company has it (an edition, K-06). The kind of record has to be one of an installed module.
    /// </summary>
    /// <exception cref="BizException">As <see cref="SaveAsync"/>.</exception>
    public async Task<CustomFieldDto> EnsureAsync(string recordType, CustomFieldInput field, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(field);
        var companyId = RequireManage();
        if (!_modules.AllContributions<FieldTargetDefinition>().Any(t => t.Type == recordType))
        {
            throw new BizException("unknown_target", "fields.Error.UnknownTarget", recordType ?? string.Empty) { Field = nameof(CustomFieldInput.RecordType) };
        }

        var key = string.IsNullOrWhiteSpace(field.Key) ? LookupService.KeyOf(field.Label) : field.Key.Trim().ToLowerInvariant();
        var existing = await _db.Set<CustomField>().AsNoTracking().FirstOrDefaultAsync(f => f.RecordType == recordType && f.Key == key, ct);
        if (existing is not null)
        {
            return ToDto(existing);
        }

        var row = await ApplyAsync(null, field with { Id = null, RecordType = recordType!, Key = key }, companyId, ct);
        await _db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    // ------------------------------------------------------------------------------------------------------------- the kernel's side

    /// <summary>The fields of <paramref name="recordType"/> in the actor's company, in their sections (those without last) and order.</summary>
    internal static async Task<IReadOnlyList<CustomFieldDto>> FieldsAsync(KernelDbContext db, string recordType, bool includeInactive, CancellationToken ct)
    {
        var rows = await db.Set<CustomField>().AsNoTracking().Where(f => f.RecordType == recordType && (includeInactive || f.Active)).ToListAsync(ct);
        return
        [
            .. rows.OrderBy(f => f.Section is null).ThenBy(f => f.Section, StringComparer.CurrentCultureIgnoreCase).ThenBy(f => f.SortOrder)
                .ThenBy(f => f.Label, StringComparer.CurrentCultureIgnoreCase).Select(ToDto),
        ];
    }

    internal static CustomFieldDto ToDto(CustomField f) =>
        new(f.AppId, f.RecordType, f.Key, f.Label, f.Type, f.Section, f.SortOrder, f.Required, f.LookupKey, f.ReferenceType, f.Hint, f.Active, f.Revision);

    private async Task<CustomField> ApplyAsync(CustomField? field, CustomFieldInput input, long companyId, CancellationToken ct)
    {
        var label = Trimmed(input.Label, CustomField.LabelLength, nameof(CustomFieldInput.Label))
                    ?? throw new BizException("required", "fields.Error.LabelRequired") { Field = nameof(CustomFieldInput.Label) };
        var type = input.Type;
        if (!Enum.IsDefined(type))
        {
            throw new BizException("invalid", "fields.Error.Type") { Field = nameof(CustomFieldInput.Type) };
        }

        if (field is null)
        {
            var key = string.IsNullOrWhiteSpace(input.Key) ? LookupService.KeyOf(label) : input.Key.Trim().ToLowerInvariant();
            if (!LookupService.KeyPattern().IsMatch(key))
            {
                throw new BizException("invalid", "fields.Error.Key", key) { Field = nameof(CustomFieldInput.Key) };
            }

            if (await _db.Set<CustomField>().AnyAsync(f => f.RecordType == input.RecordType && f.Key == key, ct))
            {
                throw new BizException("key_taken", "fields.Error.KeyTaken", key) { Field = nameof(CustomFieldInput.Key) };
            }

            field = new CustomField { RecordType = input.RecordType, Key = key, Type = type };
            _db.Add(field);
        }

        string? lookupKey = null;
        if (type is CustomFieldType.Select or CustomFieldType.MultiSelect)
        {
            lookupKey = input.LookupKey?.Trim();
            if (string.IsNullOrEmpty(lookupKey) || !await _lookups.ExistsAsync(lookupKey, ct))
            {
                throw new BizException("lookup_required", "fields.Error.LookupRequired") { Field = nameof(CustomFieldInput.LookupKey) };
            }
        }

        string? referenceType = null;
        if (type == CustomFieldType.Reference)
        {
            referenceType = input.ReferenceType?.Trim();
            if (string.IsNullOrEmpty(referenceType) || !_modules.Contributions<RecordTypeDefinition>(companyId).Any(r => r.Type == referenceType))
            {
                throw new BizException("reference_required", "fields.Error.ReferenceRequired") { Field = nameof(CustomFieldInput.ReferenceType) };
            }
        }

        field.Label = label;
        field.Section = Trimmed(input.Section, CustomField.SectionLength, nameof(CustomFieldInput.Section));
        field.SortOrder = input.SortOrder;
        field.Required = input.Required && type != CustomFieldType.Bool;
        field.LookupKey = lookupKey;
        field.ReferenceType = referenceType;
        field.Hint = Trimmed(input.Hint, CustomField.HintLength, nameof(CustomFieldInput.Hint));
        field.Active = input.Active;
        return field;
    }

    /// <summary>The text trimmed, null when empty; longer than <paramref name="max"/> is <c>too_long</c> at <paramref name="field"/>.</summary>
    private static string? Trimmed(string? value, int max, string field)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length > max ? throw new BizException("too_long", "fields.Error.TextTooLong", max) { Field = field } : text;
    }

    private long RequireCompany() => _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    private long RequireManage()
    {
        var companyId = RequireCompany();
        return _host.Actor.Has(KernelRights.FieldsManage) ? companyId : throw new BizException("forbidden", "fields.Error.FieldsForbidden");
    }

    private static BizException NotFound() => new("not_found", "fields.Error.NotFound");
}
