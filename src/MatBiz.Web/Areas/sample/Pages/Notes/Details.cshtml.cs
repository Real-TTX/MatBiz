using MatBiz.Sample;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sample.Pages.Notes;

/// <summary>The view of the document type <c>sample.note</c> (V-05): everything comes from <see cref="DocumentViewPage"/>.</summary>
[RequireRight(SampleModule.NotesRead)]
public sealed class DetailsModel(IServiceProvider services) : DocumentViewPage(services)
{
    protected override string TypeId => SampleModule.DocumentNote;
}
