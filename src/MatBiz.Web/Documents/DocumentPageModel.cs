using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Documents;

/// <summary>
/// What the pages of a document type share (V-05): the type, the services (from the scope of the page, so that a page of a module only names
/// its type), the answer to a refusal of the core (403 without the right, 404 when the module is off or the document is not there).
/// </summary>
/// <param name="services">The services of the scope of the request (a page of a module passes on what its constructor got).</param>
public abstract class DocumentPageModel(IServiceProvider services) : UiPageModel
{
    /// <summary>The document type of the page (<c>sales.quote</c>).</summary>
    protected abstract string TypeId { get; }

    /// <summary>
    /// The choices of a field of the type that is no free text (W-03: the location of a goods receipt), by its key: value and name. A field with an empty
    /// list is not shown at all. None by default.
    /// </summary>
    protected virtual Task<IReadOnlyDictionary<string, IReadOnlyList<Choice>>> FieldChoicesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<Choice>>>(new Dictionary<string, IReadOnlyList<Choice>>());

    /// <summary>The documents of the core.</summary>
    protected IDocuments Documents => Service<IDocuments>();

    /// <summary>Who acts.</summary>
    protected BizActor Actor => Service<IBizHost>().Actor;

    /// <summary>The language of the person.</summary>
    public string Language => BizLanguages.Normalize(Actor.Language);

    /// <summary>The type as the person sees it; null when it is not there for the person (see <see cref="RefuseType"/>).</summary>
    protected async Task<DocumentTypeDto?> TypeAsync(CancellationToken ct) =>
        (await Documents.TypesAsync(ct)).FirstOrDefault(t => t.Id == TypeId);

    /// <summary>The answer when <see cref="TypeAsync"/> found nothing: 404 when the module is off (or there is no such type), else 403.</summary>
    protected IActionResult RefuseType()
    {
        var types = Service<IDocumentTypes>();
        var company = Actor.CompanyId;
        return company is null || types.Find(TypeId) is not { } type || types.On(company).All(t => t.Definition.Id != TypeId) || Actor.Has(type.Definition.ReadPermission)
            ? NotFound()
            : StatusCode(StatusCodes.Status403Forbidden);
    }

    /// <summary>The answer to a refusal of the core that is no problem of the form: 403, 404; null for one the form shows.</summary>
    protected IActionResult? Refusal(BizException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex.Code switch
        {
            BizActor.ForbiddenCode => StatusCode(StatusCodes.Status403Forbidden),
            "module_off" or "not_found" or "no_company" => NotFound(),
            _ => null,
        };
    }

    /// <summary>The list of the type (<c>/sample/Notes</c>): its <c>PagePath</c>, else the folder of this page.</summary>
    protected string ListHref(DocumentTypeDto type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.PagePath is { Length: > 0 } path)
        {
            return path;
        }

        var here = Request.Path.Value ?? "/";
        var slash = here.TrimEnd('/').LastIndexOf('/');
        return slash > 0 ? here[..slash] : here;
    }

    /// <summary>
    /// The answer to a post for the document <paramref name="id"/> that is no draft any more (sent or cancelled in another window, also while the
    /// post waited for that): its view, which says that nothing was saved. Null for a draft, a new document and the script, which draws no form.
    /// </summary>
    protected async Task<IActionResult?> FixedAsync(DocumentTypeDto type, Guid? id, CancellationToken ct)
    {
        if (WantsJson || id is not { } key || await Documents.GetAsync(key, ct) is not { } stored || stored.TypeId != TypeId || stored.Phase == DocumentPhase.Draft)
        {
            return null;
        }

        FlashError(T("doc.Editor.Fixed"));
        return Redirect(ListHref(type) + "/Details?id=" + key);
    }

    /// <summary>Whether the request asks for JSON (the script of the editor) rather than the page.</summary>
    protected bool WantsJson => Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);

    /// <summary>A text of the catalogue in the language of the person.</summary>
    protected string T(string key, params object[] args) => Text.In(Language, key, args);

    /// <summary>A service of the request's scope.</summary>
    protected T Service<T>()
        where T : notnull => services.GetRequiredService<T>();

    /// <summary>A service of the request's scope that may be missing (a part of another package); null then.</summary>
    protected T? OptionalService<T>()
        where T : class => services.GetService<T>();
}
