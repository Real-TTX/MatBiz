using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>The proposal of the tax case follows what the document sells.</summary>
public sealed class SupplyCasesTests
{
    private const string G = TaxCaseKeys.IntraEuSupply;
    private const string S = TaxCaseKeys.EuService;

    private static readonly SupplyCases Eu = new(G, S);

    private static readonly SupplyLine Goods = new(SupplyKind.Goods, null);
    private static readonly SupplyLine Service = new(SupplyKind.Service, null);
    private static readonly SupplyLine Free = new(null, null);

    [Theory]
    [InlineData("DE", TaxDirection.Output, "FR", true, G, S)]
    [InlineData("DE", TaxDirection.Output, "CH", true, TaxCaseKeys.Export, TaxCaseKeys.OutsideScope)]
    [InlineData("DE", TaxDirection.Output, "CH", false, TaxCaseKeys.Export, TaxCaseKeys.Taxable)]
    [InlineData("DE", TaxDirection.Output, "DE", true, TaxCaseKeys.Taxable, TaxCaseKeys.Taxable)]
    [InlineData("DE", TaxDirection.Input, "FR", true, TaxCaseKeys.InputIntraEu, TaxCaseKeys.InputReverseCharge)]
    [InlineData("AT", TaxDirection.Output, "FR", true, G, S)]
    [InlineData("CH", TaxDirection.Output, "FR", true, TaxCaseKeys.Export, TaxCaseKeys.OutsideScope)]
    [InlineData("CH", TaxDirection.Output, "FR", false, TaxCaseKeys.Export, TaxCaseKeys.OutsideScope)]
    public void Both_cases_come_from_the_engine(string home, TaxDirection direction, string country, bool business, string goods, string service)
    {
        // what the situation says about the supply does not matter
        foreach (var supply in Enum.GetValues<SupplyKind>())
        {
            var situation = new TaxSituation(direction, false, home == "AT" ? "ATU12345675" : "DE123456789", false, country, business, business ? "FR12345678901" : null, supply);
            Assert.Equal(new SupplyCases(goods, service), SupplyCases.Of(TaxProfiles.Find(home)!, situation));
        }
    }

    [Fact]
    public void Services_alone_make_the_case_for_services()
    {
        Assert.Equal(G, Eu.ForDocument([]));
        Assert.Equal(G, Eu.ForDocument([Free]));
        Assert.Equal(G, Eu.ForDocument([Goods]));
        Assert.Equal(G, Eu.ForDocument([Goods, Service]));
        Assert.Equal(S, Eu.ForDocument([Service]));
        Assert.Equal(S, Eu.ForDocument([Service, Free]));

        // a line under another case says nothing about goods and services
        Assert.Equal(S, Eu.ForDocument([Service, Goods with { OwnCase = TaxCaseKeys.Margin }]));
        Assert.Equal(G, Eu.ForDocument([Service with { OwnCase = TaxCaseKeys.Exempt }]));
    }

    [Fact]
    public void A_new_line_gets_its_own_case_only_beside_a_proposed_one()
    {
        // the head was filled before there were lines
        Assert.Equal(S, Eu.ForLine(G, SupplyKind.Service, []));
        Assert.Null(Eu.ForLine(G, SupplyKind.Goods, []));
        Assert.Null(Eu.ForLine(G, null, []));
        Assert.Equal(S, Eu.ForLine(G, SupplyKind.Service, [Free]));
        Assert.Equal(S, Eu.ForLine(G, SupplyKind.Service, [Goods]));
        Assert.Equal(G, Eu.ForLine(S, SupplyKind.Goods, [Service]));
        Assert.Equal(G, Eu.ForLine(S, SupplyKind.Goods, [Service, Goods with { OwnCase = G }]));

        // chosen by a person: for services before any line, for services over goods, for goods over services, something else altogether
        Assert.Null(Eu.ForLine(S, SupplyKind.Goods, []));
        Assert.Null(Eu.ForLine(S, SupplyKind.Goods, [Goods]));
        Assert.Null(Eu.ForLine(G, SupplyKind.Service, [Service]));
        Assert.Null(Eu.ForLine(TaxCaseKeys.ReverseCharge, SupplyKind.Service, []));

        // no difference at home
        Assert.Null(new SupplyCases(TaxCaseKeys.Taxable, TaxCaseKeys.Taxable).ForLine(TaxCaseKeys.Taxable, SupplyKind.Service, []));
    }

