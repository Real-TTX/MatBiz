using System.Reflection;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Documents;

public sealed class DocumentHashTests
{
    private static readonly string[] JsonProperties = ["Contact", "BillingAddress", "ShippingAddress", "Seller", "Fields", "Extensions", "Stated", "TaxNotes"];

    private static DocumentHashLine Line(int position) => new()
    {
        Line = Guid.Parse($"00000000-0000-0000-0000-00000000000{position}"),
        Position = position,
        Kind = DocumentLineKind.Item,
        ItemAppId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        ItemNumber = "A-100",
        Name = "Plattenspieler",
        Description = "mit Haube",
        Quantity = 2m,
        Unit = "Stk",
        UnitPrice = 356m,
        DiscountPercent = 0m,
        Decision = new TaxDecision("taxable", "standard", 19m, TaxCategory.S, null, null, false),
        Amount = 712m,
        SourceLineAppId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
        Fields = """{"color":"black"}""",
        Extensions = """{"serial":{"number":"S1"}}""",
    };

    private static DocumentHashContent Content() => new()
    {
        Company = Guid.Parse("33333333-3333-3333-3333-333333333333"),
        Document = Guid.Parse("44444444-4444-4444-4444-444444444444"),
        TypeId = "invoicing.invoice",
        Kind = DocumentKind.Regular,
        Number = "RE-2026-0001",
        NumberRange = "invoicing.invoice",
        DocumentDate = new DateOnly(2026, 12, 11),
        SupplyDate = new DateOnly(2026, 12, 10),
        SupplyDateTo = new DateOnly(2026, 12, 12),
        DueDate = new DateOnly(2026, 12, 25),
        ValidUntil = new DateOnly(2027, 1, 10),
        ContactAppId = Guid.Parse("55555555-5555-5555-5555-555555555555"),
        Contact = """{"name":"Hafenkneipe","country":"DE","isBusiness":true}""",
        BillingAddress = """{"street":"Kai 1","city":"Hamburg"}""",
        ShippingAddress = """{"street":"Kai 2","city":"Hamburg"}""",
        // part of the frozen hashes below, which older code worked out: this number stays, unlike the one of the sample company (B-04)
        Seller = """{"name":"Klangwerk HiFi GmbH","vatId":"DE318204667"}""",
        Currency = "EUR",
        PriceMode = PriceMode.Net,
        TaxCase = "taxable",
        ExemptionReason = "none",
        DiscountPercent = 5m,
        DiscountAmount = 1m,
        DiscountLabel = "Treue",
        PaymentTermDays = 14,
        CashDiscountPercent = 2m,
        CashDiscountDays = 7,
        Reference = "Ihre Anfrage",
        Subject = "Angebot",
        IntroText = "Hallo",
        ClosingText = "Danke",
        Language = "de",
        Fields = """{"project":"P-1"}""",
        CounterOf = Guid.Parse("66666666-6666-6666-6666-666666666666"),
        IssuedAt = new DateTime(2026, 12, 11, 9, 30, 15, DateTimeKind.Utc).AddTicks(1_234_567),
        IssuedBy = 7,
        Lines = [Line(1), Line(2)],
        TaxLines = [new TaxLine("taxable", 19m, TaxCategory.S, 1424m, 270.56m, 1694.56m, 0m)],
        LinesTotal = 1424m,
        DiscountTotal = 0m,
        NetTotal = 1424m,
        TaxTotal = 270.56m,
        GrossTotal = 1694.56m,
    };

    [Fact]
    public void The_hash_is_stable_and_changes_with_every_field()
    {
        var hash = DocumentHash.Compute(Content());
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, DocumentHash.Compute(Content()));

        foreach (var property in typeof(DocumentHashContent).GetProperties())
        {
            if (property.Name == nameof(DocumentHashContent.Lines))
            {
                continue;
            }

            var changed = Clone(Content());
            property.SetValue(changed, Other(property, property.GetValue(changed)));
            Assert.True(hash != DocumentHash.Compute(changed), $"The hash ignores {property.Name}.");
        }

        foreach (var property in typeof(DocumentHashLine).GetProperties())
        {
            var line = Clone(Line(1));
            property.SetValue(line, Other(property, property.GetValue(line)));
            var changed = Content() with { Lines = [line, Line(2)] };
            Assert.True(hash != DocumentHash.Compute(changed), $"The hash ignores the line's {property.Name}.");
        }

