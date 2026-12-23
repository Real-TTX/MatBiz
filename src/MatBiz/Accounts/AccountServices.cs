using System.Threading.RateLimiting;
using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Host.Data;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Platform;
using MatBiz.Kernel.Rights;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SharePage = MatBiz.Web.Pages.Share.IndexModel;

namespace MatBiz.Host.Accounts;

/// <summary>Registering the accounts of the standalone MatBiz (K-03).</summary>
internal static class AccountServices
{
    /// <summary>The rate limit of the sign-in pages: 30 tries a minute per address.</summary>
    public const string SignInLimit = "signin";

    /// <summary>The tries of <see cref="SignInLimit"/> per minute.</summary>
    public const int SignInPerMinute = 30;

    /// <summary>The placeholders of both templates of the links (K-24), with the values of the preview.</summary>
    private static readonly (string Name, string Example)[] LinkPlaceholders =
    [
        ("Name", "Ida Muster"),
        ("Link", "https://biz.example.com/Account/Reset?token=Beispiel"),
        ("ValidUntil", "22.12.2026 14:30"),
        ("Company", "Klangwerk HiFi GmbH"),
    ];

    /// <summary>
    /// The host's database (<see cref="HostDbContext"/>, migrated after the kernel), the services behind <see cref="IAccounts"/> and
    /// <see cref="IPersonPreferences"/>, the session cookie, the gate of every page, the 403 of the administration of accounts, the rate limit
    /// of the sign-in, the language of the account and the test account of the demo.
    /// </summary>
    public static IServiceCollection AddMatBizAccounts(this IServiceCollection services)
    {
        services.AddBizDbContext<HostDbContext>();

        services.TryAddSingleton<SessionCache>();
        services.AddDatabaseCache<SessionCache>();
        services.TryAddSingleton<SetupState>();
        services.TryAddSingleton<TotpSecrets>();
        services.TryAddSingleton<TwoFactorTicket>();
        services.TryAddSingleton<SessionCookieEvents>();
        services.TryAddSingleton<IdTokenProtector>();
        services.TryAddScoped<SignInService>();
        services.TryAddScoped<IExternalSignIn, ExternalSignInService>();
        services.TryAddScoped<AccountService>();
        services.TryAddScoped<IAccounts>(sp => sp.GetRequiredService<AccountService>());
        services.TryAddScoped<IPersonPreferences, PersonPreferences>();

        // K-24: the links of "Forgot your password?" and of invitations, and their two templates in the kernel's manifest
        services.TryAddScoped<AccountLinkService>();
        services.TryAddSingleton<MailQuestion>();
        services.TryAddScoped<AccountMailService>();
        services.TryAddScoped<IAccountInvitations>(sp => sp.GetRequiredService<AccountMailService>());
        services.DescribeKernel(kernel => kernel
            .MailTemplate(AccountMailService.ResetTemplate, "mail.Template.AccountReset", LinkPlaceholders, "mail.Template.AccountReset.Subject", "mail.Template.AccountReset.Body")
            .MailTemplate(
                AccountMailService.InvitationTemplate,
                "mail.Template.AccountInvitation",
                [.. LinkPlaceholders, ("InvitedBy", "Matthias Schmoldt")],
                "mail.Template.AccountInvitation.Subject",
                "mail.Template.AccountInvitation.Body"));

        // K-04: MatIdentity decides the rights of a person with a subject (MatAccess), else the own roles do
        services.Replace(ServiceDescriptor.Scoped<IExternalAccess, MatBiz.Host.Platform.PlatformAccess>());
        services.TryAddScoped<TwoFactorService>();
        services.TryAddScoped<SetupService>();
        services.TryAddScoped<SecurityPolicyService>();
        services.AddDemoData<AccountDemo>();

        // C-01: the active accounts as a tile of the platform, the old sessions in its clean-up
        services.AddPlatformStateSource<AccountPlatformValues>();
        services.AddMaintenanceStep<SessionMaintenance>();

        services.AddAuthentication(SessionCookie.Scheme).AddCookie(SessionCookie.Scheme, SessionCookie.Configure);

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(SignInLimit, http => http.Connection.RemoteIpAddress is { } address
                ? RateLimitPartition.GetFixedWindowLimiter(
                    address.ToString(),
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = SignInPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })

                // a request without an address comes from inside the process (the tests' server), never from a browser
                : RateLimitPartition.GetNoLimiter("local"));

