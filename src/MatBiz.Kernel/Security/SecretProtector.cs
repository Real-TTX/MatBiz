using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace MatBiz.Kernel.Security;

/// <summary>
/// Keeps secrets (passwords of settings, keys of webhooks …) encrypted in the database: data protection with the purpose
/// <see cref="SecretProtector.Purpose"/> and the key ring the host keeps in <c>{data}/keys</c> (F-02). A value that cannot be read any more
/// (the key ring was lost) counts as empty.
/// </summary>
public interface ISecretProtector
{
    /// <summary>The encrypted form of <paramref name="plain"/>; empty for an empty value.</summary>
    string Protect(string plain);

    /// <summary>The plain value of <paramref name="protectedValue"/>; null for an empty one and for one that cannot be read any more.</summary>
    string? Unprotect(string? protectedValue);
}

/// <summary>
/// <see cref="ISecretProtector"/> with data protection (port of <c>SecretProtector</c> of generation 2). The host registers the provider and
/// its key ring; the kernel only takes the abstraction.
/// </summary>
/// <param name="provider">The data protection of the host.</param>
public sealed class SecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    /// <summary>The purpose of the protector: a value protected for another purpose cannot be read here.</summary>
    public const string Purpose = "MatBiz.Secrets.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(string plain) => string.IsNullOrEmpty(plain) ? string.Empty : _protector.Protect(plain);

    public string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue))
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(protectedValue);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
