using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Web.Documents;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>
/// Between the forms of the editor and the document (<see cref="DocumentFormBinder"/>, V-05): the head and the page of a line, numbers in the language
/// of the person both ways, what cannot be read or is out of range at its field, problems at the field of the head or of the line.
/// </summary>
public sealed class DocumentFormBinderTests
{
    private static readonly DocumentTypeDto Type = new()
    {
        Id = "sample.note",
        ModuleId = "sample",
        ApiSegment = "doc-notes",
        Name = "Beispielbeleg",
        Title = "Beispielbeleg",
        Fields = [new DocumentFieldDto("project", DocumentFieldType.Text, false, "Projekt"), new DocumentFieldDto("hours", DocumentFieldType.Number, false, "Stunden")],
        LineFields = [new DocumentFieldDto("color", DocumentFieldType.Text, false, "Farbe")],
    };

    private static readonly PaymentTermDto Net14 = new(Guid.NewGuid(), "14 Tage netto", 14, 0m, 0, true, 1, 1);

    private static readonly PaymentTermDto Cash = new(Guid.NewGuid(), "14 Tage, 2 % Skonto", 14, 2m, 7, false, 2, 1);

    [Fact]
    public void Numbers_are_read_as_people_type_them()
    {
        var head = DocumentFormBinder.ToInput(new DocumentForm { PriceMode = "Gross", Discount = "1.234,56", DiscountKind = "amount" }, Type, [Net14], "de");
        Assert.Empty(head.Errors);
        Assert.Equal((PriceMode.Gross, 1234.56m, (decimal?)null), (head.Input.PriceMode, head.Input.DiscountAmount!.Value, head.Input.DiscountPercent));

        var line = DocumentFormBinder.ToLine(new DocumentLineForm { Name = "A", Quantity = "1.234,56", UnitPrice = "1234.56", DiscountPercent = "2,5" }, Type, "de");
        Assert.Empty(line.Errors);
        Assert.Equal((1234.56m, 1234.56m, 2.5m), (line.Line.Quantity, line.Line.UnitPrice, line.Line.DiscountPercent));
        Assert.Equal(0.325m, DocumentFormBinder.ToLine(new DocumentLineForm { Name = "B", UnitPrice = "0,3250" }, Type, "de").Line.UnitPrice);

        // and back in the language of the person, without grouping (so that the form reads it back unchanged)
        var german = DocumentFormBinder.Line(line.Line, "de");
        Assert.Equal(("1234,56", "1234,56", "2,5"), (german.Quantity, german.UnitPrice, german.DiscountPercent));
        Assert.Equal("1234.56", DocumentFormBinder.Line(line.Line, "en").Quantity);
        Assert.Equal("1234.56", DocumentFormBinder.FromInput(head.Input, [Net14], "en").Discount);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void A_form_reads_back_what_it_wrote_in_both_languages(string language)
    {
        // V-05-logic-1, V-05-pages-1: in English 1,200 was read as 1.2 and 12.345 as 12345
        decimal[] quantities = [1200m, 2.125m, 1200.5m, 12.345m, -3m, -1234567.125m];
        decimal[] prices = [12.345m, 1234.56m, 0.325m, 1234567.89m, -1200m, -0.3250m];
        foreach (var (quantity, price) in quantities.Zip(prices))
        {
            var line = new DocumentLineInput { Name = "A", Quantity = quantity, UnitPrice = price, DiscountPercent = 12.5m, RateClass = "standard" };
            var back = DocumentFormBinder.ToLine(DocumentFormBinder.Line(line, language), Type, language);
            Assert.Empty(back.Errors);
            Assert.Equal((quantity, price, 12.5m), (back.Line.Quantity, back.Line.UnitPrice, back.Line.DiscountPercent));
        }

        var input = new DocumentInput
        {
            DiscountAmount = 1234.56m,
            PaymentTermDays = 30,
            CashDiscountPercent = 2.5m,
            CashDiscountDays = 10,
            Fields = new Dictionary<string, JsonElement> { ["hours"] = JsonSerializer.SerializeToElement(1200m) },
        };
        var head = DocumentFormBinder.ToInput(DocumentFormBinder.FromInput(input, [Net14], language), Type, [Net14], language);
        Assert.Empty(head.Errors);
        Assert.Equal((1234.56m, 30, 2.5m, 10), (head.Input.DiscountAmount!.Value, head.Input.PaymentTermDays, head.Input.CashDiscountPercent, head.Input.CashDiscountDays));
        Assert.Equal(1200m, head.Input.Fields!["hours"].GetDecimal());

        // what a person of the language types
        decimal Read(string text) => DocumentFormBinder.ToLine(new DocumentLineForm { Name = "A", Quantity = text }, Type, language).Line.Quantity;
        Assert.Equal(language == "en" ? 1200m : 1.2m, Read("1,200"));
        Assert.Equal(language == "en" ? 12.345m : 12345m, Read("12.345"));
        Assert.Equal(1234567.89m, Read(language == "en" ? "1,234,567.89" : "1.234.567,89"));
        Assert.Equal(-1200m, Read(language == "en" ? "-1,200" : "-1.200"));

        // the other way of writing still counts where it is clear (Amount.TryParse)
        Assert.Equal(1234.56m, Read(language == "en" ? "1.234,56" : "1234.56"));
    }

    [Fact]
    public void What_is_no_number_or_no_date_stands_at_its_field()
    {
        Assert.Contains(DocumentFormBinder.ToInput(new DocumentForm { DocumentDate = "11.12." }, Type, [], "de").Errors, e => e.Key == "Input.DocumentDate");
        Assert.Contains(DocumentFormBinder.ToLine(new DocumentLineForm { Name = "B", Quantity = "zwei" }, Type, "de").Errors, e => e.Key == "Line.Quantity");
    }

    [Fact]
    public void A_field_the_type_does_not_know_is_dropped()
    {
        var input = DocumentFormBinder.ToInput(new DocumentForm { Fields = new() { ["project"] = "Gastraum", ["hours"] = "2,5", ["secret"] = "x" } }, Type, [], "de").Input;
        Assert.Equal(["hours", "project"], input.Fields!.Keys.Order());
        Assert.Equal(2.5m, input.Fields["hours"].GetDecimal());

        var line = DocumentFormBinder.ToLine(new DocumentLineForm { Name = "A", Fields = new() { ["color"] = "rot", ["size"] = "XL" } }, Type, "de").Line;
        Assert.Equal(["color"], line.Fields!.Keys);
    }

    [Fact]
    public void A_term_of_the_company_brings_its_days_and_cash_discount()
    {
        var chosen = DocumentFormBinder.ToInput(new DocumentForm { PaymentTerm = Cash.Id.ToString() }, Type, [Net14, Cash], "de").Input;
        Assert.Equal((14, 2m, 7), (chosen.PaymentTermDays, chosen.CashDiscountPercent, chosen.CashDiscountDays));

        var custom = DocumentFormBinder.ToInput(new DocumentForm { PaymentTerm = "custom", PaymentTermDays = "45", CashDiscountPercent = "3", CashDiscountDays = "10" }, Type, [Net14], "de").Input;
        Assert.Equal((45, 3m, 10), (custom.PaymentTermDays, custom.CashDiscountPercent, custom.CashDiscountDays));
        Assert.Equal(DocumentFormBinder.CustomTerm, DocumentFormBinder.FromInput(custom, [Net14], "de").PaymentTerm);
        Assert.Equal(Net14.Id.ToString("D"), DocumentFormBinder.FromInput(custom with { PaymentTermDays = 14, CashDiscountPercent = 0m, CashDiscountDays = 0 }, [Net14, Cash], "de").PaymentTerm);
    }

    [Fact]
    public void The_fields_of_extensions_become_their_data()
    {
        var form = new DocumentLineForm { Name = "A", Ext = new() { ["vtest.serial.serial"] = "SN-1", ["vtest.serial.checked"] = "true", ["vtest.serial.count"] = "1,5" } };
        LineFieldType? Kind(string key) => key switch
        {
            "vtest.serial.checked" => LineFieldType.Bool,
            "vtest.serial.count" => LineFieldType.Number,
            _ => LineFieldType.Text,
        };

        var data = DocumentFormBinder.ToLine(form, Type, "de", extensionType: Kind).Line.Extensions!["vtest.serial"];
        Assert.Equal("SN-1", data.GetProperty("serial").GetString());
        Assert.True(data.GetProperty("checked").GetBoolean());
        Assert.Equal(1.5m, data.GetProperty("count").GetDecimal());
    }

    [Fact]
    public void A_problem_stands_at_the_field_of_the_head_or_of_the_line()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        DocumentProblemDto[] problems =
        [
            new("quantity_exceeds_open", "Lines.Quantity", second, true, "Zu viel"),
            new("tax_buyer_vat_id_missing", "Contact.VatId", null, true, "USt-IdNr. fehlt"),
            new("lines_missing", "Lines", null, true, "Keine Position"),
            new("ext.vtest.serial.serial", "ext.vtest.serial.serial", first, true, "Seriennummer"),
            new("field_required", "Fields.project", null, true, "Projekt fehlt"),
            new("contact_missing", "Contact", null, true, "Kontakt fehlt"),
        ];

        var head = new ModelStateDictionary();
        DocumentFormBinder.AddProblems(head, problems);
        Assert.Equal("USt-IdNr. fehlt", head["Input.TaxCase"]!.Errors.Single().ErrorMessage);
        Assert.Equal("Keine Position", head["Input.Lines"]!.Errors.Single().ErrorMessage);
        Assert.Equal("Projekt fehlt", head["Input.Fields[project]"]!.Errors.Single().ErrorMessage);
        Assert.Equal("Kontakt fehlt", head["Input.ContactId"]!.Errors.Single().ErrorMessage);
        Assert.DoesNotContain(head.Keys, k => k.Contains("Quantity", StringComparison.Ordinal)); // the line's own, on its page

        var line = new ModelStateDictionary();
        DocumentFormBinder.AddLineProblems(line, problems, second);
        Assert.Equal("Zu viel", line["Line.Quantity"]!.Errors.Single().ErrorMessage);
        Assert.Single(line);
        var other = new ModelStateDictionary();
        DocumentFormBinder.AddLineProblems(other, problems, first);
        Assert.Equal("Seriennummer", other["Line.Ext[vtest.serial.serial]"]!.Errors.Single().ErrorMessage);
    }

