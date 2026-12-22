using QuestPDF.Infrastructure;

namespace MatBiz.Rendering;

/// <summary>The one setting the drawer needs before its first page: the licence of QuestPDF.</summary>
public static class RenderingSetup
{
    private static int _configured;

    /// <summary>
    /// Sets the licence of QuestPDF once (later calls do nothing). The community licence is free for a company below one million US dollars of
    /// annual revenue; whether it covers MatBiz as a product that runs at customers is the owner's decision (V-07, "Hinweise"). The application
    /// (<c>AddMatBizKernel</c>) and the tests call this at their start; <see cref="DocumentPdf"/> calls it before it draws.
    /// </summary>
    public static void Configure()
    {
        if (Interlocked.Exchange(ref _configured, 1) == 1)
        {
            return;
        }

        QuestPDF.Settings.License = LicenseType.Community;
    }
}
