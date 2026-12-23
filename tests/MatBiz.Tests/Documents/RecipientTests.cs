using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents.Output;

namespace MatBiz.Tests.Documents;

/// <summary>The lines in the address window of every paper (W-02): who the paper is for stands first, whatever the address is called.</summary>
public sealed class RecipientTests
{
    private static readonly DocumentAddressDto Yard = new()
    {
        Name = "Anlieferung Hof", NameLine2 = "Tor 3", ContactPerson = "Herr Brandt", Street = "Elbchaussee 209", Street2 = "Hinterhaus", PostalCode = "22605", City = "Hamburg", Country = "DE",
    };

    [Fact]
    public void The_contact_stands_above_another_name_of_the_address()
    {
        Assert.Equal(
            ["Klangwerk GmbH", "Inh. Mara Klang", "Anlieferung Hof", "Tor 3", "Herr Brandt", "Elbchaussee 209", "Hinterhaus", "22605 Hamburg"],
            Lines(Yard, "Klangwerk GmbH", "Inh. Mara Klang"));

        // also without a contact, or without a name of its own
        Assert.Equal(["Anlieferung Hof", "Tor 3", "Herr Brandt", "Elbchaussee 209"], Lines(Yard, null, null)[..4]);
        Assert.Equal(["Klangwerk GmbH", "Inh. Mara Klang", "Herr Brandt", "Elbchaussee 209"], Lines(Yard with { Name = " " }, "Klangwerk GmbH", "Inh. Mara Klang")[..4]);
    }

    [Fact]
    public void A_name_that_is_the_same_stands_there_once()
    {
        Assert.Equal(["Klangwerk GmbH", "Tor 3", "Herr Brandt"], Lines(Yard with { Name = " KLANGWERK  GmbH " }, "Klangwerk GmbH", "Inh. Mara Klang")[..3]);
        Assert.Equal(["Klangwerk GmbH", "Buchhaltung", "Elbchaussee 209"], Lines(Yard with { Name = "Buchhaltung", NameLine2 = null, ContactPerson = "buchhaltung" }, "Klangwerk GmbH", "Buchhaltung")[..3]);
        Assert.Equal(["Mara Klang", "Tor 3", "Elbchaussee 209"], Lines(Yard with { Name = "Mara Klang", ContactPerson = "Mara Klang" }, "Mara Klang", null)[..3]);
    }

    [Fact]
    public void Without_an_address_the_contact_and_the_person_are_named_and_a_foreign_country_is_written_out()
    {
        Assert.Equal(["Klangwerk GmbH", "Inh. Mara Klang", "Frau Keller"], PrintDocumentBuilder.Recipient(null, " Klangwerk GmbH", "Inh. Mara Klang", "Frau Keller", "DE", "DE"));
        Assert.Equal("AUSTRIA", Lines(Yard with { Country = "at" }, "Klangwerk GmbH", null)[^1]);
        Assert.Equal("AUSTRIA", Lines(Yard with { Country = null }, "Klangwerk GmbH", null, "AT")[^1]);
    }

    private static List<string> Lines(DocumentAddressDto address, string? name, string? nameLine2, string country = "DE") =>
        PrintDocumentBuilder.Recipient(address, name, nameLine2, "Frau Keller", country, "DE");
}
