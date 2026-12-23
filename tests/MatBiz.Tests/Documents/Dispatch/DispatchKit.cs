using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;
using MatBiz.Sales;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace MatBiz.Tests.Documents.Dispatch;

/// <summary>What the tests of sending and sharing documents (V-11) share: real invoices and quotes, the mails go into memory.</summary>
internal static class DispatchKit
{
    /// <summary>The public address of the installation in these tests.</summary>
    public const string PublicUrl = "https://biz.example.test";

    /// <summary>Runs <paramref name="action"/> with the sending as <paramref name="actor"/>.</summary>
    public static Task<T> SendingAsync<T>(this PaymentsFactory app, BizActor actor, Func<DocumentDispatchService, Task<T>> action) =>
        app.AsAsync(actor, sp => action(sp.GetRequiredService<DocumentDispatchService>()));

    /// <summary>Runs <paramref name="action"/> with the shares as <paramref name="actor"/>.</summary>
    public static Task<T> SharesAsync<T>(this PaymentsFactory app, BizActor actor, Func<DocumentShareService, Task<T>> action) =>
        app.AsAsync(actor, sp => action(sp.GetRequiredService<DocumentShareService>()));

    /// <summary>The sending of a document, newest first.</summary>
    public static Task<IReadOnlyList<DispatchDto>> DispatchesAsync(this PaymentsFactory app, BizActor actor, Guid id) => app.SendingAsync(actor, d => d.ListAsync(id));

    /// <summary>Sets the public address of the installation; null takes it away.</summary>
    public static Task SetPublicUrlAsync(this PaymentsFactory app, string? url = PublicUrl) => app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<SettingsService>().SaveAsync(
        "kernel", SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { [KernelSettings.PublicUrl] = url })));

    /// <summary>Settings of the kernel in <paramref name="company"/>.</summary>
    public static Task SetKernelAsync(this PaymentsFactory app, long company, params (string Key, string? Value)[] values) => app.AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync("kernel", SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))));

    /// <summary>Today in the company: some of these tests let time pass, so the day is no constant.</summary>
    public static DateOnly Day(this PaymentsFactory app) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(app.Clock.GetUtcNow(), BizActor.DefaultTimeZone).Date);

    /// <summary>An address no other test uses.</summary>
    public static string Address() => "kunde-" + Guid.NewGuid().ToString("N")[..10] + "@example.com";

    /// <summary>An issued invoice over 238.00 for a new customer with the address <paramref name="to"/>.</summary>
    public static async Task<DocumentDto> InvoiceForMailAsync(this PaymentsFactory app, BizActor actor, string? to, Func<DocumentInput, DocumentInput>? change = null) =>
        await app.InvoiceForAsync(actor, await app.CustomerAsync(actor, c => c with { Email = to }), change);

    /// <summary>A draft of a quote over 238.00 for a new customer with the address <paramref name="to"/>.</summary>
    public static async Task<DocumentDto> QuoteDraftAsync(this PaymentsFactory app, BizActor actor, string? to, Func<DocumentInput, DocumentInput>? change = null)
    {
        var input = await app.InputAsync(actor, SalesDocuments.Quote, await app.CustomerAsync(actor, c => c with { Email = to }), Invoicing.InvoicingFactory.Line("Lautsprecher", 2m, 100m));
        return await app.DocsAsync(actor, d => d.CreateAsync(SalesDocuments.Quote, change?.Invoke(input) ?? input));
    }

    /// <summary>An issued quote ("Als versendet markieren").</summary>
    public static async Task<DocumentDto> QuoteAsync(this PaymentsFactory app, BizActor actor, string? to, Func<DocumentInput, DocumentInput>? change = null) =>
        await app.ActAsync(actor, await app.QuoteDraftAsync(actor, to, change), QuoteActions.Send);

    /// <summary>Whether the delivery notes of <paramref name="company"/> are printed with prices from now on.</summary>
    public static Task DeliveryPricesAsync(this PaymentsFactory app, long company, bool show) => app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<SettingsService>().SaveAsync(
        ModuleIds.Sales, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [SalesModule.DeliveryShowPrices] = show ? "true" : "false" })));

    /// <summary>An issued delivery note to a new customer with the address <paramref name="to"/>.</summary>
    public static async Task<DeliveryDto> DeliveryForMailAsync(this PaymentsFactory app, BizActor actor, string? to)
    {
        var input = await app.InputAsync(actor, SalesDocuments.Order, await app.CustomerAsync(actor, c => c with { Email = to }), Invoicing.InvoicingFactory.Line("Lautsprecher", 2m, 100m));
        var order = await app.DocsAsync(actor, d => d.CreateAsync(SalesDocuments.Order, input));
        return await app.ShipAsync(actor, await app.ActAsync(actor, order, OrderActions.Confirm));
    }

    /// <summary>Sends the mail of a dispatch once more, as "Erneut senden" in the mail log does.</summary>
    public static Task<MailDeliveryDto> RetryAsync(this PaymentsFactory app, BizActor actor, DispatchDto dispatch) => app.AsAsync(actor, sp => sp.GetRequiredService<IMail>().RetryAsync(dispatch.MailId!.Value));

    /// <summary>The mails that went to <paramref name="to"/>.</summary>
    public static IReadOnlyList<MimeMessage> MailsTo(this PaymentsFactory app, string to) => [.. app.Transport.Sent.Where(m => m.To.ToString().Contains(to, StringComparison.Ordinal))];

    /// <summary>Name and SHA-256 of every attachment.</summary>
    public static List<(string? Name, string Hash)> FilesOf(MimeMessage mail) => [.. mail.Attachments.OfType<MimePart>().Select(p =>
    {
        using var content = new MemoryStream();
        p.Content!.DecodeTo(content);
        return (p.FileName, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content.ToArray())));
    })];

    /// <summary>A file of the document as it was stored at the issue.</summary>
    public static Task<DocumentFile> StoredAsync(this PaymentsFactory app, BizActor actor, Guid id, bool xml = false) => app.AsAsync(actor, sp =>
        xml ? sp.GetRequiredService<IDocumentOutput>().XmlAsync(id) : sp.GetRequiredService<IDocumentOutput>().PdfAsync(id));
}

/// <summary>
/// The tests of sending and sharing: an app of their own, since they let time pass (a link ends, a ticket runs out) and take the public address away.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DispatchCollection : ICollectionFixture<PaymentsFactory>
{
    public const string Name = "dispatch";
}
