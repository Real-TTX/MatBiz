using System.Text.RegularExpressions;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;
using MatBiz.Tests.Mail;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace MatBiz.Tests.Accounts;

/// <summary>
/// The app of the links in mails (K-24): the test way of K-20 in memory (<see cref="TestMailTransport"/>; never a real mail) and the public
/// address <see cref="PublicUrl"/> in the setting <c>publicUrl</c>, so "Forgot your password?" and invitations are offered.
/// </summary>
public sealed partial class AccountMailFactory : BizFactory, IAsyncLifetime
{
    /// <summary>The public address of the app in the tests.</summary>
    public const string PublicUrl = "https://biz.example.test";

    public AccountMailFactory()
        : this(new TestMailTransport())
    {
    }

    private AccountMailFactory(TestMailTransport transport)
        : base(services =>
        {
            services.AddSingleton(transport);
            services.AddScoped<IMailTransport>(sp => sp.GetRequiredService<TestMailTransport>());
        })
    {
        Transport = transport;
    }

    /// <summary>The test way: what it got and whether it is set up.</summary>
    public TestMailTransport Transport { get; }

    async Task IAsyncLifetime.InitializeAsync()
    {
        if (TestDb.Available)
        {
            await EnsureAdministratorAsync();
            await SetPublicUrlAsync(PublicUrl);
        }
    }

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    /// <summary>Sets the setting <c>publicUrl</c> of the installation (null: none).</summary>
    public Task SetPublicUrlAsync(string? url) => AsAsync(TestActors.System(null), async sp =>
    {
        var result = await sp.GetRequiredService<SettingsService>().SaveAsync(
            "kernel", SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { [KernelSettings.PublicUrl] = url ?? string.Empty }));
        Assert.True(result.Saved, string.Join(", ", result.Errors.Select(e => $"{e.Key}: {e.Value.TextKey}")));
    });

    /// <summary>Sends every due mail through the test way.</summary>
    public async Task SendAllDueAsync()
    {
        var sender = Services.GetRequiredService<MailSender>();
        while (await sender.SendDueAsync() == MailSender.BatchSize)
        {
        }
    }

    /// <summary>The mails that went to <paramref name="email"/> so far (after sending what is due).</summary>
    public async Task<IReadOnlyList<MimeMessage>> MailsToAsync(string email)
    {
        await SendAllDueAsync();
        return [.. Transport.Sent.Where(m => m.To.Mailboxes.Any(b => string.Equals(b.Address, email, StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>The key of the link in the last mail to <paramref name="email"/>; the link points to <see cref="PublicUrl"/>.</summary>
    public async Task<string> KeyOfLastMailAsync(string email)
    {
        var mails = await MailsToAsync(email);
        Assert.NotEmpty(mails);
        var text = mails[^1].TextBody ?? string.Empty;
        var match = LinkPattern().Match(text);
        Assert.True(match.Success, text);
        return match.Groups[1].Value;
    }

    [GeneratedRegex(@"https://biz\.example\.test/Account/Reset\?token=([A-Za-z0-9_-]+)")]
    private static partial Regex LinkPattern();
}

/// <summary>The test classes that share one <see cref="AccountMailFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class AccountMailCollection : ICollectionFixture<AccountMailFactory>
{
    public const string Name = "account-mail";
}
