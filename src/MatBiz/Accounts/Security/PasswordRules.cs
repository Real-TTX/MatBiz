namespace MatBiz.Host.Accounts.Security;

/// <summary>What a password must be: at least <see cref="MinLength"/> characters and not the e-mail address of its account.</summary>
internal static class PasswordRules
{
    /// <summary>The fewest characters a password has.</summary>
    public const int MinLength = 10;

    /// <summary>The key of the text that says what is wrong with <paramref name="password"/>, or null when it is fine.</summary>
    /// <param name="password">The password.</param>
    /// <param name="email">The address of the account; null when there is none yet.</param>
    public static string? Check(string? password, string? email)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
        {
            return "account.Error.PasswordShort";
        }

        if (!string.IsNullOrWhiteSpace(email) && string.Equals(password.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return "account.Error.PasswordIsEmail";
        }

        return null;
    }
}

/// <summary>E-mail addresses as accounts keep them.</summary>
internal static class EmailAddress
{
    /// <summary>The most characters of an address.</summary>
    public const int MaxLength = 254;

    /// <summary>The address trimmed and in lower case (empty for none).</summary>
    public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Whether <paramref name="email"/> (normalized) looks like an address: one @ with something before and a dot after it, no space.</summary>
    public static bool IsValid(string email)
    {
        if (string.IsNullOrEmpty(email) || email.Length > MaxLength || email.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var at = email.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at == email.LastIndexOf('@') && email.IndexOf('.', at) > at + 1 && !email.EndsWith('.');
    }
}
