using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Products;
using MatBiz.Modules.Transfer;
using MatBiz.Modules.Transfer.Data;
using MatBiz.Modules.Transfer.Services;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>Import and export against a real PostgreSQL: a file through the module's own rules, the test run, the rights of target and source.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class TransferTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string Customers = "Firma;E-Mail;PLZ;Stadt;Art\nKontor Albatros;info@albatros.de;24103;Kiel;Firma\nOhne Mail;keine-mail;;Lübeck;\n;leer@x.de;;;\nPetra Pfeil;;;Hamburg;Person\n";

    private static MultipartFormDataContent File(string csv)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", "kunden.csv");
        return form;
    }

    [DatabaseFact]
    public async Task A_file_is_checked_then_imported_through_the_rules_of_the_module()
    {
        var tenant = await app.CreateTenantAsync("Import A");
        var key = await app.CreateKeyAsync(tenant, TransferModule.Permissions.Import, CrmModule.Permissions.Write, CrmModule.Permissions.Read);
        var client = app.ApiClient(key);

        var check = await (await client.PostAsync("/api/v1/transfer/imports/crm.customers?dryRun=true", File(Customers))).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(4, check.GetProperty("rows").GetInt32());
        Assert.Equal(2, check.GetProperty("valid").GetInt32());
        Assert.Equal(0, check.GetProperty("imported").GetInt32());
        var lines = check.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("line").GetInt32()).ToList();
        Assert.Equal([3, 4], lines.Distinct().Order());
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/crm/customers", Json)).GetProperty("total").GetInt32());

        var run = await (await client.PostAsync("/api/v1/transfer/imports/crm.customers", File(Customers))).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(2, run.GetProperty("imported").GetInt32());
        Assert.Equal(2, run.GetProperty("failed").GetInt32());
        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/crm/customers", Json);
        Assert.Equal(2, list.GetProperty("total").GetInt32());
        Assert.Contains(list.GetProperty("items").EnumerateArray(), c => c.GetProperty("name").GetString() == "Petra Pfeil" && c.GetProperty("kind").GetString() == "Person");
    }

    [DatabaseFact]
    public async Task The_pages_go_upload_mapping_check_import()
    {
        var tenant = await app.CreateTenantAsync("Import B");
        var jobId = await app.AsAdminInAsync(tenant, async sp =>
        {
            var transfer = sp.GetRequiredService<TransferService>();
            var (job, error) = await transfer.UploadAsync("crm.customers", "kunden.csv", new MemoryStream(Encoding.UTF8.GetBytes(Customers)));
            Assert.Null(error);
            Assert.Equal(ImportStatus.Uploaded, job!.Status);
            Assert.NotNull(await transfer.RunAsync(job.Id)); // not tested yet: no import

            // "Stadt" was recognised as the city; the person now also maps nothing for the e-mail: the bad address is no longer a problem.
            var mapping = TransferService.MappingOf(job);
            Assert.Equal(3, mapping["city"]);
            mapping.Remove("email");
            Assert.Null(await transfer.CheckAsync(job.Id, mapping));
            var checkedJob = await transfer.FindAsync(job.Id);
            Assert.Equal(3, checkedJob!.Valid);
            Assert.Equal(1, checkedJob.Invalid);

            Assert.Null(await transfer.RunAsync(job.Id));
            var done = await transfer.FindAsync(job.Id);
            Assert.Equal(ImportStatus.Done, done!.Status);
            Assert.Equal(3, done.Imported);
            Assert.Null(done.StorageKey);
            Assert.NotNull(await transfer.CheckAsync(job.Id, mapping));
            return job.Id;
        });

        var report = await app.AsAdminInAsync(tenant, sp => sp.GetRequiredService<TransferService>().ErrorReportAsync(jobId));
        Assert.Contains("Bitte gib einen Namen ein.", Encoding.UTF8.GetString(report!));
    }

    [DatabaseFact]
    public async Task Targets_and_sources_need_their_own_rights_and_the_purchase_price_stays_hidden()
    {
        var tenant = await app.CreateTenantAsync("Export C");
        var writer = await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Write, ProductsModule.Permissions.PurchasePrices);
        await app.ApiClient(writer).PostAsJsonAsync("/api/v1/products/products", new { name = "Geheimer Einkauf", salesPrice = 10m, purchasePrice = 4.25m });

        var exporter = await app.CreateKeyAsync(tenant, TransferModule.Permissions.Export, ProductsModule.Permissions.Export);
        var csv = await app.ApiClient(exporter).GetStringAsync("/api/v1/transfer/exports/products.products");
        Assert.Contains("Geheimer Einkauf", csv);
        Assert.DoesNotContain("Einkaufspreis", csv);
        Assert.DoesNotContain("4,25", csv);
        Assert.Equal(HttpStatusCode.NotFound, (await app.ApiClient(exporter).GetAsync("/api/v1/transfer/exports/crm.customers")).StatusCode);

        // Importing customers needs the right to write customers, not only the right to import.
        var importer = await app.CreateKeyAsync(tenant, TransferModule.Permissions.Import);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.ApiClient(importer).PostAsync("/api/v1/transfer/imports/crm.customers?dryRun=true", File(Customers))).StatusCode);
        var targets = await app.ApiClient(importer).GetFromJsonAsync<JsonElement>("/api/v1/transfer/targets", Json);
        Assert.Equal(0, targets.GetArrayLength());
    }
}
