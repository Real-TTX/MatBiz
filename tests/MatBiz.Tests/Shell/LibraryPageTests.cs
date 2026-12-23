using MatBiz.Tests.Support;

namespace MatBiz.Tests.Shell;

/// <summary>How the pages of MatBiz.Web reach the host's layout (after MatDo's architecture test).</summary>
public sealed class LibraryPageTests
{
    /// <summary>
    /// A host's own _ViewStart at /Pages/_ViewStart.cshtml hides a library's at the same path (the standalone MatBiz has one, MatCloud too), so MatBiz.Web has
    /// none: every page names _BizLayout itself, which sits inside the host's layout (IBizHost.Layout).
    /// </summary>
    [Fact]
    public void Every_page_of_the_library_names_its_layout_and_there_is_no_ViewStart()
    {
        var web = Path.Combine(SourceTree.Src, "MatBiz.Web");
        Assert.Empty(SourceTree.Files(web, "_ViewStart.cshtml"));
        var pages = SourceTree.Files(web, "*.cshtml")
            .Where(p => File.ReadLines(p).FirstOrDefault()?.StartsWith("@page", StringComparison.Ordinal) == true)
            .ToList();
        Assert.NotEmpty(pages);
        var missing = pages
            .Where(p => !File.ReadAllText(p).Contains("Layout = \"_BizLayout\";", StringComparison.Ordinal))
            .Select(SourceTree.Relative)
            .ToList();

        // the page behind a link (V-11): its reader has no account, so the host gives it a layout without the menu (IBizHost.PublicLayout)
        const string shared = "src/MatBiz.Web/Pages/Share/Index.cshtml";
        Assert.Equal([shared], missing);
        Assert.Contains("Layout = Host.PublicLayout;", File.ReadAllText(pages.Single(p => SourceTree.Relative(p) == shared)), StringComparison.Ordinal);
    }

    /// <summary>
    /// The imports at the root of MatBiz.Web hold for the areas too (Razor reads every _ViewImports from the root of the project down; the sample's page
    /// compiles with no _ViewImports of its own), so an area needs no copy.
    /// </summary>
    [Fact]
    public void The_imports_of_the_library_are_at_its_root()
    {
        var web = Path.Combine(SourceTree.Src, "MatBiz.Web");
        var imports = File.ReadAllText(Path.Combine(web, "_ViewImports.cshtml"));
        Assert.Contains("@using MatUi.Razor", imports, StringComparison.Ordinal);
        Assert.Contains("@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers", imports, StringComparison.Ordinal);
        Assert.Contains("@addTagHelper *, MatUi", imports, StringComparison.Ordinal);
        Assert.Contains("@inject IStringLocalizer<SharedResource> L", imports, StringComparison.Ordinal);
    }
}
