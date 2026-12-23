using System.Globalization;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Settings;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// The settings of the mail service, settings of the kernel (K-09, <c>IKernelSettings</c>) shown on their own page <c>/Settings/Mail</c>, not
/// on "General": the server for the installation (only administrators), the sender per company. The password is a secret: kept encrypted,
/// never given back.
/// </summary>
public static class MailSettings
{
    /// <summary>The prefix of every key: the page "General" leaves these out.</summary>
    public const string Prefix = "mail.";

    /// <summary>Which way mails should go (<see cref="MailRoute"/>).</summary>
    public const string Route = "mail.route";

    /// <summary>The SMTP server.</summary>
    public const string Host = "mail.host";

    /// <summary>Its port.</summary>
    public const string Port = "mail.port";

    /// <summary>How the connection is secured (<see cref="MailSecurity"/>).</summary>
    public const string Security = "mail.security";

    /// <summary>The user to sign in with.</summary>
    public const string UserName = "mail.userName";

    /// <summary>Its password (a secret).</summary>
    public const string Password = "mail.password";

    /// <summary>The sender address.</summary>
    public const string FromAddress = "mail.fromAddress";

    /// <summary>Whether mails may go through MatCloud (C-05); the page of the connection switches it.</summary>
    public const string UseCloud = "mail.useCloud";

    /// <summary>Until when MatCloud takes no mail (C-05); MatBiz remembers it by itself (<see cref="CloudMailPause"/>).</summary>
    public const string CloudPausedUntil = "mail.cloudPausedUntil";

    /// <summary>Why it takes none: a code of <c>CloudErrors</c>.</summary>
    public const string CloudPausedWhy = "mail.cloudPausedWhy";

    /// <summary>The sender name of a company (default: its name).</summary>
    public const string FromName = "mail.fromName";

    /// <summary>Where answers go (default: the e-mail of the company).</summary>
    public const string ReplyTo = "mail.replyTo";

    /// <summary>Blind copies of every mail of a company.</summary>
    public const string Bcc = "mail.bcc";

    /// <summary>The signature below every text of a company.</summary>
    public const string Signature = "mail.signature";

    /// <summary>The port when none is set.</summary>
    public const int DefaultPort = 587;

    /// <summary>The settings of the installation (the server).</summary>
    public static IReadOnlyList<SettingDefinition> Server { get; } =
    [
        new(Route, "mail.Field.Route", SettingType.Select)
        {
            Default = nameof(MailRoute.Auto),
            Options = [.. Enum.GetNames<MailRoute>().Select(n => new SettingOption(n, "mail.Route." + n))],
            Group = "mail.Group.Server",
            Scope = SettingScope.Global,
        },
        new(Host, "mail.Field.Host", SettingType.Text) { Max = 253, Group = "mail.Group.Server", Scope = SettingScope.Global },
        new(Port, "mail.Field.Port", SettingType.Number)
        {
            Default = DefaultPort.ToString(CultureInfo.InvariantCulture),
            Min = 1,
            Max = 65535,
            Group = "mail.Group.Server",
            Scope = SettingScope.Global,
        },
        new(Security, "mail.Field.Security", SettingType.Select)
        {
            Default = nameof(MailSecurity.Auto),
            Options = [.. Enum.GetNames<MailSecurity>().Select(n => new SettingOption(n, "mail.Security." + n))],
            Group = "mail.Group.Server",
            Scope = SettingScope.Global,
        },
        new(UserName, "mail.Field.UserName", SettingType.Text) { Max = 200, Group = "mail.Group.Server", Scope = SettingScope.Global },
        new(Password, "mail.Field.Password", SettingType.Secret) { Max = 500, Group = "mail.Group.Server", Scope = SettingScope.Global },
        new(FromAddress, "mail.Field.FromAddress", SettingType.Email) { Max = 254, Group = "mail.Group.Server", Scope = SettingScope.Global },
    ];

    /// <summary>The settings about MatCloud, for the installation (C-05): the switch, and what MatBiz remembers by itself.</summary>
    public static IReadOnlyList<SettingDefinition> Cloud { get; } =
    [
        new(UseCloud, "mail.Field.UseCloud", SettingType.Bool) { Default = "true", Group = "mail.Group.Server", Scope = SettingScope.Global },
        new(CloudPausedUntil, "mail.Field.CloudPause", SettingType.Text) { Scope = SettingScope.Global, IsState = true },
        new(CloudPausedWhy, "mail.Field.CloudPause", SettingType.Text) { Scope = SettingScope.Global, IsState = true },
    ];

    /// <summary>The settings of a company (the sender).</summary>
    public static IReadOnlyList<SettingDefinition> Company { get; } =
    [
        new(FromName, "mail.Field.FromName", SettingType.Text) { Max = 100, Group = "mail.Group.Sender", Scope = SettingScope.Company },
        new(ReplyTo, "mail.Field.ReplyTo", SettingType.Email) { Max = 254, Group = "mail.Group.Sender", Scope = SettingScope.Company },
        new(Bcc, "mail.Field.Bcc", SettingType.Text) { Max = 1000, Group = "mail.Group.Sender", Scope = SettingScope.Company },
        new(Signature, "mail.Field.Signature", SettingType.Textarea) { Max = 2000, Group = "mail.Group.Sender", Scope = SettingScope.Company },
    ];

    /// <summary>Every setting of the mail service.</summary>
    public static IReadOnlyList<SettingDefinition> All { get; } = [.. Server, .. Cloud, .. Company];

    /// <summary>The route of a stored value; <see cref="MailRoute.Auto"/> for an unknown one.</summary>
    public static MailRoute RouteOf(string? value) => Enum.TryParse<MailRoute>(value, ignoreCase: true, out var route) && Enum.IsDefined(route) ? route : MailRoute.Auto;

    /// <summary>The security of a stored value; <see cref="MailSecurity.Auto"/> for an unknown one.</summary>
    public static MailSecurity SecurityOf(string? value) => Enum.TryParse<MailSecurity>(value, ignoreCase: true, out var security) && Enum.IsDefined(security) ? security : MailSecurity.Auto;
}
