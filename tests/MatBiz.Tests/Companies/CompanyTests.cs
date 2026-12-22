using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Companies;

/// <summary>The company and its master data (K-02): revisions, slugs, bank accounts, logo, rights and events.</summary>
[Collection(AppCollection.Name)]
public sealed class CompanyTests(BizFactory app)
{
    private const string Klangwerk = "DE34200505501234567890";
    private const string Other = "DE89370400440532013000";

    [DatabaseFact]
    public async Task A_company_keeps_its_master_data_and_a_stale_revision_is_a_conflict()
    {
        var company = await app.CreateCompanyAsync("Stammdaten " + Tag());
        var admin = TestActors.Admin(company.Id);

        var input = new CompanyInput
        {
            Name = "Klangwerk HiFi GmbH " + Tag(),
            NameLine2 = "Studio Nord",
            Manager = "Gesch\u00e4ftsf\u00fchrer: Jonas Dierksen",
            Street = "Speicherstra\u00dfe 12",
            PostalCode = "20457",
            City = "Hamburg",
            Country = "de",
            Email = "info@klangwerk.example",
            Phone = "+49 40 555 0120",
            Website = "https://klangwerk.example",
            ContactName = "Jana Albers",
            ContactPhone = "+49 40 555 0121",
            ContactEmail = "jana@klangwerk.example",
            TaxNumber = "48/123/45678",
            VatId = "de 318 204 667",
            Register = "Amtsgericht Hamburg, HRB 148221",
            SmallBusiness = true,
            Currency = "eur",
            Language = "en",
            TimeZone = "Europe/Vienna",
        };

        var saved = await app.AsAsync(admin, sp => Companies(sp).SaveAsync(company.AppId, input, revision: 1));
        var read = await app.AsAsync(admin, sp => Companies(sp).GetAsync(company.AppId));

        Assert.NotNull(read);
        Assert.Equal(saved, read with { BankAccounts = saved.BankAccounts });
        Assert.Equal(2, read.Revision);
        Assert.Equal(input.Name, read.Name);
        Assert.Equal(("Studio Nord", "Speicherstra\u00dfe 12", "20457", "Hamburg", "DE"), (read.NameLine2, read.Street, read.PostalCode, read.City, read.Country));
        Assert.Equal(("Jana Albers", "+49 40 555 0121", "jana@klangwerk.example"), (read.ContactName, read.ContactPhone, read.ContactEmail));
        Assert.Equal(("48/123/45678", "DE318204667", "Amtsgericht Hamburg, HRB 148221", true), (read.TaxNumber, read.VatId, read.Register, read.SmallBusiness));
        Assert.Equal(("EUR", "en", "Europe/Vienna"), (read.Currency, read.Language, read.TimeZone));
        Assert.Equal(company.Slug, read.Slug);
        Assert.Equal($"{input.Name} \u00b7 Speicherstra\u00dfe 12 \u00b7 20457 Hamburg", read.SenderLine);

        // a second save with the revision the first one saw is a conflict that names the current one
        var stale = await Assert.ThrowsAsync<BizConflictException>(() =>
            app.AsAsync(admin, sp => Companies(sp).SaveAsync(company.AppId, input with { City = "Bremen" }, revision: 1)));
        Assert.Equal(2, stale.CurrentRevision);

        // empty optional texts are stored as nothing, the defaults come back for empty codes
        var cleared = await app.AsAsync(admin, sp => Companies(sp).SaveAsync(company.AppId, new CompanyInput { Name = input.Name, NameLine2 = "  " }, revision: 2));
        Assert.Equal(((string?)null, (string?)null, "DE", "EUR", "de", "Europe/Berlin"), (cleared.NameLine2, cleared.VatId, cleared.Country, cleared.Currency, cleared.Language, cleared.TimeZone));

        // the change log files the company under its own id, the outbox holds the events of the company
        var lines = await app.AsAsync(TestActors.System(null), async sp => await sp.GetRequiredService<KernelDbContext>().ChangeLog.AsNoTracking()
            .Where(c => c.AppId == company.AppId).OrderBy(c => c.Seq).Select(c => new { c.CompanyId, c.RecordType, c.Revision }).ToListAsync());
        Assert.Equal([1L, 2L, 3L], lines.Select(l => l.Revision));
        Assert.All(lines, l => Assert.Equal((company.Id, "kernel.company"), (l.CompanyId, l.RecordType)));

        // so does the audit log, from the creation on (the key comes from the database)
        var audit = await app.AsAsync(TestActors.System(null), async sp => await sp.GetRequiredService<KernelDbContext>().Set<Kernel.Audit.AuditLog>().AsNoTracking()
            .Where(a => a.RecordId == company.AppId).OrderBy(a => a.Id).Select(a => new { a.CompanyId, a.Action }).ToListAsync());
        Assert.Equal(["created", "updated", "updated"], audit.Select(a => a.Action));
        Assert.All(audit, a => Assert.Equal(company.Id, a.CompanyId));

        var events = await EventsAsync(company);
        Assert.Equal([CompanyEvents.Created, CompanyEvents.Changed, CompanyEvents.Changed], events.Select(e => e.Type));
        Assert.All(events, e => Assert.Equal(company.Id, e.CompanyId));
    }

