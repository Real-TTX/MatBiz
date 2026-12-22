using System.Collections.Concurrent;
using System.Net.Sockets;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;

namespace MatBiz.Tests.Mail;

/// <summary>
/// The app of the mail tests: a test way (<see cref="Transport"/>, the way "own server", in memory), a module that is off by default and brings a
/// template (<see cref="MailTemplateModule"/>), the API of K-20 under <c>/api/apps/v1</c> (K-16 mounts it in the product) and, when asked,
/// MatSMTP of the platform as if <c>MATSMTP_HOST</c> were set.
/// </summary>
public sealed class MailFactory : BizFactory
{
    /// <summary>The MatSMTP of <see cref="WithPlatform"/>.</summary>
    public static readonly PlatformSmtp Platform = new("matsmtp", 2025, "relay", "relay-secret", "app@matsmtp.test", MailSecurity.StartTls);

    public MailFactory()
        : this(new TestMailTransport(), platform: false)
    {
    }

    private MailFactory(TestMailTransport transport, bool platform)
        : base(services =>
        {
            services.AddSingleton(transport);
            services.AddScoped<IMailTransport>(sp => sp.GetRequiredService<TestMailTransport>());
            services.AddBizModule(new MailTemplateModule());
            services.AddSingleton<IStartupFilter, MailApiEndpoints>();
            if (platform)
            {
                services.RemoveAll<PlatformSmtp>();
                services.AddSingleton(Platform);
            }
        })
    {
        Transport = transport;
    }

    /// <summary>An app of its own where MatSMTP of the platform decides the way.</summary>
    public static MailFactory WithPlatform() => new(new TestMailTransport(), platform: true);

    /// <summary>The test way: what it got, whether it is set up and which subjects fail.</summary>
    public TestMailTransport Transport { get; }

    /// <summary>The background service.</summary>
    public MailSender Sender => Services.GetRequiredService<MailSender>();

    /// <summary>The rows of <c>kernel.MailDelivery</c> of <paramref name="companyId"/>, straight from the table.</summary>
    internal Task<List<MailDelivery>> DeliveriesAsync(long companyId) =>
        AsAsync(TestActors.System(companyId), sp => sp.GetRequiredService<KernelDbContext>().Set<MailDelivery>().AsNoTracking().OrderBy(d => d.Id).ToListAsync());

    /// <summary>How many rows of <c>kernel.MailContent</c> <paramref name="companyId"/> has.</summary>
    internal Task<int> ContentsAsync(long companyId) =>
        AsAsync(TestActors.System(companyId), sp => sp.GetRequiredService<KernelDbContext>().Set<MailContent>().CountAsync());

    /// <summary>The outbox rows of the kernel of <paramref name="companyId"/> of one type.</summary>
    internal Task<List<OutboxMessage>> EventsAsync(long companyId, string type) =>
        AsAsync(TestActors.System(null), sp => sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == companyId && m.Type == type).ToListAsync());

    /// <summary>A short random tag that keeps the names and subjects of the tests apart.</summary>
    public static string Tag() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>A new company with <paramref name="email"/> (null: none) and <paramref name="language"/>.</summary>
    public Task<TestCompany> CompanyAsync(string name, string? email = null, string language = "de") => AsAsync(TestActors.System(null), async sp =>
    {
        var companies = sp.GetRequiredService<CompanyService>();
        var company = await companies.CreateAsync(new CompanyInput { Name = $"{name} {Tag()}", Email = email, Language = language });
        var id = await companies.IdOfAsync(company.Id) ?? throw new InvalidOperationException("The company is gone.");
        return new TestCompany(id, company.Id, company.Slug);
    });

    /// <summary>Queues <paramref name="request"/> as <paramref name="actor"/>.</summary>
    public Task<MailDeliveryDto> QueueAsync(BizActor actor, MailRequest request) =>
        AsAsync(actor, sp => sp.GetRequiredService<IMail>().QueueAsync(request));

    /// <summary>Sends until nothing is due.</summary>
    public async Task SendAllDueAsync()
    {
        while (await Sender.SendDueAsync() == MailSender.BatchSize)
        {
        }
    }

    private sealed class MailApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/mail", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => MailApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}

/// <summary>The test classes that share one <see cref="MailFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class MailCollection : ICollectionFixture<MailFactory>
{
    public const string Name = "mail";
}

/// <summary>
/// A way in memory (registered last, so it wins over the own server): keeps every message, is set up while <see cref="IsAvailable"/>, and
/// fails with "unreachable" for a subject in <see cref="Failing"/>.
/// </summary>
public sealed class TestMailTransport : IMailTransport
{
    /// <summary>The sender address of this way.</summary>
    public const string Address = "rechnung@mail.test";

    public MailWay Way => MailWay.Smtp;

    public bool IsAvailable { get; set; } = true;

    public string? FromAddress => Address;

    /// <summary>Every message it took.</summary>
    public ConcurrentQueue<MimeMessage> Sent { get; } = new();

    /// <summary>The subjects it fails on.</summary>
    public ConcurrentDictionary<string, bool> Failing { get; } = new(StringComparer.Ordinal);

    /// <summary>The messages with <paramref name="subject"/>.</summary>
    public IReadOnlyList<MimeMessage> With(string subject) => [.. Sent.Where(m => m.Subject == subject)];

    public Task SendAsync(MimeMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Failing.ContainsKey(message.Subject ?? string.Empty))
        {
            throw new SocketException((int)SocketError.ConnectionRefused);
        }

        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

/// <summary>A module that is off until a company switches it on, with one template (<see cref="Notice"/>).</summary>
public sealed class MailTemplateModule : BizModule
{
    public const string Notice = "mailtest.notice";

    public override string Id => "mailtest";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 90;

    public override void Describe(ModuleBuilder module) => module
        .MailTemplate(Notice, "mail.Template.Test", [("Number", "RE-2026-0042"), ("Customer", "Muster GmbH")], "mail.Template.Test.Subject", "mail.Template.Test.Body");
}
