using System.Text.RegularExpressions;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.TestBase;

/// <summary>What the test base must never let into the product, and the rules its scripts keep. No database needed.</summary>
public sealed partial class DoorTests
{
    [Fact]
    public async Task The_product_has_no_test_door()
    {
        // no source file of the product knows the header ...
        var knowing = Files(SourceTree.Src, ".cs", ".cshtml", ".json")
            .Where(f => File.ReadAllText(f).Contains(TestBizHost.Header, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Empty(knowing);

        // ... no product assembly has a host besides the standalone one (and the one of dotnet ef, K-01, which is always nobody) ...
        var hosts = new[] { typeof(Program), typeof(IBizHost), typeof(Web.Hosting.MatBizWeb), typeof(Sample.SampleServices) }
            .Select(t => t.Assembly)
            .SelectMany(a => a.GetTypes())
            .Where(t => typeof(IBizHost).IsAssignableFrom(t) && !t.IsInterface)
            .Select(t => t.FullName)
            .ToList();
        Assert.Equal(["MatBiz.Host.Platform.StandaloneBizHost", "MatBiz.Kernel.Data.BizDbDependencies+DesignTimeHost"], hosts.Order(StringComparer.Ordinal));
        Assert.Equal(BizActor.Nobody, Kernel.Data.BizDbDependencies.DesignTime.Host.Actor);

        // ... and the app without the fixture's door sees nobody in a request that carries it
        await using var app = new TestApp(db: null, sample: false);
        using var scope = app.Services.CreateScope();
        var http = new DefaultHttpContext();
        http.Request.Headers[TestBizHost.Header] = "anything";
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = http;
        var actor = scope.ServiceProvider.GetRequiredService<IBizHost>().Actor;
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = null;

        Assert.Null(actor.PersonId);
        Assert.False(actor.IsAdmin);
    }

    [Fact]
    public void No_script_starts_edge_or_chrome()
    {
        // tests/e2e names the headless shell (chrome-headless-shell, chromium_headless_shell) and nothing else of that family
        var files = Files(Path.Combine(SourceTree.Root, "tests", "e2e"), ".mjs", ".js", ".cjs", ".json", ".sh", ".ps1").ToList();
        Assert.NotEmpty(files);

        var found = files
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, i, line)))
            .Where(x => x.line.Contains("msedge", StringComparison.OrdinalIgnoreCase) || Branded().IsMatch(x.line))
            .Select(x => $"{SourceTree.Relative(x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();

        Assert.Empty(found);
    }

    [Fact]
    public void No_test_reads_the_wall_clock()
    {
        // the fixture's clock (BizFactory.Clock) is the only time a test knows; the words are split so this file does not find itself
        string[] words = ["DateTime" + ".Now", "DateTime" + ".UtcNow", "DateTime" + ".Today", "DateTimeOffset" + ".Now", "DateTimeOffset" + ".UtcNow"];
        var found = Files(Path.Combine(SourceTree.Root, "tests"), ".cs")
            .Where(f => words.Any(w => File.ReadAllText(f).Contains(w, StringComparison.Ordinal)))
            .Select(f => SourceTree.Relative(f))
            .ToList();

        Assert.Empty(found);
    }

    private static IEnumerable<string> Files(string folder, params string[] extensions) =>
        SourceTree.Files(folder).Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase));

    /// <summary>"chrome" that is not part of the shell's name.</summary>
    [GeneratedRegex("chrome(?!-headless-shell)", RegexOptions.IgnoreCase)]
    private static partial Regex Branded();
}
