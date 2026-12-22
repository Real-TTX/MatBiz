using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Rights;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Companies;

/// <summary>The read contract of modules, the document kernel and the PDF (<see cref="ICompanyReader"/>).</summary>
[Collection(AppCollection.Name)]
public sealed class ReaderTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_module_reads_the_company_of_the_actor_only()
    {
        var tag = CompanyTests.Tag();
        var a = await app.CreateCompanyAsync($"Leser {tag} A");
        var b = await app.CreateCompanyAsync($"Leser {tag} B");
        await app.AsAsync(TestActors.Person(a.Id, KernelRights.CompanyManage), async sp =>
        {
            var companies = CompanyTests.Companies(sp);
            await companies.SaveAsync(a.AppId, new CompanyInput { Name = $"Leser {tag} A", Street = "Weg 1", PostalCode = "20457", City = "Hamburg", VatId = "DE318204667" }, null);
            await companies.SaveBankAccountAsync(new(null, "A", null, "DE34200505501234567890", null, null), null);
            await companies.SetLogoAsync(CompanyTests.Png(64, 64));
        });
        await app.AsAsync(TestActors.Person(b.Id, KernelRights.CompanyManage), sp =>
            CompanyTests.Companies(sp).SaveBankAccountAsync(new(null, "B", null, "DE89370400440532013000", null, null), null));

        // a module of company A (any member, no right needed to read)
        var (seenA, logoA) = await app.AsAsync(TestActors.Person(a.Id), async sp =>
        {
            var reader = sp.GetRequiredService<ICompanyReader>();
            return (await reader.CurrentAsync(), await reader.LogoAsync());
        });
        Assert.Equal(a.AppId, seenA.Id);
        Assert.Equal(["A"], seenA.BankAccounts.Select(x => x.Label));
        Assert.Equal("A", seenA.DefaultBankAccount?.Label);
        Assert.Equal(("DE318204667", true), (seenA.VatId, seenA.HasLogo));
        Assert.Equal($"Leser {tag} A \u00b7 Weg 1 \u00b7 20457 Hamburg", seenA.SenderLine);
        Assert.Equal(("image/png", 64), (logoA?.ContentType, logoA?.Width));

        // a module of company B sees B and nothing of A
        var (seenB, logoB) = await app.AsAsync(TestActors.Person(b.Id), async sp =>
        {
            var reader = sp.GetRequiredService<ICompanyReader>();
            return (await reader.CurrentAsync(), await reader.LogoAsync());
        });
        Assert.Equal(b.AppId, seenB.Id);
        Assert.Equal(["B"], seenB.BankAccounts.Select(x => x.Label));
        Assert.False(seenB.HasLogo);
        Assert.Null(logoB);

        // without a company there is nothing to read
        var none = await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<ICompanyReader>().CurrentAsync()));
        Assert.Equal("no_company", none.Code);
        Assert.Null(await app.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<ICompanyReader>().LogoAsync()));
    }
}