        foreach (var decision in new[]
        {
            Line(1).Decision! with { CaseKey = "exempt" }, Line(1).Decision! with { RateClass = "reduced" }, Line(1).Decision! with { Percent = 7m },
            Line(1).Decision! with { Category = TaxCategory.Z }, Line(1).Decision! with { ExemptionCode = "VATEX" },
            Line(1).Decision! with { NoteKey = "tax.note.export" }, Line(1).Decision! with { SelfAssessed = true },
        })
        {
            var changed = Content() with { Lines = [Line(1) with { Decision = decision }, Line(2)] };
            Assert.NotEqual(hash, DocumentHash.Compute(changed));
        }

        Assert.NotEqual(hash, DocumentHash.Compute(Content() with { Lines = [Line(1)] }));
    }

    /// <summary>The hash a document of the first version got: it must come out for ever, or documents issued before would no longer verify.</summary>
    private const string FirstHash = "54683cff484104e5e3fb20f841755fe6c2ca2e309dd8827236a872a03f62945f";

    [Fact]
    public void A_hash_of_the_first_version_still_verifies()
    {
        Assert.Equal(FirstHash, DocumentHash.ComputeLike(Content(), FirstHash));

        // a document that has a hash of today, or one that fits nothing, is compared with today's
        var today = DocumentHash.Compute(Content());
        Assert.NotEqual(FirstHash, today);
        Assert.Equal(today, DocumentHash.ComputeLike(Content(), today));
        Assert.NotEqual(FirstHash, DocumentHash.ComputeLike(Content() with { Subject = "x" }, FirstHash));
        Assert.Equal(today, DocumentHash.ComputeLike(Content(), null));
    }

    [Fact]
    public void The_moment_of_the_issue_counts_to_the_microsecond()
    {
        // PostgreSQL keeps microseconds: the hash before saving and after reading is the same
        var stored = new DateTime(2026, 12, 11, 9, 30, 15, DateTimeKind.Utc).AddTicks(1_234_560);
        Assert.Equal(DocumentHash.Compute(Content()), DocumentHash.Compute(Content() with { IssuedAt = stored }));
        Assert.NotEqual(DocumentHash.Compute(Content()), DocumentHash.Compute(Content() with { IssuedAt = stored.AddTicks(10) }));
    }

    [Fact]
    public void The_json_of_a_snapshot_counts_by_its_content_not_its_form()
    {
        var hash = DocumentHash.Compute(Content());
        var same = Content() with
        {
            // jsonb gives keys back in another order and with spaces; a field without a value is no field
            Contact = """{ "isBusiness": true, "country": "DE", "name": "Hafenkneipe", "vatId": null }""",
        };

        Assert.Equal(hash, DocumentHash.Compute(same));
        Assert.Equal("""{"a":1.50,"b":[100,"x"]}""", DocumentHash.CanonicalJson("""{ "b": [1e2, "x"], "c": null, "a": 1.50 }"""));
        Assert.Null(DocumentHash.CanonicalJson("{}"));
        Assert.Null(DocumentHash.CanonicalJson(" "));
    }

    /// <summary>
    /// V-08 added <c>EInvoiceFormat</c> and <c>BuyerReference</c>: a document without them (every document issued before) keeps its text form
    /// and hash. The value below was computed with <c>MatBiz.Domain</c> of <c>next</c> before V-08 (4fcdb07), not with this code. Since the second
    /// version a new document gets another hash; the ones issued with the first, with and without an e-invoice, still verify.
    /// </summary>
    [Fact]
    public void A_document_without_e_invoice_keeps_the_hash_it_had_before()
    {
        Assert.Equal(HashBeforeV08, DocumentHash.ComputeLike(Content(), HashBeforeV08));
        Assert.DoesNotContain("eInvoiceFormat", DocumentHash.TextForm(Content()), StringComparison.Ordinal);
        Assert.DoesNotContain("buyerReference", DocumentHash.TextForm(Content()), StringComparison.Ordinal);

        var einvoice = Content() with { EInvoiceFormat = "XRechnung", BuyerReference = "04011000-12345-03" };
        Assert.Contains("\nexemptionReason=none\neInvoiceFormat=XRechnung\nbuyerReference=04011000-12345-03\ndiscountPercent=", DocumentHash.TextForm(einvoice), StringComparison.Ordinal);
        Assert.NotEqual(DocumentHash.Compute(Content()), DocumentHash.Compute(einvoice));
        Assert.Equal(FirstHashOfEInvoice, DocumentHash.ComputeLike(einvoice, FirstHashOfEInvoice));
        Assert.NotEqual(FirstHashOfEInvoice, DocumentHash.ComputeLike(einvoice with { BuyerReference = "04011000-12345-04" }, FirstHashOfEInvoice));
        Assert.NotEqual(DocumentHash.Compute(einvoice), DocumentHash.Compute(einvoice with { BuyerReference = "04011000-12345-04" }));
    }

    private const string HashBeforeV08 = "54683cff484104e5e3fb20f841755fe6c2ca2e309dd8827236a872a03f62945f";

    /// <summary>The first version of an XRechnung, worked out from the text form written down by hand, not with this code.</summary>
    private const string FirstHashOfEInvoice = "2ab566a989436625e1ee144a2b45d21a91d1f0b1dce8a78afb4a2611096bbfe1";

    /// <summary>W-04: the amounts a partner stated are in the hash of its paper and leave no trace in every other document.</summary>
    [Fact]
    public void Stated_amounts_are_in_the_hash_only_where_they_are()
    {
        Assert.DoesNotContain("stated", DocumentHash.TextForm(Content()), StringComparison.OrdinalIgnoreCase);
        var stated = Content() with { Stated = """{"taxes":[],"gross":119.00}""", Lines = [Content().Lines[0] with { StatedAmount = 712.01m }] };
        Assert.Contains("\nstated={\"gross\":119.00,\"taxes\":[]}\n", DocumentHash.TextForm(stated), StringComparison.Ordinal);
        Assert.Contains("\nline.amount=712.00\nline.statedAmount=712.01\n", DocumentHash.TextForm(stated), StringComparison.Ordinal);
    }

    /// <summary>The hash <c>Content()</c> had with the code before R-07 (6c676108), not worked out with this one.</summary>
    private const string HashBeforeR07 = "8b91071482321b6f5e1bc9b5c8e7a742b6b38cf18949578f04a5fd318250d3fe";

    /// <summary>R-07: how the number was counted and the wording of the notes are in the hash of the documents that have them; every document from before keeps its own.</summary>
    [Fact]
    public void The_counter_and_the_notes_are_in_the_hash_only_where_they_are()
    {
        Assert.Equal(HashBeforeR07, DocumentHash.Compute(Content()));
        Assert.Equal(HashBeforeR07, DocumentHash.ComputeLike(Content(), HashBeforeR07));
        var form = DocumentHash.TextForm(Content());
        Assert.All(["numberCounter", "numberPeriod", "taxNotes"], name => Assert.DoesNotContain(name, form, StringComparison.Ordinal));

        var issued = Content() with { NumberCounter = 1, NumberPeriod = string.Empty, TaxNotes = """[{"text":"Eigener Text","key":"tax.note.export","language":"de"}]""" };
        Assert.Contains("\nnumberCounter=1\nnumberPeriod=\ntaxNotes=[{\"key\":\"tax.note.export\",\"language\":\"de\",\"text\":\"Eigener Text\"}]\n", DocumentHash.TextForm(issued), StringComparison.Ordinal);
        Assert.NotEqual(DocumentHash.Compute(issued), DocumentHash.Compute(issued with { TaxNotes = issued.TaxNotes.Replace("Eigener", "Anderer", StringComparison.Ordinal) }));
    }

    [Fact]
    public void A_value_never_spans_lines()
    {
        var a = DocumentHash.Compute(Content() with { Subject = "x\nnumber=RE-1", Number = null });
        var b = DocumentHash.Compute(Content() with { Subject = "x", Number = "RE-1" });
        Assert.NotEqual(a, b);
        Assert.StartsWith(DocumentHash.Version + "\n", DocumentHash.TextForm(Content()), StringComparison.Ordinal);
        Assert.NotEqual(DocumentHash.Compute(Content() with { Subject = null }), DocumentHash.Compute(Content() with { Subject = "~" }));
    }

    private static T Clone<T>(T record)
        where T : class =>
        (T)typeof(T).GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance)!.Invoke(record, null)!;

    private static object? Other(PropertyInfo property, object? value)
    {
        if (JsonProperties.Contains(property.Name))
        {
            return """{"other":true}""";
        }

        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        return value switch
        {
            string s => s + "x",
            Guid => Guid.NewGuid(),
            DateOnly d => d.AddDays(1),
            decimal m => m + 0.01m,
            int i => i + 1,
            long l => l + 1,
            DateTime t => t.AddSeconds(1),
            Enum e => Enum.GetValues(type).Cast<object>().First(v => !v.Equals(e)),
            TaxDecision d => d with { Percent = 7m },
            IReadOnlyList<TaxLine> lines => lines.Select(l => l with { Tax = l.Tax + 0.01m }).ToList(),
            null when type == typeof(string) => "x",
            null when type == typeof(decimal) => 1m,
            null when type == typeof(long) => 1L,
            null => throw new InvalidOperationException($"No other value for {property.Name}."),
            _ => throw new InvalidOperationException($"No other value for {property.Name} ({property.PropertyType.Name})."),
        };
    }
}
