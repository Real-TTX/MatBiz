using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using MatBiz.Kernel.Texts;

namespace MatBiz.Tests.Support;

/// <summary>
/// The texts of the web (MatBiz.Web) and of the host are in the catalogue before any test runs, whichever runs first: a test that reads them alone
/// (<c>TextCatalogTests</c>) passes without a class before it. The sources of the tests' own texts stay where they are.
/// </summary>
internal static class TextSources
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "A test assembly: the catalogue of the app is filled once for every test.")]
    internal static void AddAppTexts()
    {
        TextCatalog.AddSource(typeof(Web.Hosting.MatBizWeb).Assembly);
        TextCatalog.AddSource(typeof(Domain.Tax.TaxTexts).Assembly);
        TextCatalog.AddSource(typeof(Program).Assembly);
    }
}