    [Fact]
    public void The_round_trip_keeps_every_field_of_the_document()
    {
        // V-05-logic-7, V-05-pages-8: every property of DocumentInput the head carries comes back as it was; the lines are the stored ones
        var lines = new[]
        {
            new DocumentLineInput
            {
                Id = Guid.NewGuid(), ItemId = Guid.NewGuid(), ItemNumber = "A-1", Name = "Folie", Description = "weiss, 100 V", Quantity = 2m, Unit = "Rolle",
                UnitPrice = 15m, DiscountPercent = 5m, TaxCase = "taxable", RateClass = "reduced", SourceLineId = Guid.NewGuid(),
                Fields = new Dictionary<string, JsonElement> { ["color"] = JsonSerializer.SerializeToElement("rot") },
            },
            new DocumentLineInput { Id = Guid.NewGuid(), Kind = DocumentLineKind.Text, Name = "Erste Zeile\nzweite Zeile" },
        };
        var input = new DocumentInput
        {
            Id = Guid.NewGuid(),
            Revision = 4,
            DocumentDate = new DateOnly(2026, 12, 1),
            SupplyDate = new DateOnly(2026, 11, 1),
            SupplyDateTo = new DateOnly(2026, 11, 30),
            DueDate = new DateOnly(2027, 1, 31),
            ValidUntil = new DateOnly(2026, 12, 31),
            ContactId = Guid.NewGuid(),
            Contact = new DocumentPartyDto
            {
                Number = "K-1", Name = "Hafen GmbH", NameLine2 = "Einkauf", ContactPerson = "Jana Wolf", Email = "j@hafen.example", Country = "DE",
                IsBusiness = true, VatId = "DE123456789", TaxNumber = "12/345", BuyerReference = "991-12345-67", InvoiceEmail = "rechnung@hafen.example", Language = "de",
            },
            BillingAddress = new DocumentAddressDto { Name = "Hafen GmbH", NameLine2 = "Buchhaltung", ContactPerson = "Jana Wolf", Street = "Kai 1", Street2 = "Haus B", PostalCode = "20457", City = "Hamburg", Country = "DE" },
            ShippingAddress = new DocumentAddressDto { Name = "Lager", Street = "Hafenstrasse 4", Street2 = "Tor 3", PostalCode = "28197", City = "Bremen", Country = "DE" },
            Currency = "EUR",
            PriceMode = PriceMode.Gross,
            TaxCase = "taxable",
            ExemptionReason = "Grund",
            DiscountPercent = 3m,
            DiscountLabel = "Treue",
            PaymentTermDays = 21,
            CashDiscountPercent = 2m,
            CashDiscountDays = 7,
            Reference = "PO-7",
            Subject = "Beschallung",
            IntroText = "Hallo,\nwie besprochen.",
            ClosingText = "Gruss",
            Language = "en",
            Fields = new Dictionary<string, JsonElement> { ["project"] = JsonSerializer.SerializeToElement("Gastraum") },
            Lines = lines,
        };

        foreach (var language in new[] { "de", "en" })
        {
            var back = DocumentFormBinder.ToInput(DocumentFormBinder.FromInput(input, [Net14], language), Type, [Net14], language, input).Input;
            Assert.Equal(input with { Fields = null }, back with { Fields = null });
            Assert.Equal("Gastraum", back.Fields!["project"].GetString());

            // the page of a line gives the line back as it was
            foreach (var line in lines)
            {
                var again = DocumentFormBinder.ToLine(DocumentFormBinder.Line(line, language), Type, language, line).Line;
                Assert.Equal(line with { Fields = null }, again with { Fields = null });
            }
        }
    }