            // V-11: the pages of the links, open to everybody: nobody tries tokens or passwords by the thousand, and a document with many pages still loads
            limiter.AddPolicy(SharePage.RateLimit, http => http.Connection.RemoteIpAddress is { } address
                ? RateLimitPartition.GetFixedWindowLimiter(
                    address.ToString(),
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = SharePage.PerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
                : RateLimitPartition.GetNoLimiter("local"));
        });

        services.Configure<MvcOptions>(o => o.Filters.Add<SignInGate>());

        // PostConfigure: AddRazorPages sets its conventions up after this
        services.PostConfigure<RazorPagesOptions>(o =>
        {
            o.Conventions.AddFolderApplicationModelConvention("/Settings/Users", m => m.Filters.Add(new AdministratorsOnly()));
            o.Conventions.AddPageApplicationModelConvention("/Settings/Security", m => m.Filters.Add(new AdministratorsOnly()));
        });

        services.PostConfigure<RequestLocalizationOptions>(o => o.RequestCultureProviders.Insert(0, new SessionCultureProvider()));
        return services;
    }

    /// <summary>A start without a screen: the administrator of <c>MATBIZ_ADMIN_EMAIL</c> / <c>MATBIZ_ADMIN_PASSWORD</c> while there is no account.</summary>
    public static async Task SeedAdministratorAsync(this IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        await using var scope = services.CreateAsyncScope();
        var setup = scope.ServiceProvider.GetRequiredService<SetupService>();
        var email = configuration[SetupService.AdminEmailVariable];
        if (await setup.SeedAdministratorAsync(email, configuration[SetupService.AdminPasswordVariable]))
        {
            logger.LogInformation("Administrator {Email} created from {Variable}.", string.IsNullOrWhiteSpace(email) ? SetupService.DefaultAdminEmail : email, SetupService.AdminPasswordVariable);
        }
    }
}

/// <summary>
/// The test account of every Mat app in the demo (order 20, after the company): <c>admin@example.com</c> (<c>MATBIZ_E2E_EMAIL</c>) as an
/// administrator and member of Klangwerk, with the password of <c>MATBIZ_E2E_PASSWORD</c> (the test password of the family by default).
/// </summary>
internal sealed class AccountDemo(AccountService accounts, CompanyMemberService members) : IDemoData
{
    /// <summary>The variable of the address.</summary>
    public const string EmailVariable = "MATBIZ_E2E_EMAIL";

    /// <summary>The variable of the password.</summary>
    public const string PasswordVariable = "MATBIZ_E2E_PASSWORD";

    /// <summary>The address of the test account.</summary>
    public const string DefaultEmail = "admin@example.com";

    /// <summary>The password of the test account of every Mat app (docs/DEVELOPMENT.md of generation 2, "Test-Zugang").</summary>
    public const string DefaultPassword = "Start12345";

    /// <summary>The key the person's id is remembered under.</summary>
    public const string AdminKey = "account.admin";

    public int Order => 20;

    public string Key => "account";

    public static string Email => Environment.GetEnvironmentVariable(EmailVariable) is { Length: > 0 } email ? email : DefaultEmail;

    public static string Password => Environment.GetEnvironmentVariable(PasswordVariable) is { Length: > 0 } password ? password : DefaultPassword;

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var found = await accounts.FindByEmailAsync(Email, ct);
        var personId = found?.Id
            ?? (await accounts.CreateWithPasswordAsync(new AccountInput { Name = "Administrator", Email = Email, Role = AccountRole.Admin }, Password, ct)).PersonId;
        context.Remember(AdminKey, personId);

        if (context.FindAppId(CompanyDemo.CompanyKey) is { } klangwerk)
        {
            var companies = found is null ? [] : (await accounts.GetAsync(found.AppId, ct))?.CompanyIds ?? [];
            if (!companies.Contains(klangwerk))
            {
                await members.SetCompaniesAsync(personId, [.. companies, klangwerk], ct);
            }
        }
    }
}
