using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace MatBiz.Tests.Sales;

/// <summary>What the tests of delivery notes (W-02) share, on whichever app they run.</summary>
internal static class DeliveryKit
{
    /// <summary>Runs <paramref name="action"/> with the delivery notes as <paramref name="actor"/>.</summary>
    public static Task<T> DeliveriesAsync<T>(this BizFactory app, BizActor actor, Func<DeliveryService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<DeliveryService>()));

    /// <summary>A draft with <paramref name="quantities"/> of the item lines of <paramref name="order"/> (zero leaves a line out); without any, with everything open.</summary>
    public static Task<DeliveryDto> PackAsync(this BizFactory app, BizActor actor, DocumentDto order, params decimal[] quantities)
    {
        var items = order.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var lines = quantities.Select((q, i) => new SuccessorLineInput(items[i].Id, q)).Where(l => l.Quantity != 0m).ToList();
        return app.DeliveriesAsync(actor, d => d.CreateFromOrderAsync(order.Id, lines.Count == 0 ? null : lines));
    }

    /// <summary>An issued delivery note, as <see cref="PackAsync"/> makes it.</summary>
    public static async Task<DeliveryDto> ShipAsync(this BizFactory app, BizActor actor, DocumentDto order, params decimal[] quantities)
    {
        var draft = await app.PackAsync(actor, order, quantities);
        return await app.DeliveriesAsync(actor, d => d.IssueAsync(draft.Id, draft.Revision));
    }

    /// <summary>Takes a delivery note back.</summary>
    public static Task<DeliveryDto> TakeBackAsync(this BizFactory app, BizActor actor, Guid delivery, string reason = "Falsche Adresse") => app.DeliveriesAsync(actor, d => d.CancelAsync(delivery, reason));

    /// <summary>What is open of every item line of the order.</summary>
    public static async Task<decimal[]> OpenAsync(this BizFactory app, BizActor actor, Guid order) => [.. (await app.DeliveriesAsync(actor, d => d.OpenQuantitiesAsync(order))).Select(l => l.Open)];

    /// <summary>The document as it is stored now.</summary>
    public static async Task<DocumentDto> NowAsync(this BizFactory app, BizActor actor, Guid id) => (await app.AsAsync(actor, sp => sp.GetRequiredService<IDocuments>().GetAsync(id)))!;

    /// <summary>A delivery note may take more than is open from now on.</summary>
    public static Task AllowOverAsync(this BizFactory app, long company) => app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<SettingsService>().SaveAsync(
        ModuleIds.Sales, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [SalesModule.DeliveryAllowOver] = "true" })));

    /// <summary>A draft with these quantities of its item lines, in their order.</summary>
    public static async Task<DeliveryDto> ChangeAsync(this BizFactory app, BizActor actor, DeliveryDto draft, params decimal[] quantities)
    {
        var now = (await app.DeliveriesAsync(actor, d => d.GetAsync(draft.Id)))!;
        var lines = now.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select((l, i) => new DeliveryLineInput(l.Id, quantities[i])).ToList();
        return await app.DeliveriesAsync(actor, d => d.UpdateAsync(draft.Id, new DeliveryInput { Lines = lines }, now.Revision));
    }

    /// <summary>The events <paramref name="type"/> in the outbox of <paramref name="company"/>, oldest first.</summary>
    public static Task<List<T>> EventsAsync<T>(this BizFactory app, long company, string type) => app.AsAsync(TestActors.Admin(company), async sp =>
        (await sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company && m.Type == type).OrderBy(m => m.Id).Select(m => m.Payload).ToListAsync())
        .Select(p => JsonSerializer.Deserialize<T>(p, PageKit.Json)!).ToList());

    /// <summary>The text of the PDF of a document as <paramref name="actor"/> gets it.</summary>
    public static Task<string> PdfTextAsync(this BizFactory app, BizActor actor, Guid id) => app.AsAsync(actor, async sp =>
    {
        using var pdf = PdfDocument.Open((await sp.GetRequiredService<IDocumentOutput>().PdfAsync(id)).Content);
        return string.Join('\n', pdf.GetPages().Select(p => p.Text));
    });

    /// <summary>The code of what <paramref name="call"/> is refused with; null when it is not.</summary>
    public static async Task<string?> CodeAsync(Func<Task> call)
    {
        try
        {
            await call();
            return null;
        }
        catch (BizException ex)
        {
            return ex.Code;
        }
    }
}