    [Fact]
    public void What_the_form_does_not_carry_stays_as_stored()
    {
        var stored = new DocumentInput
        {
            ContactId = Guid.NewGuid(),
            Contact = new DocumentPartyDto { Name = "Hafen GmbH", BuyerReference = "991-12345-67" },
            Lines = [new DocumentLineInput { Id = Guid.NewGuid(), Name = "A", Quantity = 1m, UnitPrice = 5m, SourceLineId = Guid.NewGuid() }],
        };

        // the head never carries the lines: they stay as stored; a field that is there and empty is cleared
        var form = DocumentFormBinder.FromInput(stored, [], "de");
        form.Contact.BuyerReference = null;
        var back = DocumentFormBinder.ToInput(form, Type, [], "de", stored).Input;
        Assert.Null(back.Contact!.BuyerReference);
        Assert.Same(stored.Lines, back.Lines);

        // the page of a line without the source of the line keeps the stored one
        var lineForm = DocumentFormBinder.Line(stored.Lines[0], "de");
        lineForm.SourceLineId = null;
        Assert.Equal(stored.Lines[0].SourceLineId, DocumentFormBinder.ToLine(lineForm, Type, "de", stored.Lines[0]).Line.SourceLineId);
    }

    [Fact]
    public void A_due_date_of_its_own_goes_with_another_term_or_document_date()
    {
        var stored = new DocumentInput { DocumentDate = new DateOnly(2026, 12, 1), PaymentTermDays = 14, DueDate = new DateOnly(2027, 1, 31) };
        var form = DocumentFormBinder.FromInput(stored, [Net14, Cash], "de");
        Assert.Equal("2027-01-31", form.DueDate);
        Assert.Equal(new DateOnly(2027, 1, 31), DocumentFormBinder.ToInput(form, Type, [Net14, Cash], "de", stored).Input.DueDate);

        form.PaymentTerm = Cash.Id.ToString("D");
        Assert.Null(DocumentFormBinder.ToInput(form, Type, [Net14, Cash], "de", stored).Input.DueDate);

        form.PaymentTerm = form.TermShown;
        form.DocumentDate = "2026-12-05";
        Assert.Null(DocumentFormBinder.ToInput(form, Type, [Net14, Cash], "de", stored).Input.DueDate);
    }