    [DatabaseFact]
    public async Task Master_data_follow_their_rules_at_their_field()
    {
        var company = await app.CreateCompanyAsync("Regeln " + Tag());
        var admin = TestActors.Admin(company.Id);

        async Task<BizException> Refused(CompanyInput input) =>
            await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(admin, sp => Companies(sp).SaveAsync(company.AppId, input, revision: null)));

        Assert.Equal(("required", "Name"), Of(await Refused(new CompanyInput { Name = " " })));
        Assert.Equal(("too_long", "Name"), Of(await Refused(new CompanyInput { Name = new string('x', 201) })));
        Assert.Equal(("invalid", "Country"), Of(await Refused(new CompanyInput { Name = "A", Country = "D1" })));
        Assert.Equal(("invalid", "Currency"), Of(await Refused(new CompanyInput { Name = "A", Currency = "EU" })));
        Assert.Equal(("invalid", "Language"), Of(await Refused(new CompanyInput { Name = "A", Language = "fr" })));
        Assert.Equal(("invalid", "TimeZone"), Of(await Refused(new CompanyInput { Name = "A", TimeZone = "Mars/Olympus" })));
        Assert.Equal(("invalid", "Email"), Of(await Refused(new CompanyInput { Name = "A", Email = "info at klangwerk" })));
        Assert.Equal(("invalid", "ContactEmail"), Of(await Refused(new CompanyInput { Name = "A", ContactEmail = "jana@" })));
        Assert.Equal(("invalid_vat_id", "VatId"), Of(await Refused(new CompanyInput { Name = "A", VatId = "DE12345" })));
    }

    [DatabaseFact]
    public async Task A_slug_is_unique_and_made_from_the_name()
    {
        var tag = Tag();
        var first = await app.CreateCompanyAsync($"M\u00fcller & S\u00f6hne {tag}");
        var second = await app.CreateCompanyAsync($"M\u00fcller & S\u00f6hne {tag}");

        Assert.Equal($"mueller-soehne-{tag}", first.Slug);
        Assert.Equal($"mueller-soehne-{tag}-2", second.Slug);

        var system = TestActors.System(null);
        var taken = await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(system, sp => Companies(sp).CreateAsync(new CompanyInput { Name = "Dritte", Slug = first.Slug })));
        Assert.Equal(("taken", "Slug"), Of(taken));

        var invalid = await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(system, sp => Companies(sp).CreateAsync(new CompanyInput { Name = "Dritte", Slug = "M\u00fcller GmbH" })));
        Assert.Equal(("invalid", "Slug"), Of(invalid));

        // a change keeps the slug unless it names another one, and the company's own slug is no conflict with itself
        var admin = TestActors.Admin(first.Id);
        var renamed = await app.AsAsync(admin, sp => Companies(sp).SaveAsync(first.AppId, new CompanyInput { Name = "Ganz anders " + tag }, revision: null));
        Assert.Equal(first.Slug, renamed.Slug);
        var same = await app.AsAsync(admin, sp => Companies(sp).SaveAsync(first.AppId, new CompanyInput { Name = renamed.Name, Slug = first.Slug }, revision: null));
        Assert.Equal(first.Slug, same.Slug);
        var clash = await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(admin, sp => Companies(sp).SaveAsync(first.AppId, new CompanyInput { Name = renamed.Name, Slug = second.Slug }, revision: null)));
        Assert.Equal(("taken", "Slug"), Of(clash));
    }

    [DatabaseFact]
    public async Task An_invalid_iban_is_refused_at_its_field()
    {
        var company = await app.CreateCompanyAsync("Bank " + Tag());
        var manager = TestActors.Person(company.Id, KernelRights.CompanyManage);

        Task<BankAccountDto> Save(BankAccountInput input) => app.AsAsync(manager, sp => Companies(sp).SaveBankAccountAsync(input, revision: null));

        Assert.Equal(("invalid_iban", "Iban"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Save(new(null, "Konto", null, "DE89370400440532013001", null, null)))));
        Assert.Equal(("required", "Iban"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Save(new(null, "Konto", null, "  ", null, null)))));
        Assert.Equal(("invalid_bic", "Bic"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Save(new(null, "Konto", null, Klangwerk, "HASPDE", null)))));

        // spaces and small letters are fine; the IBAN is stored as it is checked
        var saved = await Save(new(null, "Konto", "Hamburger Sparkasse", "de34 2005 0550 1234 5678 90", "haspdehhxxx", null));
        Assert.Equal((Klangwerk, "HASPDEHHXXX"), (saved.Iban, saved.Bic));

        // once per company
        Assert.Equal(("taken", "Iban"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Save(new(null, "Zweites", null, Klangwerk, null, null)))));

        // another company may have the same account
        var other = await app.CreateCompanyAsync("Bank " + Tag());
        var elsewhere = await app.AsAsync(TestActors.Person(other.Id, KernelRights.CompanyManage), sp =>
            Companies(sp).SaveBankAccountAsync(new(null, null, null, Klangwerk, null, null), revision: null));
        Assert.Equal(Klangwerk, elsewhere.Iban);
    }

    [DatabaseFact]
    public async Task There_is_always_at_most_one_default_bank_account()
    {
        var company = await app.CreateCompanyAsync("Standard " + Tag());
        var manager = TestActors.Person(company.Id, KernelRights.CompanyManage);

        Task<BankAccountDto> Save(BankAccountInput input, long? revision = null) =>
            app.AsAsync(manager, sp => Companies(sp).SaveBankAccountAsync(input, revision));
        Task<IReadOnlyList<BankAccountDto>> Accounts() => app.AsAsync(manager, sp => Companies(sp).BankAccountsAsync());

        // the first account is the default, even when it does not ask
        var a = await Save(new(null, "A", null, Klangwerk, null, null));
        Assert.True(a.IsDefault);

        var b = await Save(new(null, "B", null, Other, null, null));
        Assert.False(b.IsDefault);
        Assert.Equal(["A"], (await Accounts()).Where(x => x.IsDefault).Select(x => x.Label));

        // one that asks takes it from every other
        var c = await Save(new(null, "C", null, "GB82WEST12345698765432", null, null, IsDefault: true));
        var accounts = await Accounts();
        Assert.Equal(["C"], accounts.Where(x => x.IsDefault).Select(x => x.Label));
        Assert.Equal(["C", "A", "B"], accounts.Select(x => x.Label));

        // the default stays one when its form says no: there is always one
        await Save(new(c.Id, "C", null, "GB82WEST12345698765432", null, null, IsDefault: false), c.Revision);
        Assert.Equal(["C"], (await Accounts()).Where(x => x.IsDefault).Select(x => x.Label));

        // deleting the default hands it to the next in order
        await app.AsAsync(manager, sp => Companies(sp).DeleteBankAccountAsync(c.Id));
        accounts = await Accounts();
        Assert.Equal(["A"], accounts.Where(x => x.IsDefault).Select(x => x.Label));
        Assert.Equal(2, accounts.Count);

        // a deleted IBAN can be added again
        var again = await Save(new(null, "C wieder", null, "GB82WEST12345698765432", null, null));
        Assert.False(again.IsDefault);
        Assert.Single(await Accounts(), x => x.IsDefault);
    }

    [DatabaseFact]
    public async Task A_logo_is_recognised_by_its_bytes_and_a_script_in_an_svg_is_refused()
    {
        var company = await app.CreateCompanyAsync("Logo " + Tag());
        var manager = TestActors.Person(company.Id, KernelRights.CompanyManage);

        Task<CompanyLogoDto> Set(byte[] bytes) => app.AsAsync(manager, sp => Companies(sp).SetLogoAsync(bytes));

        var png = await Set(Png(120, 40));
        Assert.Equal(("image/png", 120, 40), (png.ContentType, png.Width, png.Height));
        Assert.Equal(64, png.Sha256.Length);

        // an SVG named nothing at all is an SVG by its bytes; a PNG named .svg would still be a PNG
        var svg = await Set(Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 300 100\"><rect width=\"10\" height=\"10\"/></svg>"));
        Assert.Equal(("image/svg+xml", 300, 100), (svg.ContentType, svg.Width, svg.Height));

        Assert.Equal(("unsafe_svg", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(Encoding.UTF8.GetBytes("<svg><script>alert(1)</script></svg>")))));
        Assert.Equal(("unsafe_svg", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(Encoding.UTF8.GetBytes("<svg onload=\"alert(1)\"/>")))));
        Assert.Equal(("not_an_image", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(Encoding.UTF8.GetBytes("%PDF-1.7 not a logo")))));
        Assert.Equal(("required", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set([]))));
        var large = new byte[(1024 * 1024) + 1];
        Png(1, 1).CopyTo(large, 0);
        Assert.Equal(("too_large", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(large))));

        // the refused ones changed nothing
        var stored = await app.AsAsync(manager, sp => Companies(sp).LogoAsync());
        Assert.Equal("image/svg+xml", stored?.ContentType);

        // removed, then set again: one row per company
        await app.AsAsync(manager, sp => Companies(sp).RemoveLogoAsync());
        Assert.Null(await app.AsAsync(manager, sp => Companies(sp).LogoAsync()));
        Assert.False((await app.AsAsync(manager, sp => Companies(sp).GetAsync(company.AppId)))!.HasLogo);
        await Set(Png(10, 20));
        var back = await app.AsAsync(manager, sp => Companies(sp).LogoAsync());
        Assert.Equal(("image/png", 10, 20), (back!.ContentType, back.Width, back.Height));
        Assert.True((await app.AsAsync(manager, sp => Companies(sp).GetAsync(company.AppId)))!.HasLogo);
    }

    [DatabaseFact]
    public async Task A_logo_that_cannot_be_decoded_is_refused()
    {
        var company = await app.CreateCompanyAsync("Logo " + Tag());
        var manager = TestActors.Person(company.Id, KernelRights.CompanyManage);
        Task<CompanyLogoDto> Set(byte[] bytes) => app.AsAsync(manager, sp => Companies(sp).SetLogoAsync(bytes));

        // a PNG with its signature and its size, but no picture; a signature and noise; SVGs that are none, and one without a size
        Assert.Equal(("not_an_image", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(Png(120, 40)[..33]))));
        Assert.Equal(("not_an_image", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set([.. Png(120, 40)[..8], .. Enumerable.Range(0, 40).Select(i => (byte)(i * 37))]))));
        foreach (var svg in new[]
                 {
                     "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect></svg>",
                     "<html><body><svg viewBox=\"0 0 3 1\"><rect width=\"1\" height=\"1\"/></svg></body></html>",
                     "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"10\" height=\"10\"/></svg>",
                 })
        {
            Assert.Equal(("not_an_image", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(Encoding.UTF8.GetBytes(svg)))));
        }

        Assert.Null(await app.AsAsync(manager, sp => Companies(sp).LogoAsync()));
    }

    [DatabaseFact]
    public async Task A_logo_with_too_many_pixels_or_without_a_size_is_refused()
    {
        var company = await app.CreateCompanyAsync("Logo " + Tag());
        var manager = TestActors.Person(company.Id, KernelRights.CompanyManage);
        Task<CompanyLogoDto> Set(byte[] bytes) => app.AsAsync(manager, sp => Companies(sp).SetLogoAsync(bytes));

        // a few kilobytes that fill hundreds of megabytes of memory when they are drawn
        var huge = Png(16000, 16000);
        Assert.InRange(huge.Length, 1, 100_000);
        Assert.Equal(("too_large", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(huge))));
        Assert.Equal(("too_large", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(Png(4001, 10)))));

        // the same picture inside an SVG
        var wrapped = "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" viewBox=\"0 0 300 100\"><image width=\"100\" height=\"100\" xlink:href=\"data:image/png;base64,"
            + Convert.ToBase64String(huge, Base64FormattingOptions.InsertLineBreaks) + "\"/></svg>";
        Assert.Equal(("too_large", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set(Encoding.UTF8.GetBytes(wrapped)))));

        // the signature alone says no size
        Assert.Equal(("not_an_image", "Logo"), Of(await Assert.ThrowsAnyAsync<BizException>(() => Set([.. Png(1, 1)[..8], 0]))));
        Assert.Null(await app.AsAsync(manager, sp => Companies(sp).LogoAsync()));

        Assert.Equal((4000, 400), await Size(Png(4000, 400)));
        async Task<(int?, int?)> Size(byte[] bytes) => await Set(bytes) is var logo ? (logo.Width, logo.Height) : default;
    }

    [DatabaseFact]
    public async Task Changing_needs_the_right_and_creating_an_administrator()
    {
        var company = await app.CreateCompanyAsync("Rechte " + Tag());
        var other = await app.CreateCompanyAsync("Rechte " + Tag());
        var reader = TestActors.Person(company.Id);
        var manager = TestActors.Person(company.Id, KernelRights.CompanyManage);

        // reading the own company is for every member
        Assert.NotNull(await app.AsAsync(reader, sp => Companies(sp).GetAsync(company.AppId)));
        Assert.Empty(await app.AsAsync(reader, sp => Companies(sp).BankAccountsAsync()));

        // changing it needs the right
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(reader, sp => Companies(sp).SaveAsync(company.AppId, new CompanyInput { Name = "X" }, null)))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(reader, sp => Companies(sp).SaveBankAccountAsync(new(null, null, null, Klangwerk, null, null), null)))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(reader, sp => Companies(sp).SetLogoAsync(Png(1, 1))))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(reader, sp => Companies(sp).RemoveLogoAsync()))).Code);

        // another company is neither seen nor changed, not even with the right
        Assert.Null(await app.AsAsync(manager, sp => Companies(sp).GetAsync(other.AppId)));
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(manager, sp => Companies(sp).SaveAsync(other.AppId, new CompanyInput { Name = "X" }, null)))).Code);

        // creating, listing and taking out of use is for an administrator
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(manager, sp => Companies(sp).CreateAsync(new CompanyInput { Name = "X" })))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(manager, sp => Companies(sp).ListAsync(new CompanyQuery())))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(manager, sp => Companies(sp).SetActiveAsync(company.AppId, false)))).Code);

        // an administrator changes any company
        var admin = TestActors.Admin(company.Id);
        var changed = await app.AsAsync(admin, sp => Companies(sp).SaveAsync(other.AppId, new CompanyInput { Name = "Von au\u00dfen " + Tag() }, null));
        Assert.StartsWith("Von au\u00dfen", changed.Name, StringComparison.Ordinal);
        Assert.Equal([CompanyEvents.Created, CompanyEvents.Changed], (await EventsAsync(other)).Select(e => e.Type));
    }

    [DatabaseFact]
    public async Task The_list_of_all_companies_searches_filters_and_pages()
    {
        var tag = Tag();
        var a = await app.CreateCompanyAsync($"Liste {tag} Alpha");
        await app.CreateCompanyAsync($"Liste {tag} Beta");
        var c = await app.CreateCompanyAsync($"Liste {tag} Gamma");
        var system = TestActors.System(null);
        await app.AsAsync(system, sp => Companies(sp).SetActiveAsync(c.AppId, false));

        var all = await app.AsAsync(system, sp => Companies(sp).ListAsync(new CompanyQuery(tag)));
        Assert.Equal([$"Liste {tag} Alpha", $"Liste {tag} Beta", $"Liste {tag} Gamma"], all.Items.Select(i => i.Name));

        var active = await app.AsAsync(system, sp => Companies(sp).ListAsync(new CompanyQuery(tag + " alp", Active: true)));
        Assert.Equal([a.AppId], active.Items.Select(i => i.Id));

        var inactive = await app.AsAsync(system, sp => Companies(sp).ListAsync(new CompanyQuery(tag, Active: false)));
        Assert.Equal([c.AppId], inactive.Items.Select(i => i.Id));
        Assert.False(inactive.Items[0].IsActive);

        var paged = await app.AsAsync(system, sp => Companies(sp).ListAsync(new CompanyQuery(tag, Page: new(2, 2))));
        Assert.Equal((3, 2, 2), (paged.Matching, paged.Page, paged.Pages));
        Assert.Equal([$"Liste {tag} Gamma"], paged.Items.Select(i => i.Name));

        // the search is literal: a % or _ matches only itself
        Assert.Empty((await app.AsAsync(system, sp => Companies(sp).ListAsync(new CompanyQuery(tag + "%")))).Items);
    }

    [DatabaseFact]
    public async Task A_new_company_runs_every_setup_step_in_it()
    {
        var seen = new List<string>();
        await using var own = BizFactory.With(services =>
        {
            services.AddSingleton(seen);
            services.AddScoped<ICompanySetupStep, Late>();
            services.AddScoped<ICompanySetupStep, Early>();
        });

        var company = await own.CreateCompanyAsync("Schritte");

        Assert.Equal([$"early {company.Id} {company.Id}", $"late {company.Id} {company.Id}"], seen);
    }

    internal static CompanyService Companies(IServiceProvider sp) => sp.GetRequiredService<CompanyService>();

    internal static string Tag() => Guid.NewGuid().ToString("N")[..8];

    internal static (string Code, string? Field) Of(BizException ex) => (ex.Code, ex.Field);

    /// <summary>A PNG of <paramref name="width"/> × <paramref name="height"/> pixels.</summary>
    internal static byte[] Png(int width, int height) => TestImages.Png(width, height);

    private Task<List<OutboxMessage>> EventsAsync(TestCompany company) =>
        app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var kernel = sp.GetRequiredService<KernelDbContext>();
            var all = await kernel.OutboxMessage.AsNoTracking().Where(m => m.Type.StartsWith("kernel.company.")).OrderBy(m => m.Id).ToListAsync();
            return all.Where(m => m.Payload.Contains(company.AppId.ToString(), StringComparison.Ordinal)).ToList();
        });

    private abstract class Recording(List<string> seen, IBizHost host, string name, int order) : ICompanySetupStep
    {
        public int Order => order;

        public Task RunAsync(long companyId, CancellationToken ct)
        {
            seen.Add($"{name} {companyId} {host.Actor.CompanyId}");
            return Task.CompletedTask;
        }
    }

    private sealed class Early(List<string> seen, IBizHost host) : Recording(seen, host, "early", 1);

    private sealed class Late(List<string> seen, IBizHost host) : Recording(seen, host, "late", 2);
}
