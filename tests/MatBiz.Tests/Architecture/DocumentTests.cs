using MatBiz.Kernel.Data;

namespace MatBiz.Tests.Architecture;

/// <summary>The documents of every module live in the kernel (V-04): only <c>MatBiz.Kernel</c> knows their tables.</summary>
public sealed class DocumentTests
{
    [Fact]
    public void Only_the_kernel_knows_the_entities_of_documents()
    {
        var entities = Layers.Kernel.GetTypes()
            .Where(t => t.Namespace == "MatBiz.Kernel.Documents" && typeof(BizEntity).IsAssignableFrom(t))
            .ToList();
        Assert.Contains(entities, t => t.Name == "Document");
        Assert.Contains(entities, t => t.Name == "DocumentLine");
        Assert.Contains(entities, t => t.Name == "DocumentLink");
        Assert.All(entities, t => Assert.False(t.IsVisible, $"{t.FullName} is visible outside the kernel."));

        // internal, so only the kernel (and its tests) can name them: the kernel opens its internals to test projects only
        var friends = Layers.Kernel.GetCustomAttributes(typeof(System.Runtime.CompilerServices.InternalsVisibleToAttribute), false)
            .Cast<System.Runtime.CompilerServices.InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName)
            .ToList();
        Assert.NotEmpty(friends);
        Assert.All(friends, f => Assert.EndsWith(".Tests", f, StringComparison.Ordinal));
    }

    /// <summary>The texts of the problems are made at run time (<c>doc.Problem.&lt;code&gt;</c>): every code of the core and of the tax engine has one.</summary>
    [Fact]
    public void Every_problem_of_a_document_has_its_text()
    {
        var keys = ArchitectureRules.TextEntries(Layers.All).Where(e => e.Language == "en").Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var codes = typeof(MatBiz.Domain.Tax.TaxProblems).GetFields()
            .Concat(Layers.Kernel.GetType("MatBiz.Kernel.Documents.DocumentService+Codes", throwOnError: true)!.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            .Select(f => (string)f.GetValue(null)!)
            .ToList();
        Assert.True(codes.Count > 20);
        Expect.None(codes.Where(c => !keys.Contains("doc.Problem." + c)).Select(c => "doc.Problem." + c + " is missing"));
    }
}
