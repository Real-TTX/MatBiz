namespace MatBiz.Contracts.Companies;

/// <summary>
/// The read contract of the company's master data for modules, the document kernel and the PDF (K-02): always the company of the one who
/// acts, never another. No module reads settings or the schema <c>kernel</c> for name, address, tax numbers, bank or logo.
/// </summary>
public interface ICompanyReader
{
    /// <summary>The master data of the actor's company, with its bank accounts and sender line.</summary>
    /// <exception cref="BizException"><c>no_company</c>: the actor works in no company.</exception>
    Task<CompanyDto> CurrentAsync(CancellationToken ct = default);

    /// <summary>The logo of the actor's company; null when it has none (or the actor works in no company).</summary>
    Task<CompanyLogoDto?> LogoAsync(CancellationToken ct = default);
}

/// <summary>The events of companies (ARCHITECTURE 4.3), published through the kernel's outbox.</summary>
public static class CompanyEvents
{
    /// <summary>A company was created (payload <see cref="CompanyEvent"/>).</summary>
    public const string Created = "kernel.company.created";

    /// <summary>The master data, a bank account or the logo of a company changed, or it was taken into use again.</summary>
    public const string Changed = "kernel.company.changed";

    /// <summary>A company was taken out of use.</summary>
    public const string Deactivated = "kernel.company.deactivated";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}

/// <summary>The payload of the events of a company.</summary>
/// <param name="Id">The company.</param>
/// <param name="Name">Its name.</param>
/// <param name="Slug">Its short name.</param>
/// <param name="IsActive">Whether it is in use.</param>
public sealed record CompanyEvent(Guid Id, string Name, string Slug, bool IsActive);
