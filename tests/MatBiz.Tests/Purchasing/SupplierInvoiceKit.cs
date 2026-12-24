using System.Net.Http.Headers;
using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing.Business;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>What the tests of supplier invoices (W-04) share.</summary>
internal static class SupplierInvoiceKit
{
    /// <summary>The VAT id of <see cref="VendorAsync"/> and of <see cref="SupplierPaper"/>.</summary>
    public const string VatId = "DE136695976";

    public static Task<T> InvoicesAsync<T>(this PurchasingFactory app, BizActor actor, Func<IncomingInvoiceService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<IncomingInvoiceService>()));

    public static Task<T> MatchesAsync<T>(this PurchasingFactory app, BizActor actor, Func<InvoiceMatchService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<InvoiceMatchService>()));

    /// <summary>A supplier with a VAT id and an account.</summary>
    public static Task<ContactDto> VendorAsync(this PurchasingFactory app, BizActor actor, string name = "HiFi-Versand", string? vatId = VatId, string? iban = "DE89370400440532013000") =>
        app.AsAsync(actor, sp => sp.GetRequiredService<ContactService>().CreateAsync(new ContactInput
        {
            Kind = ContactKind.Company, Name = name, IsSupplier = true, Street = "Landsberger Str. 101", PostalCode = "80339", City = "Muenchen", Country = "DE", VatId = vatId, Iban = iban,
        }));

    /// <summary>Takes in <paramref name="content"/> as the page and the API do.</summary>
    public static Task<InvoiceImportDto> ImportAsync(this PurchasingFactory app, BizActor actor, byte[] content, string name = "rechnung.xml") =>
        app.InvoicesAsync(actor, i => i.ImportAsync(new FileUpload(name, content.Length, new MemoryStream(content))));

    /// <summary>The draft of <paramref name="paper"/>.</summary>
    public static async Task<DocumentDto> ImportAsync(this PurchasingFactory app, BizActor actor, SupplierPaper paper) => (await app.ImportAsync(actor, paper.Xml())).Document;

    /// <summary>What is said of the document, by its codes.</summary>
    public static async Task<Dictionary<string, InvoiceCheckSeverity>> ChecksAsync(this PurchasingFactory app, BizActor actor, Guid id) =>
        (await app.InvoicesAsync(actor, i => i.ChecksAsync(id)))!.Checks.GroupBy(c => c.Code).ToDictionary(g => g.Key, g => g.Max(c => c.Severity));

    /// <summary>What a match of every line says.</summary>
    public static async Task<InvoiceMatchDto> MatchAsync(this PurchasingFactory app, BizActor actor, Guid id) => (await app.MatchesAsync(actor, m => m.GetAsync(id)))!;

    /// <summary>The draft of <paramref name="paper"/>, approved.</summary>
    public static async Task<DocumentDto> ApprovedAsync(this PurchasingFactory app, BizActor actor, SupplierPaper paper, string? reason = null)
    {
        var draft = await app.ImportAsync(actor, paper);
        return await app.InvoicesAsync(actor, i => i.ApproveAsync(draft.Id, reason));
    }

    /// <summary>A placed order of two items at a supplier of its own, everything received.</summary>
    public static async Task<(ContactDto Supplier, ItemDto[] Items, DocumentDto Order, ReceiptDto Receipt)> BoughtAsync(this PurchasingFactory app, BizActor actor)
    {
        var supplier = await app.VendorAsync(actor);
        ItemDto[] items = [await app.ItemAsync(actor, "Lautsprecher"), await app.ItemAsync(actor, "Kabel")];
        await app.ConditionAsync(actor, supplier, items[0], 100m, sku: "LS-1");
        await app.ConditionAsync(actor, supplier, items[1], 7.5m, sku: "KB-2");
        var order = await app.PlacedAsync(actor, supplier, (items[0], 2m), (items[1], 10m));
        return (supplier, items, order, await app.ReceiveAsync(actor, order));
    }

    /// <summary>The paper over everything of <see cref="BoughtAsync"/>.</summary>
    public static SupplierPaper PaperOf(DocumentDto order, string number = "RE-4711") => new()
    {
        Number = number, Order = order.Number, Lines = [new PaperLine("Lautsprecher Paar", 2m, 100m, "LS-1"), new PaperLine("Kabel 3 m", 10m, 7.5m, "KB-2")],
    };

    /// <summary>A new document of a type with its contact, as the editor starts it.</summary>
    public static Task<DocumentInput> PreparedAsync(this PurchasingFactory app, BizActor actor, string typeId, Guid contact) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<IDocumentEditor>().PrepareAsync(typeId, new PrepareInput(contact)));

    /// <summary>Posts a file as a client does.</summary>
    public static async Task<HttpResponseMessage> UploadAsync(this HttpClient client, string url, byte[] bytes, string name)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/html");
        content.Add(file, "file", name);
        return await client.PostAsync(new Uri(url, UriKind.Relative), content);
    }

    public static string? Field(this DocumentDto document, string key) => document.Fields.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
