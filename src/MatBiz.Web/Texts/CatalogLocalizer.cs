using MatBiz.Kernel.Texts;
using Microsoft.Extensions.Localization;

namespace MatBiz.Web.Texts;

/// <summary>The marker type of the interface texts: <c>IStringLocalizer&lt;SharedResource&gt;</c>, injected into the pages as <c>L</c>.</summary>
public sealed class SharedResource;

/// <summary>A thin <see cref="IStringLocalizer"/> over <see cref="TextCatalog"/> in the language of the request (<c>L["sample.Title"]</c>).</summary>
public sealed class CatalogLocalizer : IStringLocalizer
{
    public LocalizedString this[string name]
    {
        get
        {
            var text = TextCatalog.Find(name, BizLanguages.Current);
            return new LocalizedString(name, text ?? name, resourceNotFound: text is null);
        }
    }

    public LocalizedString this[string name, params object[] arguments]
    {
        get
        {
            var found = this[name];
            return new LocalizedString(name, Text.T(name, arguments), found.ResourceNotFound);
        }
    }

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => TextCatalog.Keys.Select(k => this[k]);
}

/// <summary>The typed form of <see cref="CatalogLocalizer"/>: every type reads the one catalogue.</summary>
public sealed class CatalogLocalizer<T> : IStringLocalizer<T>
{
    private readonly CatalogLocalizer _inner = new();

    public LocalizedString this[string name] => _inner[name];

    public LocalizedString this[string name, params object[] arguments] => _inner[name, arguments];

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => _inner.GetAllStrings(includeParentCultures);
}

/// <summary>Every localizer of the application reads the one catalogue.</summary>
public sealed class CatalogLocalizerFactory : IStringLocalizerFactory
{
    private static readonly CatalogLocalizer Shared = new();

    public IStringLocalizer Create(Type resourceSource) => Shared;

    public IStringLocalizer Create(string baseName, string location) => Shared;
}
