namespace MatBiz.Tests.Architecture;

/// <summary>The pages: they call services, live in their folders and carry no inline style or script (the security header of F-05 forbids both).</summary>
public sealed class PageTests
{
    [Fact]
    public void Page_models_take_no_DbContext() =>
        Expect.None(ArchitectureRules.PageModelDependencies([Layers.Web, Layers.Host]));

    [Fact]
    public void No_page_reads_its_page_number_from_the_route() =>
        Expect.None(ArchitectureRules.BoundToTheRouteValuePage(ArchitectureRules.TypesOf([Layers.Web, Layers.Host])));

    [Fact]
    public void Every_page_lives_under_Pages_or_an_area() =>
        Expect.None(ArchitectureRules.PagesOutsideTheirFolders(Repo.Web).Concat(ArchitectureRules.PagesOutsideTheirFolders(Repo.Host)));

    [Fact]
    public void The_form_of_a_page_with_other_handlers_names_its_own() =>
        Expect.None(ArchitectureRules.FormsWithoutTheirHandler([Repo.Web, Repo.Host]));

    [Fact]
    public void The_form_of_such_a_page_keeps_its_record_in_the_address() =>
        Expect.None(ArchitectureRules.FormsWithoutTheirRecord([Repo.Web, Repo.Host]));

    [Fact]
    public void No_page_has_an_inline_style_or_script() =>
        Expect.None(ArchitectureRules.InlineStylesAndScripts([Repo.Web, Repo.Host]));

    [Fact]
    public void Every_banner_is_one_MatUi_knows()
    {
        Expect.None(ArchitectureRules.UnknownAlerts([Repo.Web, Repo.Host]));
        Assert.Equal((2, "error"), Assert.Single(ArchitectureRules.UnknownAlerts("<div class=\"mat-alert mat-alert--info\">\n<div class=\"mat-alert mat-alert--error\">")));
    }
}
