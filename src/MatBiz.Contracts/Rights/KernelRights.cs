namespace MatBiz.Contracts.Rights;

/// <summary>The rights of the kernel (<c>kernel.*</c>); K-04 declares them and gives them to roles.</summary>
public static class KernelRights
{
    /// <summary>Read the audit log of the company (<c>/Settings/Audit</c>, <c>GET /api/apps/v1/audit</c>).</summary>
    public const string AuditRead = "kernel.audit.read";
}
