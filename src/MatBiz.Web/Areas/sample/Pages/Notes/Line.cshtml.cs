using MatBiz.Sample;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sample.Pages.Notes;

/// <summary>The page of a line of a sample note (V-05): everything comes from <see cref="DocumentLinePage"/>.</summary>
[RequireRight(SampleModule.NotesRead)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => SampleModule.DocumentNote;
}
