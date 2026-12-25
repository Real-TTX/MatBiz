using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Tests.Support;
using UglyToad.PdfPig;
using static MatBiz.Tests.Pos.PosFactory;

namespace MatBiz.Tests.Pos;

/// <summary>Without a device that signs a German receipt is practice and says so; with one it carries what the device printed (the seam of X-05).</summary>
[Collection(PosCollection.Name)]
public sealed class PosTrainingTests(PosFactory app)
{
    private const string Line = "kein Kassenbeleg";

    [DatabaseFact]
    public async Task A_german_receipt_without_a_signature_says_that_it_is_practice()
    {
        var (admin, till, shift) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        var sale = await app.SellAsync(admin, till, item, 20m);
        Assert.True(sale.IsTraining);
        Assert.True(await app.SalesAsync(admin, s => s.IsPracticeAsync()));
        Assert.True((await app.ShiftsAsync(admin, s => s.ReportAsync(shift.Id))).IsTraining);
        var paper = await PaperAsync(admin, sale.Id);
        foreach (var text in new[] { Line, sale.Number, "8,10", "DE123456789", "Kasse 1" })
        {
            Assert.Contains(text, paper, StringComparison.Ordinal);
        }

        // a device that comes later does not make a real receipt of it
        app.Signer.On[admin.CompanyId!.Value] = true;
        var back = await app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Defekt")));
        Assert.True(back.IsTraining);
    }

    [DatabaseFact]
    public async Task With_a_device_the_receipt_is_signed_before_it_is_issued()
    {
        var (admin, till, _) = await app.OpenAsync();
        app.Signer.On[admin.CompanyId!.Value] = true;
        var item = await app.ItemAsync(admin, "Kabel", 11.90m);
        var sale = await app.SellAsync(admin, till, item, 20m);
        Assert.False(sale.IsTraining);
        var signed = Assert.Single(app.Signer.Signed, r => r.RegisterId == till.Id);
        Assert.Equal((TillSaleKind.Sale, 11.90m, "EUR", "1"), (signed.Kind, signed.Total, signed.Currency, signed.RegisterCode));
        Assert.Equal(11.90m, Assert.Single(signed.Payments).Amount);
        var paper = await PaperAsync(admin, sale.Id);
        Assert.Contains("Signaturprobe", paper, StringComparison.Ordinal);
        Assert.DoesNotContain(Line, paper, StringComparison.Ordinal);
    }

    private async Task<string> PaperAsync(Kernel.Hosting.BizActor actor, Guid id)
    {
        using var pdf = PdfDocument.Open((await app.SalesAsync(actor, s => s.ReceiptPdfAsync(id))).Content);
        return string.Join(' ', Assert.Single(pdf.GetPages()).GetWords().Select(w => w.Text));
    }
}