    [Fact]
    public void Without_an_item_a_line_has_no_item_number_and_another_item_is_named()
    {
        // V-05-pages-11: the picker was cleared and a free text written; the hidden number of the old item must not stay
        var free = DocumentFormBinder.ToLine(new DocumentLineForm { ItemNumber = "A-00142", Name = "Montage", Quantity = "1", UnitPrice = "50", PriceSource = "Sonderpreis", AutoPrice = "50" }, Type, "de");
        Assert.Equal((null, null, false), (free.Line.ItemNumber, free.Line.PriceSource, free.ItemChanged));

        var item = Guid.NewGuid().ToString();
        var kept = DocumentFormBinder.ToLine(new DocumentLineForm { ItemId = item, ItemOf = item, ItemNumber = "A-00143", Name = "Folie", Quantity = "1", UnitPrice = "15" }, Type, "de");
        Assert.Equal(("A-00143", false), (kept.Line.ItemNumber, kept.ItemChanged));

        // V-05-pages-7: the picker names B, text and price are still A's: the page takes B first
        var other = DocumentFormBinder.ToLine(new DocumentLineForm { ItemId = Guid.NewGuid().ToString(), ItemOf = item, ItemNumber = "A-00143", Name = "Folie", UnitPrice = "15" }, Type, "de");
        Assert.True(other.ItemChanged);
    }

