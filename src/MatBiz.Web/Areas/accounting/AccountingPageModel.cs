using MatBiz.Accounting.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting;

/// <summary>What the pages of the module share: who acts, how the books are kept, and what a refusal of a service becomes.</summary>
public abstract class AccountingPageModel(IBizHost host, BooksService books) : UiPageModel
{
    private HashSet<string>? _readable;

    /// <summary>The id of the record a form makes: sent twice, it makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    /// <summary>How the books are kept (<see cref="ReadyAsync"/>).</summary>
    public BooksDto Books { get; private set; } = new();

    /// <summary>The currency of the books.</summary>
    public string Currency => Books.Currency;

    /// <summary>The id for the service; null for a form without one.</summary>
    protected Guid? ChosenId => Key == Guid.Empty ? null : Key;

    /// <summary>The zone moments are shown in to the one who acts.</summary>
    public string TimeZone => host.Actor.TimeZone;

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>The page of the record an entry was made of; null for one without, and when the one who looks may not read records of its kind.</summary>
    public string? Reference(string? type, Guid? id)
    {
        _readable ??= HttpContext.RequestServices.GetRequiredService<IModules>().Contributions<RecordTypeDefinition>(host.Actor.CompanyId).Where(d => d.Right is not { } right || Has(right)).Select(d => d.Type)
            .ToHashSet(StringComparer.Ordinal);
        return type is not null && _readable.Contains(type) ? AccountingView.Reference(type, id) : null;
    }

    /// <summary>Reads how the books are kept. Before they are set up every page leads to the one that does it.</summary>
    protected async Task<bool> ReadyAsync(CancellationToken ct)
    {
        Books = await books.GetAsync(ct);
        return Books.IsSetUp;
    }

    /// <summary>The page that sets the books up.</summary>
    protected IActionResult ToSetup() => Redirect(AccountingView.SetupPage);

    /// <summary>Runs <paramref name="action"/>: without the right 403, what is not there 404; everything else it refuses is <paramref name="refused"/>'s.</summary>
    protected async Task<IActionResult> TryAsync(Func<Task<IActionResult>> action, Func<BizException, Task<IActionResult>> refused)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(refused);
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == BizActor.ForbiddenCode)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code is "not_found" or "no_company" && ex.Field is null)
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            return await refused(ex);
        }
    }

    /// <summary>A form starts with an id of its own, and keeps it until something was made with it.</summary>
    protected void NewKey() => Key = Key == Guid.Empty ? Guid.CreateVersion7() : Key;

    /// <summary>Makes a record with the <see cref="Key"/> of the form. A form that was sent before leads where the first one went (<paramref name="there"/>, null when that record is gone).</summary>
    protected async Task<IActionResult> MakeAsync(Func<Task<IActionResult>> make, Func<Guid, Task<IActionResult?>> there)
    {
        ArgumentNullException.ThrowIfNull(make);
        ArgumentNullException.ThrowIfNull(there);
        try
        {
            return await make();
        }
        catch (BizException ex) when (ex.Code == "id_taken" && ChosenId is { } made)
        {
            if (await there(made) is { } known)
            {
                return known;
            }

            Key = Guid.Empty;
            throw new BizException(ex.Code, "accounting.Error.SentBefore");
        }
    }

    /// <summary>Does <paramref name="action"/>, says <paramref name="flash"/> and goes to <paramref name="href"/>; when nothing was done, back to <paramref name="back"/>, which says why.</summary>
    protected Task<IActionResult> DoAsync(Func<Task> action, string flash, string href, string? back = null) => TryAsync(
        async () =>
        {
            await action();
            Flash(flash);
            return Redirect(href);
        },
        BackTo(back ?? href));

    /// <summary>Goes back to <paramref name="href"/>, which says why nothing was done.</summary>
    protected Func<BizException, Task<IActionResult>> BackTo(string href) => ex =>
    {
        FlashError(Said(ex));
        return Task.FromResult<IActionResult>(Redirect(href));
    };

    /// <summary>A refusal in the language of the person; a day in it as the language writes it.</summary>
    protected static string Said(BizException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex is BizConflictException ? Text.T("accounting.Error.Conflict") : Text.T(ex.TextKey, [.. ex.Args]);
    }

    /// <summary>Says at the field <paramref name="name"/> that a day is missing: the services take a day of their own for none, and nobody would see it.</summary>
    protected void NeedDay(DateOnly? day, string name)
    {
        if (day is null && ModelState.GetValueOrDefault(name) is not { Errors.Count: > 0 })
        {
            AddError(name, Text.T("accounting.Error.DateRequired"));
        }
    }

    /// <summary>An amount typed into the field <paramref name="name"/>; null for an empty one, and with an error at the field for text that is no number.</summary>
    protected decimal? AmountOf(string? text, string name)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DocumentFormat.TryRead(text, BizLanguages.Current, out var value))
        {
            return value;
        }

        AddError(name, Text.T("accounting.Error.Number"));
        return null;
    }
}
