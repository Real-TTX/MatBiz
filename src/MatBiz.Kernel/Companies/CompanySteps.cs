namespace MatBiz.Kernel.Companies;

/// <summary>
/// A step that a new company needs (the seam of K-02): K-04 lays out the default roles, K-05 the state of the modules. After
/// <see cref="CompanyService.CreateAsync"/> has saved the company, every registered step runs in its <see cref="Order"/>, acting in the new
/// company (<c>IBizHost.Actor.CompanyId</c> is <c>companyId</c>). Register one with <c>services.AddScoped&lt;ICompanySetupStep, …&gt;()</c>
/// (or <c>TryAddEnumerable</c>).
/// </summary>
public interface ICompanySetupStep
{
    /// <summary>When the step runs: lower first.</summary>
    int Order { get; }

    /// <summary>Prepares <paramref name="companyId"/>; called once, right after the company was created.</summary>
    Task RunAsync(long companyId, CancellationToken ct);
}

/// <summary>
/// A step for a person who just became a member of a company (<see cref="CompanyMemberService"/>): K-04 gives the person the default role
/// there. Runs after the membership was saved, acting in that company.
/// </summary>
public interface ICompanyMemberStep
{
    /// <summary>When the step runs: lower first.</summary>
    int Order { get; }

    /// <summary>The person <paramref name="personId"/> became a member of <paramref name="companyId"/>.</summary>
    Task JoinedAsync(long companyId, long personId, CancellationToken ct);

    /// <summary>The person <paramref name="personId"/> is no member of <paramref name="companyId"/> any more (K-04: it loses its roles there).</summary>
    Task LeftAsync(long companyId, long personId, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>The company a call works in, as <see cref="CompanyResolver"/> found it: the number the actor carries and the id outside the database.</summary>
/// <param name="Id">The company's key (<c>BizActor.CompanyId</c>).</param>
/// <param name="AppId">The company's id outside the database (the cookie <c>matbiz.company</c>, <c>CompanyDto.Id</c>).</param>
public sealed record ResolvedCompany(long Id, Guid AppId);