    [Fact]
    public void A_price_of_the_editor_keeps_its_source_and_a_typed_one_has_none()
    {
        var item = Guid.NewGuid().ToString();
        var auto = DocumentFormBinder.ToLine(new DocumentLineForm { ItemId = item, ItemOf = item, Name = "Folie", UnitPrice = "13,00", AutoPrice = "13,00", PriceSource = "Sonderpreis" }, Type, "de");
        Assert.Equal("Sonderpreis", auto.Line.PriceSource);
        var plain = DocumentFormBinder.ToLine(new DocumentLineForm { ItemId = item, ItemOf = item, Name = "Folie", UnitPrice = "15,00", AutoPrice = "15,00" }, Type, "de");
        Assert.Equal(string.Empty, plain.Line.PriceSource);
        var typed = DocumentFormBinder.ToLine(new DocumentLineForm { ItemId = item, ItemOf = item, Name = "Folie", UnitPrice = "9,50", AutoPrice = "13,00", PriceSource = "Sonderpreis" }, Type, "de");
        Assert.Null(typed.Line.PriceSource);
    }

    [Fact]
    public void Text_that_cannot_be_read_or_is_out_of_range_stands_at_its_field()
    {
        // V-05-pages-10, V-05-logic-4: never 0, 1 or 14 in place of what was typed, never a 500 from the core
        var head = new DocumentForm
        {
            SupplyDate = "2026-12-10",
            SupplyDateTo = "2026-12-01",
            PaymentTerm = DocumentFormBinder.CustomTerm,
            PaymentTermDays = "99999999999",
            CashDiscountPercent = "200",
            Discount = "110",
        };
        Assert.Superset(
            new HashSet<string> { "Input.SupplyDateTo", "Input.PaymentTermDays", "Input.CashDiscountPercent", "Input.Discount" },
            DocumentFormBinder.ToInput(head, Type, [], "de").Errors.Select(e => e.Key).ToHashSet());

        HashSet<string> LineErrors(DocumentLineForm form) => [.. DocumentFormBinder.ToLine(form, Type, "de").Errors.Select(e => e.Key)];
        Assert.Superset(new HashSet<string> { "Line.Quantity", "Line.UnitPrice" }, LineErrors(new DocumentLineForm { Name = "A", Quantity = "10 x", UnitPrice = "12,50 EUR" }));
        Assert.Superset(new HashSet<string> { "Line.UnitPrice", "Line.DiscountPercent" }, LineErrors(new DocumentLineForm { Name = "B", Quantity = "1", UnitPrice = "1.200,-", DiscountPercent = "110" }));

        // V-05-logic-10: an empty price of a line of an item is no 0; a typed 0 is a price
        var item = Guid.NewGuid().ToString();
        Assert.Contains("Line.UnitPrice", LineErrors(new DocumentLineForm { ItemId = item, ItemOf = item, Name = "C", Quantity = "1", UnitPrice = string.Empty }));
        Assert.Empty(LineErrors(new DocumentLineForm { ItemId = item, ItemOf = item, Name = "C", Quantity = "1", UnitPrice = "0" }));
    }
    [Fact]
    public void A_number_under_one_is_never_grouped()
    {
        // V-05-pages-16: "0.125" in German was read as 125
        decimal Read(string text, string language) => DocumentFormBinder.ToLine(new DocumentLineForm { Name = "A", Quantity = text }, Type, language).Line.Quantity;
        Assert.Equal(0.125m, Read("0.125", "de"));
        Assert.Equal(-0.125m, Read("-0.125", "de"));
        Assert.Equal(0.125m, Read("0,125", "en"));
        Assert.Equal(12345m, Read("12.345", "de"));
        Assert.Equal(0.085m, DocumentFormBinder.ToLine(new DocumentLineForm { Name = "A", UnitPrice = "0.085" }, Type, "de").Line.UnitPrice);
    }

