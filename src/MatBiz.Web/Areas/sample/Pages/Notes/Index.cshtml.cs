using MatBiz.Sample;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sample.Pages.Notes;

/// <summary>The list of the document type <c>sample.note</c> (V-05): everything comes from <see cref="DocumentListPage"/>.</summary>
[RequireRight(SampleModule.NotesRead)]
public sealed class IndexModel(IServiceProvider services) : DocumentListPage(services)
{
    protected override string TypeId => SampleModule.DocumentNote;
}
