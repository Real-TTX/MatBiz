using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Archive;

/// <summary>The test classes that share one app for filing in MatPaper (C-07): real invoices, real purchasing, a <see cref="FakePaper"/> per test.</summary>
[CollectionDefinition(Name)]
public sealed class PaperCollection : ICollectionFixture<InvoicingFactory>
{
    public const string Name = "matpaper";
}

internal static class PaperKit
{
    public const string Page = "/Settings/Connections/MatPaper";

    public const string Api = "/api/apps/v1/archive/";

    /// <summary>A company of its own and an administrator of it.</summary>
    public static async Task<(long Company, BizActor Admin)> PaperCompanyAsync(this InvoicingFactory app, string name = "Papier")
    {
        var company = await app.CompanyAsync(name);
        return (company, TestActors.Admin(company));
    }

    /// <summary>Connects the company with <paramref name="paper"/> and checks it, as a person does on the page.</summary>
    public static Task ConnectPaperAsync(this InvoicingFactory app, BizActor admin, FakePaper paper, Func<PaperConnectionInput, PaperConnectionInput>? change = null, bool check = true) =>
        app.ConnectPaperAsync(admin, paper.Address, FakePaper.Key, change, check);

    public static Task ConnectPaperAsync(this InvoicingFactory app, BizActor admin, string address, string? key, Func<PaperConnectionInput, PaperConnectionInput>? change = null, bool check = true) => app.AsAsync(admin, async sp =>
    {
        var connection = sp.GetRequiredService<PaperConnectionService>();
        var now = await connection.StatusAsync();
        var input = new PaperConnectionInput(address, key, now.Revision)
        {
            Files = now.Files, Type = now.Type, Tag = now.Tag, StorageLocation = now.StorageLocation, Common = now.Common, PullTag = now.PullTag, PullType = now.PullType, PullHours = now.PullHours,
        };
        await connection.SaveAsync(change?.Invoke(input) ?? input);
        if (check)
        {
            await connection.CheckAsync();
        }
    });

    public static Task<PaperConnectionDto> PaperStatusAsync(this InvoicingFactory app, BizActor admin) => app.AsAsync(admin, sp => sp.GetRequiredService<PaperConnectionService>().StatusAsync());

    /// <summary>Delivers every event that waits.</summary>
    public static async Task DispatchAsync(this BizFactory app)
    {
        while (await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync() > 0)
        {
        }
    }

    /// <summary>What the worker does for one company.</summary>
    public static Task<int> SendAsync(this InvoicingFactory app, long company) => app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<ArchiveService>().RunDueAsync(ArchiveWorker.BatchSize));

    /// <summary>Delivers the events and sends what is due; returns how many files were tried.</summary>
    public static async Task<int> WorkAsync(this InvoicingFactory app, long company)
    {
        await app.DispatchAsync();
        return await app.SendAsync(company);
    }

    public static async Task<List<ArchiveJobDto>> JobsAsync(this InvoicingFactory app, BizActor actor) => [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ArchiveService>().JobsAsync(new ListRequest { PageSize = 100 }))).Items];

    public static async Task<List<PaperReceiptDto>> PaperReceiptsAsync(this InvoicingFactory app, BizActor actor) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<PaperReceiptService>().ListAsync(new ListRequest { PageSize = 100 }))).Items];

    public static Task<PullResultDto> PullAsync(this InvoicingFactory app, BizActor actor) => app.AsAsync(actor, sp => sp.GetRequiredService<PaperReceiptService>().PullAsync());

    /// <summary>An issued invoice as XRechnung or without an e-invoice of its own format.</summary>
    public static async Task<DocumentDto> InvoiceAsAsync(this InvoicingFactory app, BizActor admin, EInvoiceFormat format)
    {
        var customer = await app.CustomerAsync(admin, c => c with { Email = "rechnung@hamburg.example" });
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, customer, InvoicingFactory.Line("Lautsprecher", 2m, 100m));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input with { EInvoiceFormat = format, BuyerReference = format == EInvoiceFormat.XRechnung ? "04011000-12345-03" : null }));
        return await app.IssueAsync(admin, draft);
    }

    /// <summary>Everything the app writes to its log from now on.</summary>
    public static CapturedLog Listen(this InvoicingFactory app)
    {
        var log = new CapturedLog();
        app.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);
        return log;
    }
}
