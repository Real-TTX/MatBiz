using System.Text;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Transfer;
using MatBiz.Pricelists.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Pricelists;

/// <summary>Prices from and to a spreadsheet (E-15).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PricelistsImportTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_test_run_names_what_is_wrong_and_the_import_adds_and_changes()
    {
        var admin = await app.WholesaleAsync();
        var (a, b) = (await app.ArticleAsync(admin, "Kabel", 10m, "K-1"), await app.ArticleAsync(admin, "Buerste", 20m, "B-1"));
        var list = await app.PriceListAsync(admin, "DL", prices: (a, 9m));

        var check = await ImportAsync(admin, "Preisliste;Artikelnummer;ab Menge;Preis\nDL;K-1;;8,50\nDL;X-9;;1\nZZ;K-1;;1\nDL;K-1;1;8,40\nDL;B-1;0;5\nDL;B-1;5;-5\n", dryRun: true);
        Assert.Equal([(3, "itemNumber"), (4, "list"), (5, "itemNumber"), (6, "minQuantity"), (7, "price")], check.Errors.Select(e => (e.Line, e.Field!)));
        Assert.Contains("X-9", check.Errors[0].Message, StringComparison.Ordinal);
        Assert.Equal(9m, Assert.Single(await PricesAsync(admin, list.Id)).Price);

        var run = await ImportAsync(admin, "Preisliste;Artikelnummer;ab Menge;Preis\nDL;K-1;;8,50\nListe DL;B-1;2,5;1.234,56\n", dryRun: false);
        Assert.True((run.Rows, run.Imported) == (2, 2), string.Join(" | ", run.Errors.Select(e => $"{e.Line} {e.Field} {e.Message}")));
        Assert.Equal([(b, 2.5m, 1234.56m), (a, 1m, 8.5m)], (await PricesAsync(admin, list.Id)).OrderBy(l => l.ItemNumber, StringComparer.Ordinal).Select(l => (l.ItemId, l.MinQuantity, l.Price)));
    }

    [DatabaseFact]
    public async Task What_a_list_exports_is_read_again_unchanged()
    {
        var admin = await app.WholesaleAsync();
        var (a, b) = (await app.ArticleAsync(admin, "Kabel; lang", 10m, "K-1"), await app.ArticleAsync(admin, "Buerste", 20m, "B-1"));
        var list = await app.PriceListAsync(admin, "EX", prices: [(a, 1234.5m), (b, 0.125m)]);
        await app.PriceAsync(admin, list.Id, a, 1.0005m, 1000.5m);

        // three places after the dot look like a separator of thousands
        await app.PriceAsync(admin, list.Id, a, 1200m, 1.125m);
        await app.PriceAsync(admin, list.Id, b, 0.1m, 12.505m);
        await app.PriceAsync(admin, list.Id, b, 0.11m, 2.5m);
        await app.PriceListAsync(admin, "OTHER", prices: (a, 77.77m));
        var before = await PricesAsync(admin, list.Id);

        // of one list only that one
        var file = await ExportAsync(admin, new ListRequest { Filters = new Dictionary<string, string> { [PriceListLines.ListFilter] = list.Id.ToString("D") } });
        Assert.DoesNotContain("77.77", file, StringComparison.Ordinal);
        Assert.Contains("77.77", await ExportAsync(admin, null), StringComparison.Ordinal);

        // into another company with the same items: exactly the same prices
        await app.ListsAsync(admin, async l =>
        {
            foreach (var line in before)
            {
                await l.RemoveLineAsync(list.Id, line.Id);
            }
        });
        var run = await ImportAsync(admin, file, dryRun: false);
        Assert.True((run.Rows, run.Imported) == (6, 6), string.Join(" | ", run.Errors.Select(e => $"{e.Line} {e.Field} {e.Message}")));
        Assert.Equal(before.Select(Values), (await PricesAsync(admin, list.Id)).Select(Values));

        static (Guid, decimal, decimal) Values(PriceListLineDto line) => (line.ItemId, line.MinQuantity, line.Price);
    }

    [DatabaseFact]
    public async Task Import_and_export_need_their_rights()
    {
        var admin = await app.WholesaleAsync();
        var item = await app.ArticleAsync(admin, "Kabel", 10m, "K-1");
        var list = await app.PriceListAsync(admin, "R", prices: (item, 9m));
        var reader = TestActors.Person(admin.CompanyId!.Value, PricelistRights.Read, "items.read", Contracts.Rights.KernelRights.TransferImport, Contracts.Rights.KernelRights.TransferExport);
        Assert.NotNull(await CodeAsync(() => ExportAsync(reader, null)));
        Assert.NotNull(await CodeAsync(() => ImportAsync(reader, "Preisliste;Artikelnummer;Preis\nR;K-1;1\n", dryRun: false)));
        Assert.Equal(9m, Assert.Single(await PricesAsync(admin, list.Id)).Price);
    }

    private async Task<IReadOnlyList<PriceListLineDto>> PricesAsync(BizActor admin, Guid list) => (await app.ListsAsync(admin, l => l.LinesAsync(list, new ListRequest()))).Items;

    private Task<ImportSummaryDto> ImportAsync(BizActor actor, string csv, bool dryRun) => app.AsAsync(actor, sp =>
    {
        var bytes = Encoding.UTF8.GetBytes(csv);
        return sp.GetRequiredService<ITransfers>().ImportFileAsync(PricelistNames.LinesTransfer, new FileUpload("preise.csv", bytes.Length, new MemoryStream(bytes)), dryRun);
    });

    private Task<string> ExportAsync(BizActor actor, ListRequest? request) => app.AsAsync(actor, async sp =>
    {
        var written = await sp.GetRequiredService<ITransfers>().ExportAsync(PricelistNames.LinesTransfer, request);
        await using var content = written.Content;
        using var reader = new StreamReader(content);
        return await reader.ReadToEndAsync();
    });
}
