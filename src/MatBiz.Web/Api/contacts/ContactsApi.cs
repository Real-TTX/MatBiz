using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Contacts;

/// <summary>
/// The API of the module contacts under <c>/api/apps/v1/contacts</c> (V-01): the list (<c>q</c>, <c>role</c>, <c>kind</c>, <c>status</c>,
/// <c>group</c>, <c>page</c>, like every list), one contact (<c>PUT</c> and <c>DELETE</c> with <c>revision</c>, else <c>409</c> with the current
/// state), its addresses, persons, companies and history. It calls the same services as the pages.
/// </summary>
public sealed class ContactsApi : IModuleApi
{
    public string ModuleId => ModuleIds.Contacts;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);

        // ------------------------------------------------------------------------------------------------- contacts
        module.MapGet(string.Empty, async (HttpRequest request, ContactService contacts, CancellationToken ct) =>
        {
            var definition = await contacts.ListDefinitionAsync(ct);
            return Results.Ok(await contacts.ListAsync(ListRequests.Read(request, definition, pageSize: true), ct));
        }).RequireRight(ContactsModule.Read);

        module.MapGet("/defaults", async (ContactService contacts, CancellationToken ct) => Results.Ok(await contacts.DefaultsAsync(ct))).RequireRight(ContactsModule.Read);

        module.MapPost(string.Empty, (ContactInput input, ContactService contacts, CancellationToken ct) =>
            ApiRevision.CreateAsync(input.Id, id => contacts.GetAsync(id, ct), () => contacts.CreateAsync(input, ct), c => $"contacts/{c.Id}"))
            .RequireRight(ContactsModule.Write);

        module.MapGet("/{appId:guid}", async (Guid appId, ContactService contacts, CancellationToken ct) =>
            await contacts.GetAsync(appId, ct) is { } contact ? Results.Ok(contact) : NotFound()).RequireRight(ContactsModule.Read);

        module.MapPut("/{appId:guid}", (Guid appId, ContactInput input, ContactService contacts, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await contacts.UpdateAsync(appId, input, input.Revision, ct)), () => contacts.GetAsync(appId, ct)))
            .RequireRight(ContactsModule.Write);

        // a contact a retained document names is locked instead: 200 with the locked contact; deleted: 204
        module.MapDelete("/{appId:guid}", (Guid appId, [FromBody] ContactInput? input, ContactService contacts, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () => await contacts.DeleteAsync(appId, input?.Revision, ct) == ContactRemoval.Locked
                    ? Results.Ok(await contacts.GetAsync(appId, ct))
                    : Results.NoContent(),
                () => contacts.GetAsync(appId, ct)))
            .RequireRight(ContactsModule.Delete);

        // ------------------------------------------------------------------------------------------------- addresses
        module.MapGet("/{appId:guid}/addresses", async (Guid appId, ContactService contacts, AddressService addresses, CancellationToken ct) =>
            await contacts.GetAsync(appId, ct) is null ? NotFound() : Results.Ok(await addresses.ListAsync(appId, ct))).RequireRight(ContactsModule.Read);

        module.MapPost("/{appId:guid}/addresses", (Guid appId, AddressInput input, AddressService addresses, CancellationToken ct) =>
            ApiRevision.CreateAsync(
                input.Id,
                id => addresses.GetAsync(appId, id, ct),
                () => addresses.SaveAsync(appId, input, null, create: true, ct),
                a => $"contacts/{appId}/addresses/{a.Id}"))
            .RequireRight(ContactsModule.Write);

        module.MapPut("/{appId:guid}/addresses/{addressId:guid}", (Guid appId, Guid addressId, AddressInput input, AddressService addresses, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () => Results.Ok(await addresses.SaveAsync(appId, input with { Id = addressId }, input.Revision, ct: ct)),
                () => addresses.GetAsync(appId, addressId, ct)))
            .RequireRight(ContactsModule.Write);

        module.MapDelete("/{appId:guid}/addresses/{addressId:guid}", async (Guid appId, Guid addressId, AddressService addresses, CancellationToken ct) =>
        {
            if (await addresses.GetAsync(appId, addressId, ct) is null)
            {
                return NotFound();
            }

            await addresses.DeleteAsync(addressId, ct);
            return Results.NoContent();
        }).RequireRight(ContactsModule.Write);

        // ------------------------------------------------------------------------------------------------- persons and companies
        module.MapGet("/{appId:guid}/persons", async (Guid appId, ContactService contacts, ContactLinkService links, CancellationToken ct) =>
            await contacts.GetAsync(appId, ct) is null ? NotFound() : Results.Ok(await links.PersonsOfAsync(appId, ct))).RequireRight(ContactsModule.Read);

        module.MapPost("/{appId:guid}/persons", async (Guid appId, LinkInput input, ContactLinkService links, CancellationToken ct) =>
            Results.Ok(await links.LinkAsync(input with { CompanyId = appId }, ct))).RequireRight(ContactsModule.Write);

        module.MapDelete("/{appId:guid}/persons/{personId:guid}", async (Guid appId, Guid personId, ContactLinkService links, CancellationToken ct) =>
        {
            await links.UnlinkAsync(personId, appId, ct);
            return Results.NoContent();
        }).RequireRight(ContactsModule.Write);

        module.MapGet("/{appId:guid}/companies", async (Guid appId, ContactService contacts, ContactLinkService links, CancellationToken ct) =>
            await contacts.GetAsync(appId, ct) is null ? NotFound() : Results.Ok(await links.CompaniesOfAsync(appId, ct))).RequireRight(ContactsModule.Read);

        // ------------------------------------------------------------------------------------------------- history
        module.MapGet("/{appId:guid}/notes", async (Guid appId, ContactService contacts, ContactNoteService notes, CancellationToken ct) =>
            await contacts.GetAsync(appId, ct) is null ? NotFound() : Results.Ok(await notes.ListAsync(appId, ct))).RequireRight(ContactsModule.Read);

        module.MapPost("/{appId:guid}/notes", (Guid appId, NoteInput input, ContactNoteService notes, CancellationToken ct) =>
            ApiRevision.CreateAsync(
                input.Id,
                async id => (await notes.ListAsync(appId, ct)).FirstOrDefault(n => n.Id == id),
                () => notes.AddAsync(appId, input, ct),
                n => $"contacts/{appId}/notes/{n.Id}"))
            .RequireRight(ContactsModule.Write);

        module.MapDelete("/{appId:guid}/notes/{noteId:guid}", async (Guid appId, Guid noteId, ContactNoteService notes, CancellationToken ct) =>
        {
            if ((await notes.ListAsync(appId, ct)).All(n => n.Id != noteId))
            {
                return NotFound();
            }

            await notes.DeleteAsync(noteId, ct);
            return Results.NoContent();
        }).RequireRight(ContactsModule.Write);
    }

    private static IResult NotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("contacts.Error.NotFound"));
}
