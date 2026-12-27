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

    /// <summary>See the event catalogue, the counters and the given-up events, and deliver one again (<c>/Settings/Events</c>, <c>GET /api/apps/v1/events</c>).</summary>
    public const string EventsRead = "kernel.events.read";

    /// <summary>Create, change, test and delete the webhooks of the company (<c>/Settings/Webhooks</c>, <c>/api/apps/v1/webhooks</c>).</summary>
    public const string WebhooksManage = "kernel.webhooks.manage";

    /// <summary>Define the custom fields of the company's kinds of record (<c>/Settings/Fields</c>, <c>POST/PUT /api/apps/v1/fields/…</c>).</summary>
    public const string FieldsManage = "kernel.fields.manage";

    /// <summary>Keep the value lists of the company: add, rename, reorder, switch off (<c>/Settings/Lookups</c>, <c>POST/PUT /api/apps/v1/lookups/…</c>).</summary>
    public const string LookupsManage = "kernel.lookups.manage";

    /// <summary>Manage the roles, the matrix of rights and the persons of the company (<c>/Company/People</c>, <c>/Company/Roles</c>, <c>/Company/Rights</c>; K-04).</summary>
    public const string RolesManage = "kernel.roles.manage";

    /// <summary>Create and revoke the keys of other programs (<c>/Company/ApiKeys</c>; K-04).</summary>
    public const string ApiKeysManage = "kernel.apikeys.manage";

    /// <summary>"Mail einrichten": the sender settings of the company and the mail templates, a test mail, sending again (<c>/Settings/Mail</c>); the server itself only administrators.</summary>
    public const string MailManage = "kernel.mail.manage";

    /// <summary>"Mail-Protokoll lesen": the log of the company's mails (<c>/Settings/Mail/Log</c>, <c>GET /api/apps/v1/mail/deliveries</c>).</summary>
    public const string MailRead = "kernel.mail.read";

    /// <summary>"Importieren": CSV files into the targets of the modules (<c>/transfer/import</c>, <c>POST /api/apps/v1/transfer/imports/{type}</c>; K-21), always with the right of the target.</summary>
    public const string TransferImport = "kernel.transfer.import";

    /// <summary>"Exportieren": the sources of the modules as CSV (<c>/transfer/export</c>, <c>GET /api/apps/v1/transfer/exports/{type}</c>; K-21), always with the right of the source.</summary>
    public const string TransferExport = "kernel.transfer.export";

    /// <summary>Connect the company with MatPaper or MatDo and end it (<c>/Settings/Connections/MatPaper</c>, <c>/MatDo</c>; C-07, C-08). The connections of the installation stay with its administrators.</summary>
    public const string ConnectionsManage = "kernel.connections.manage";

    /// <summary>See what was filed in MatPaper and the receipts fetched from there (<c>GET /api/apps/v1/archive/…</c>; C-07).</summary>
    public const string ArchiveRead = "kernel.archive.read";

    /// <summary>File again or afterwards, fetch receipts and decide about them (<c>/api/apps/v1/archive/…</c>; C-07).</summary>
    public const string ArchiveManage = "kernel.archive.manage";
}
