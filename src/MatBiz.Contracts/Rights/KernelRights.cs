namespace MatBiz.Contracts.Rights;

/// <summary>The rights of the kernel (<c>kernel.*</c>); K-04 declares them and gives them to roles.</summary>
public static class KernelRights
{
    /// <summary>Read the audit log of the company (<c>/Settings/Audit</c>, <c>GET /api/apps/v1/audit</c>).</summary>
    public const string AuditRead = "kernel.audit.read";

    /// <summary>Change the master data of the company: general data, tax, bank accounts, logo (<c>/Company</c>, <c>PUT /api/apps/v1/company</c>).</summary>
    public const string CompanyManage = "kernel.company.manage";

    /// <summary>Switch the modules of the company on and off (<c>POST /api/apps/v1/modules/{id}/enable</c>, the page "Modules" of K-06).</summary>
    public const string ModulesManage = "kernel.modules.manage";

    /// <summary>Change the patterns of the company's number ranges and where a range goes on (<c>/Settings/Numbers</c>, <c>PUT /api/apps/v1/numbers/{key}</c>).</summary>
    public const string NumbersManage = "kernel.numbers.manage";

    /// <summary>Change the settings of the company (<c>/Settings/General</c>, <c>/Settings/Module</c>, <c>PUT /api/apps/v1/settings/{module}?level=company</c>).</summary>
    public const string SettingsManage = "kernel.settings.manage";
}
