using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Architecture.Bad.Business;
using MatBiz.Tests.Architecture.Bad.Data;
using MatBiz.Tests.Architecture.Bad.Pages;

namespace MatBiz.Tests.Architecture;

/// <summary>The counter-check: each rule reports its type of <see cref="ArchitectureRules.BadNamespace"/>, which breaks it on purpose, by name.</summary>
public sealed class ArchitectureRulesTests
{
    [Fact]
    public void A_service_with_a_queryable_is_reported()
    {
        var violation = Assert.Single(ArchitectureRules.LeakingServiceMembers([typeof(QueryableService)], []));
        Assert.StartsWith(typeof(QueryableService).FullName + ".Notes()", violation, StringComparison.Ordinal);
        Assert.Contains("IQueryable<SampleNoteDto>", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void A_service_that_returns_an_entity_is_reported()
    {
        var violation = Assert.Single(ArchitectureRules.LeakingServiceMembers([typeof(EntityService)], []));
        Assert.StartsWith(typeof(EntityService).FullName + ".Find()", violation, StringComparison.Ordinal);
        Assert.Contains(nameof(BadEntity), violation, StringComparison.Ordinal);
    }

    [Fact]
    public void A_public_DbContext_is_reported()
    {
        var violation = Assert.Single(ArchitectureRules.PublicDataTypes([typeof(BadDbContext)], []));
        Assert.Equal($"{typeof(BadDbContext).FullName} is public and a DbContext", violation);
    }

    [Fact]
    public void A_service_that_takes_the_request_is_reported()
    {
        var violation = Assert.Single(ArchitectureRules.ServiceDependencies([typeof(RequestService)], []));
        Assert.Equal($"{typeof(RequestService).FullName}: constructor takes IHttpContextAccessor accessor", violation);
    }

    [Fact]
    public void A_page_that_reads_its_page_number_from_the_route_is_reported() =>
        Assert.Equal(
            [
                typeof(AlwaysFirstPage).FullName + ".Number: bound to the route value page",
                typeof(AlwaysFirstPage).FullName + ".OnGetPreview: page bound to the route value page",
            ],
            ArchitectureRules.BoundToTheRouteValuePage([typeof(AlwaysFirstPage)]));

    /// <summary>A module without tables (V-06) has neither <c>Models/</c> nor <c>Data/</c>; one of the two alone is a mistake, and so is a page.</summary>
    [Fact]
    public void A_module_without_its_folders_or_with_a_page_is_reported()
    {
        var root = Directory.CreateTempSubdirectory("mbz-folders-").FullName;
        try
        {
            string Module(string name, params string[] folders)
            {
                foreach (var folder in folders)
                {
                    Directory.CreateDirectory(Path.Combine(root, name, folder));
                }

                return Path.Combine(root, name);
            }

            Assert.Empty(ArchitectureRules.ModuleFolders([Module("Tables", "Models", "Data", "Business"), Module("Documents", "Business")]));
            Assert.EndsWith("Half: the folder Data/ is missing", Assert.Single(ArchitectureRules.ModuleFolders([Module("Half", "Models", "Business")])), StringComparison.Ordinal);
            Assert.EndsWith("Empty: the folder Business/ is missing", Assert.Single(ArchitectureRules.ModuleFolders([Module("Empty", "Other")])), StringComparison.Ordinal);
            var paged = Module("Paged", "Business");
            File.WriteAllText(Path.Combine(paged, "Business", "Index.cshtml"), "@page");
            Assert.EndsWith(": a page in a module", Assert.Single(ArchitectureRules.ModuleFolders([paged])), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Each_rule_reports_only_its_own_bad_types()
    {
        var bad = typeof(BadDbContext).Assembly.GetTypes()
            .Where(t => (t.Namespace ?? string.Empty).StartsWith(ArchitectureRules.BadNamespace, StringComparison.Ordinal))
            .ToList();

        Assert.Equal(
            [typeof(BadDbContext).FullName!, typeof(BadEntity).FullName!],
            ArchitectureRules.PublicDataTypes(bad, []).Select(v => v.Split(' ')[0]).Order(StringComparer.Ordinal));
        Assert.Equal(
            [typeof(EntityService).FullName!, typeof(QueryableService).FullName!],
            ArchitectureRules.LeakingServiceMembers(bad.Where(t => t.Namespace!.EndsWith(".Business", StringComparison.Ordinal)), [])
                .Select(v => v[..v.LastIndexOf('.', v.IndexOf(':', StringComparison.Ordinal))])
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            [typeof(RequestService).FullName!],
            ArchitectureRules.ServiceDependencies(bad.Where(t => t.Namespace!.EndsWith(".Business", StringComparison.Ordinal)), []).Select(v => v.Split(':')[0]));
    }

    [Fact]
    public void A_module_outside_ModuleIds_or_with_a_missing_text_is_reported()
    {
        var violations = ArchitectureRules.ModuleIdsAndTexts([new BadModule()], new HashSet<string>(["nowhere.Module.Name", "nowhere.Module.Description"], StringComparer.Ordinal));
        Assert.Equal(
            [
                $"{typeof(BadModule).FullName}: the id \"nowhere\" is not in ModuleIds",
                $"{typeof(BadModule).FullName}: the text \"nowhere.Right.Read\" is not in the catalogue",
            ],
            violations);
    }

    [Fact]
    public void A_type_outside_the_namespaces_of_data_that_uses_data_is_reported()
    {
        var violations = ArchitectureRules.DataUse([typeof(DataReadingPage), typeof(BadDbContext), typeof(BadEntity)], ["MatBiz.Tests.Architecture.Bad.Data"]);

        Assert.Contains($"{typeof(DataReadingPage).FullName} uses {typeof(BadDbContext).FullName}", violations);
        Assert.Contains($"{typeof(DataReadingPage).FullName} uses {typeof(BadEntity).FullName}", violations);
        Assert.Contains(violations, v => v.Contains("uses Microsoft.EntityFrameworkCore.", StringComparison.Ordinal));
        Assert.All(violations, v => Assert.StartsWith(typeof(DataReadingPage).FullName!, v, StringComparison.Ordinal));
    }

    [Fact]
    public void The_real_tests_skip_the_bad_types() =>
        Assert.DoesNotContain(ArchitectureRules.TypesOf([typeof(BadDbContext).Assembly]), t => t == typeof(BadDbContext) || t == typeof(QueryableService));

    [Theory]
    [InlineData("<form method=\"post\"><mat-buttons save=\"x\" delete-handler=\"Delete\" /></form>", true)]
    [InlineData("<form method=\"post\" asp-page-handler=\"\"><mat-buttons save=\"x\" delete-handler=\"Delete\" /></form>", false)]
    [InlineData("<form method=\"post\" action=\"/x\"><button type=\"submit\">x</button></form>", false)]
    [InlineData("<form method=\"post\"><button type=\"submit\" asp-page-handler=\"Delete\">x</button></form>", false)]
    [InlineData("<form method=\"post\"><button type=\"button\">y</button><button>x</button></form>", true)]
    [InlineData("<form method=\"get\"><button type=\"submit\">x</button></form>", false)]
    public void A_form_beside_other_handlers_without_its_own_is_found(string page, bool found)
    {
        const string One = "public Task<IActionResult> OnPostAsync(CancellationToken ct) { }";
        Assert.Equal(found, ArchitectureRules.FormsWithoutTheirHandler(page, One + "public IActionResult OnPostDelete() { }").Count == 1);
        Assert.Empty(ArchitectureRules.FormsWithoutTheirHandler(page, One));
    }

    [Theory]
    [InlineData("<form method=\"post\" asp-page-handler=\"\"></form>", "id list")]
    [InlineData("<form method=\"post\" asp-page-handler=\"\" asp-route-id=\"@Model.Id\"></form>", "list")]
    [InlineData("<form method=\"post\" asp-page-handler=\"\" asp-route-id=\"@Model.Id\" asp-route-list=\"@Model.ListId\"></form>", "")]
    [InlineData("<form method=\"post\" asp-page-handler=\"Delete\"></form>", "")]
    [InlineData("<form method=\"post\"></form>", "")]
    public void A_form_for_its_own_handler_without_the_record_of_its_page_is_found(string page, string missing)
    {
        const string Model = """
            [BindProperty(SupportsGet = true)]
            public Guid? Id { get; set; }
            [BindProperty(SupportsGet = true, Name = "list")]
            public string? ListId { get; set; }
            [BindProperty(SupportsGet = true)]
            public string? ReturnUrl { get; set; }
            [BindProperty(SupportsGet = true)]
            public ContactKind Kind { get; set; }
            [BindProperty]
            public string? Name { get; set; }
            """;
        Assert.Equal(missing, string.Join(' ', ArchitectureRules.FormsWithoutTheirRecord(page, Model).Select(m => m.Key)));
    }

    [Theory]
    [InlineData("var all = db.Note.IgnoreQueryFilters().ToList();", true)]
    [InlineData("var all = db.Note.IgnoreQueryFilters([BizDbContext.CompanyFilter]);", true)]
    [InlineData("var all = db.Note.IgnoreQueryFilters([\"Company\", \"SoftDelete\"]);", true)]
    [InlineData("var gone = db.Note.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]);", false)]
    [InlineData("var gone = db.Note.IgnoreQueryFilters(", false)]
    [InlineData("var notes = db.Note.ToList();", false)]
    public void Switching_the_company_filter_off_is_found(string line, bool found) =>
        Assert.Equal(found, ArchitectureRules.SwitchesCompanyFilterOff(line));

    [Fact]
    public void German_in_a_literal_is_found_but_not_in_a_comment()
    {
        const string Source = "// Grüße\nvar a = \"ok\"; /* Straße */\nvar b = \"Größe\";\nvar c = @\"x \"\"ä\"\" y\";\nvar d = '\\'';\n";
        var literals = ArchitectureRules.Literals(Source).ToList();
        Assert.Equal([(2, "ok"), (3, "Größe"), (4, "x \"\"ä\"\" y"), (5, "\\'")], literals);
    }

    /// <summary>A module whose id is not in <see cref="ModuleIds"/> and whose right has no text.</summary>
    private sealed class BadModule : BizModule
    {
        public override string Id => "nowhere";

        public override ModuleTier Tier => ModuleTier.Extension;

        public override ModuleArea Area => ModuleArea.Operations;

        public override void Describe(ModuleBuilder module) => module.Right("nowhere.read", "nowhere.Right.Read", RightLevel.Viewer);
    }
}
