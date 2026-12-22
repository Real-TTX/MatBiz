using MatBiz.Sample;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sample.Pages.Notes;

/// <summary>The editor of the document type <c>sample.note</c> (V-05): everything comes from <see cref="DocumentEditPage"/>.</summary>
[RequireRight(SampleModule.NotesRead)]
public sealed class EditModel(IServiceProvider services) : DocumentEditPage(services)
{
    protected override string TypeId => SampleModule.DocumentNote;
}
