using System.Linq.Expressions;
using MatBiz.Contacts.Data;
using MatBiz.Contacts.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Contacts.Business;

/// <summary>
/// Contact persons (port of generation 2's <c>PersonService.LinkAsync</c>/<c>UnlinkAsync</c>): a person (a contact of kind
/// <see cref="ContactKind.Person"/>) works for one or more companies, at each with function, department, e-mail and phone; at most one main
/// contact per company. Ending a link keeps the person. The name always comes from the person, so a new name shows at every company. Every
/// change publishes <see cref="ContactsModule.UpdatedEvent"/> of the company and shows both sides anew to clients (<see cref="ContactDto.MainContactId"/>).
/// </summary>
public sealed class ContactLinkService
{
    private readonly IBizHost _host;
    private readonly ContactsDbContext _db;

    internal ContactLinkService(IBizHost host, ContactsDbContext db)
    {
        _host = host;
        _db = db;
    }

    /// <summary>The contact persons of a company, the main one first, then by name.</summary>
    public async Task<IReadOnlyList<ContactLinkDto>> PersonsOfAsync(Guid companyAppId, CancellationToken ct = default) =>
        !MayRead() ? [] : await _db.ContactLink.AsNoTracking()
            .Where(l => l.Organization.AppId == companyAppId)
            .OrderByDescending(l => l.IsPrimary).ThenBy(l => l.Person.LastName).ThenBy(l => l.Person.Name)
            .Select(Dto)
            .ToListAsync(ct);

    /// <summary>The companies a person works for, the one where it is the main contact first, then by name.</summary>
    public async Task<IReadOnlyList<ContactLinkDto>> CompaniesOfAsync(Guid personAppId, CancellationToken ct = default) =>
        !MayRead() ? [] : await _db.ContactLink.AsNoTracking()
            .Where(l => l.Person.AppId == personAppId)
            .OrderByDescending(l => l.IsPrimary).ThenBy(l => l.Organization.Name)
            .Select(Dto)
            .ToListAsync(ct);

    /// <summary>Links a person to a company, or changes the link it already has there.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_person</c> (PersonId), <c>not_company</c> (CompanyId), <c>locked</c>, <c>invalid</c> (Email), <c>too_long</c>.</exception>
    public async Task<ContactLinkDto> LinkAsync(LinkInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(ContactsModule.Write);
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        var person = await _db.Contact.FirstOrDefaultAsync(c => c.AppId == input.PersonId, ct);
        if (person is not { Kind: ContactKind.Person })
        {
            throw new BizException("not_person", "contacts.Error.NotPerson") { Field = nameof(LinkInput.PersonId) };
        }

        // one at a time per company: of two main contacts at once one stays
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var company = await _db.Contact.FirstOrDefaultAsync(c => c.AppId == input.CompanyId, ct);
        if (company is not { Kind: ContactKind.Company } || !await _db.LockAsync(company, ct))
        {
            throw new BizException("not_company", "contacts.Error.NotCompany") { Field = nameof(LinkInput.CompanyId) };
        }

        if (company.Status == ContactStatus.Locked || person.Status == ContactStatus.Locked)
        {
            throw new BizException("locked", "contacts.Error.Locked");
        }

        var email = ContactRules.Email(input.Email, nameof(LinkInput.Email));
        var link = await _db.ContactLink.FirstOrDefaultAsync(l => l.PersonId == person.Id && l.OrganizationId == company.Id, ct);
        if (link is null)
        {
            // a new link takes the person's own ways to reach it unless others are given
            link = new ContactLink { AppId = Guid.CreateVersion7(), Person = person, Organization = company, PersonId = person.Id, OrganizationId = company.Id };
            _db.ContactLink.Add(link);
            email ??= person.Email;
        }

        link.Position = ContactRules.Text(input.Position, 100, nameof(LinkInput.Position));
        link.Department = ContactRules.Text(input.Department, 100, nameof(LinkInput.Department));
        link.Email = email;
        link.Phone = ContactRules.Text(input.Phone, Contact.ShortLength, nameof(LinkInput.Phone)) ?? (link.Id == 0 ? person.Phone : null);
        link.IsPrimary = input.IsPrimary;
        if (link.IsPrimary)
        {
            foreach (var other in await _db.ContactLink.Include(l => l.Person).Where(l => l.OrganizationId == company.Id && l.IsPrimary && l.AppId != link.AppId).ToListAsync(ct))
            {
                other.IsPrimary = false;
                _db.ShowAnew(other.Person);
            }
        }

        _db.ShowAnew(company);
        _db.ShowAnew(person);
        _db.Publish(ContactsModule.UpdatedEvent, 1, ContactService.Event(company));
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new ContactLinkDto(link.AppId, person.AppId, person.Name, company.AppId, company.Name, link.Position, link.Department, link.Email, link.Phone, link.IsPrimary, link.Revision);
    }

    /// <summary>Ends the link of a person to a company (softly); the person stays.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>locked</c>.</exception>
    public async Task UnlinkAsync(Guid personAppId, Guid companyAppId, CancellationToken ct = default)
    {
        _host.Actor.Demand(ContactsModule.Write);
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        var link = await _db.ContactLink.Include(l => l.Organization).Include(l => l.Person)
                       .FirstOrDefaultAsync(l => l.Person.AppId == personAppId && l.Organization.AppId == companyAppId, ct)
                   ?? throw new BizException("not_found", "contacts.Error.LinkNotFound");
        if (link.Organization.Status == ContactStatus.Locked)
        {
            throw new BizException("locked", "contacts.Error.Locked");
        }

        _db.ContactLink.Remove(link);
        _db.ShowAnew(link.Organization);
        _db.ShowAnew(link.Person);
        _db.Publish(ContactsModule.UpdatedEvent, 1, ContactService.Event(link.Organization));
        await _db.SaveChangesAsync(ct);
    }

    private bool MayRead() => _host.Actor.CompanyId is not null && _host.Actor.Has(ContactsModule.Read);

    private static readonly Expression<Func<ContactLink, ContactLinkDto>> Dto = l => new ContactLinkDto(
        l.AppId, l.Person.AppId, l.Person.Name, l.Organization.AppId, l.Organization.Name, l.Position, l.Department, l.Email, l.Phone, l.IsPrimary, l.Revision);
}