    [Fact]
    public void Emptied_numbers_are_no_defaults()
    {
        // V-05-pages-10 (rest): an emptied quantity became 1, emptied days of "Andere" 0
        var line = DocumentFormBinder.ToLine(new DocumentLineForm { Name = "A", Quantity = string.Empty, UnitPrice = "5", Drawn = "Name,Quantity,UnitPrice" }, Type, "de");
        Assert.Contains(line.Errors, e => e.Key == "Line.Quantity");
        var head = DocumentFormBinder.ToInput(new DocumentForm { PaymentTerm = DocumentFormBinder.CustomTerm, PaymentTermDays = string.Empty }, Type, [Net14], "de");
        Assert.Contains(head.Errors, e => e.Key == "Input.PaymentTermDays");
    }

    [Fact]
    public void A_due_date_typed_with_another_term_stays()
    {
        // V-05-pages-14: the date typed after the new term was dropped
        var stored = new DocumentInput { PaymentTermDays = 14 };
        var form = DocumentFormBinder.FromInput(stored, [Net14, Cash], "de");
        (form.PaymentTerm, form.DueDate) = (Cash.Id.ToString("D"), "2027-01-31");
        var binding = DocumentFormBinder.ToInput(form, Type, [Net14, Cash], "de", stored);
        Assert.Equal((new DateOnly(2027, 1, 31), true, false), (binding.Input.DueDate!.Value, binding.DueKept, binding.DueDropped));
    }

    [Fact]
    public void Data_of_extensions_the_page_does_not_draw_stay()
    {
        // V-05-pages-21, V-05-kernel-2: the page dropped data of an extension that is off and keys it does not draw, and a text's description
        var stored = new DocumentLineInput
        {
            Name = "A",
            Quantity = 1m,
            Extensions = new Dictionary<string, JsonElement>
            {
                ["vtest.serial"] = JsonSerializer.SerializeToElement(new { serial = "SN-1", lot = "L7" }),
                ["other.data"] = JsonSerializer.SerializeToElement(new { x = 1 }),
            },
        };
        var form = DocumentFormBinder.Line(stored, "de");
        form.Ext = new() { ["vtest.serial.serial"] = "SN-2" };
        form.Drawn = "Name,Quantity,UnitPrice,Ext[vtest.serial.serial]";
        var data = DocumentFormBinder.ToLine(form, Type, "de", stored).Line.Extensions!;
        Assert.Equal(("SN-2", "L7", 1), (data["vtest.serial"].GetProperty("serial").GetString(), data["vtest.serial"].GetProperty("lot").GetString(), data["other.data"].GetProperty("x").GetInt32()));

        form.Ext = [];
        form.Drawn = "Name,Quantity,UnitPrice";
        Assert.Equal(2, DocumentFormBinder.ToLine(form, Type, "de", stored).Line.Extensions!.Count);

        var text = new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "Ein Text", Description = "Ein Absatz" };
        var textForm = DocumentFormBinder.Line(text, "de");
        textForm.Drawn = "Name";
        Assert.Equal("Ein Absatz", DocumentFormBinder.ToLine(textForm, Type, "de", text).Line.Description);
    }
}