    [Fact]
    public void The_case_of_all_lines_becomes_the_one_of_the_document()
    {
        var service = Service with { OwnCase = S };
        var goods = Goods with { OwnCase = G };
        Settled(S, [Service, Service], G, [service, service]);
        Settled(G, [Goods], S, [goods]);

        // both kinds, a line that follows the document, a case that does not fit the kind: nothing moves
        Settled(G, [service, Goods], G, [service, Goods]);
        Settled(G, [service, Free], G, [service, Free]);
        Settled(G, [Goods with { OwnCase = S }], G, [Goods with { OwnCase = S }]);
        Settled(G, [Service], G, [Service]);
        Settled(TaxCaseKeys.Taxable, [service], TaxCaseKeys.Taxable, [service]);

        // a line under another case keeps it and does not stand in the way
        var margin = Goods with { OwnCase = TaxCaseKeys.Margin };
        Settled(S, [Service, margin], G, [service, margin]);

        static void Settled(string head, SupplyLine[] lines, string from, SupplyLine[] given)
        {
            var settled = Eu.Settle(from, given);
            Assert.Equal(head, settled.Head);
            Assert.Equal(lines, settled.Lines);
        }
    }

    [Fact]
    public void Another_partner_gets_its_own_proposal()
    {
        var home = new SupplyCases(TaxCaseKeys.Taxable, TaxCaseKeys.Taxable);
        SupplyLine[] mixed = [Goods, Service with { OwnCase = S }];
        Assert.Equal([Goods, Service], Eu.Cleared(mixed));
        Assert.Equal(mixed, Eu.Spread(G, home.Cleared([Goods, Service])));
        Assert.Equal([Goods, Service], home.Spread(TaxCaseKeys.Taxable, [Goods, Service]));

        // chosen by a person: a case that fits no proposal, and that of the document
        var chosen = Service with { OwnCase = TaxCaseKeys.Exempt };
        Assert.Equal([chosen, Goods with { OwnCase = S }], Eu.Cleared([chosen, Goods with { OwnCase = S }]));
        Assert.Equal([Goods, Service], Eu.Spread(S, [Goods, Service]));
        Assert.Equal([Free], Eu.Spread(G, [Free]));
    }

    [Fact]
    public void Line_by_line_another_partner_changes_only_what_was_proposed()
    {
        const string E = TaxCaseKeys.Export;
        const string O = TaxCaseKeys.OutsideScope;
        const string T = TaxCaseKeys.Taxable;
        var (abroad, home) = (new SupplyCases(E, O), new SupplyCases(T, T));
        var (goods, service) = (Goods with { OwnCase = G }, Service with { OwnCase = S });

        // the case of the document is the one for services, with goods beside them
        Assert.Equal((E, null), (Eu.Moved(abroad, goods, S, O), Eu.Moved(abroad, Service, S, O)));
        Assert.Equal((null, null), (Eu.Moved(home, goods, S, T), Eu.Moved(home, Service, S, T)));
        Assert.Equal((G, null), (home.Moved(Eu, Goods, T, S), home.Moved(Eu, Service, T, S)));
        Assert.Equal((null, S), (Eu.Moved(Eu, goods, S, G), Eu.Moved(Eu, service, G, G)));

        // chosen by a person: a case that is no proposal, a line that follows the other case, the case of the document, a line nobody knows
        Assert.Equal(TaxCaseKeys.Exempt, Eu.Moved(abroad, Goods with { OwnCase = TaxCaseKeys.Exempt }, S, O));
        Assert.Equal(S, Eu.Moved(abroad, Goods with { OwnCase = S }, S, O));
        Assert.Equal(T, home.Moved(Eu, Goods with { OwnCase = T }, T, S));
        Assert.Null(Eu.Moved(abroad, Goods, S, O));
        Assert.Null(home.Moved(Eu, Goods, null, T));
        Assert.Equal(G, Eu.Moved(abroad, Free with { OwnCase = G }, S, O));
    }

    [Fact]
    public void What_nobody_can_tell_is_unclear()
    {
        Assert.False(Eu.IsUnclear(G, []));
        Assert.True(Eu.IsUnclear(G, [Free]));
        Assert.True(Eu.IsUnclear(G, [Free, Service with { OwnCase = S }]));
        Assert.True(Eu.IsUnclear(G, [Service]));
        Assert.False(Eu.IsUnclear(G, [Goods, Free]));
        Assert.True(Eu.IsUnclear(S, [Goods]));
        Assert.False(Eu.IsUnclear(S, [Free]));
        Assert.False(Eu.IsUnclear(S, [Service, Free]));
        Assert.False(Eu.IsUnclear(S, [Service, Goods]));
        Assert.False(Eu.IsUnclear(TaxCaseKeys.ReverseCharge, [Free]));
        Assert.False(new SupplyCases(TaxCaseKeys.Taxable, TaxCaseKeys.Taxable).IsUnclear(TaxCaseKeys.Taxable, [Free]));
    }
}
