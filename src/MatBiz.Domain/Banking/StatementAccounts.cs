using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Banking;

/// <summary>What an account id of a file says about the account the file is read for.</summary>
internal enum AccountMatch
{
    /// <summary>The two cannot be compared (a customer number, no IBAN at the account).</summary>
    Unknown,

    /// <summary>It is the account.</summary>
    Same,

    /// <summary>It is clearly another one.</summary>
    Other,
}

/// <summary>
/// The accounts of a statement file as the bank writes them: an IBAN, bank code and account number, or only a number. Decides which statements belong to the
/// account the file is read for; what cannot be decided is told, never mixed.
/// </summary>
internal static class StatementAccounts
{
    private const int Longest = 60;

    /// <summary>The id as it is compared: without spaces and dashes, without a currency behind it; null when there is none.</summary>
    public static string? Id(string? text)
    {
        var id = Iban.Normalize(StatementFile.Clean(text, Longest));
        if (id.Length > 4 && id[^3..].All(char.IsAsciiLetterUpper) && char.IsAsciiDigit(id[^4]) && (Iban.IsValid(id[..^3]) || !Iban.IsValid(id)))
        {
            // one IBAN in 97 stays valid with "EUR" behind it: what is valid without the currency is the account
            id = id[..^3];
        }

        return id.Length == 0 ? null : id;
    }

    /// <summary>Whether <paramref name="id"/> has the form of an IBAN.</summary>
    public static bool IsIban(string id) => id.Length is >= Iban.MinLength and <= Iban.MaxLength
        && id[..2].All(char.IsAsciiLetterUpper) && char.IsAsciiDigit(id[2]) && char.IsAsciiDigit(id[3]) && id[4..].All(char.IsAsciiLetterOrDigit);

    /// <summary>
    /// Whether <paramref name="id"/> is the account with the IBAN <paramref name="wanted"/>. A German IBAN holds bank code and account number, so "37040044/532013000"
    /// is compared with them. A bare number that is not equal says nothing: some banks write a customer number there.
    /// </summary>
    public static AccountMatch Compare(string wanted, string id)
    {
        if (wanted.Length == 0)
        {
            return AccountMatch.Unknown;
        }

        if (id == wanted)
        {
            return AccountMatch.Same;
        }

        if (IsIban(id))
        {
            return AccountMatch.Other;
        }

        if (wanted.Length != 22 || !wanted.StartsWith("DE", StringComparison.Ordinal))
        {
            return wanted.Length > 4 && string.Concat(id.Where(char.IsAsciiLetterOrDigit)) == wanted[4..] ? AccountMatch.Same : AccountMatch.Unknown;
        }

        var slash = id.LastIndexOf('/');
        var (bank, number) = slash < 0 ? (string.Empty, id) : (id[..slash], id[(slash + 1)..]);
        if (bank.Length == 0 && number.Length == 18)
        {
            (bank, number) = (number[..8], number[8..]);
        }

        if (number.Length is 0 or > 10 || !number.All(char.IsAsciiDigit))
        {
            return AccountMatch.Unknown;
        }

        if (bank.Length == 8 && bank.All(char.IsAsciiDigit) && bank != wanted[4..12])
        {
            return AccountMatch.Other;
        }

        var own = wanted[12..];
        return number.PadLeft(10, '0') == own ? AccountMatch.Same

            // some banks leave out the "00" of the main account
            : bank.Length == 0 || (number + "00").PadLeft(10, '0') == own ? AccountMatch.Unknown
            : AccountMatch.Other;
    }

    /// <summary>
    /// Which parts of a file belong to the account <paramref name="account"/>, by the id each part carries. With the account among them only its parts are kept; a part
    /// without an id is kept only in a file of one account.
    /// </summary>
    public static (bool[] Keep, StatementInfo Info) Choose(IReadOnlyList<string?> ids, string? account)
    {
        var wanted = Iban.Normalize(account);
        var known = ids.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var matches = known.ToDictionary(id => id, id => Compare(wanted, id), StringComparer.Ordinal);
        var same = matches.ContainsValue(AccountMatch.Same);
        var info = new StatementInfo(same ? wanted : known.Find(IsIban), null, null)
        {
            Accounts = known,
            HasSeveral = !same && known.Count > 1,
            IsOther = !same && known.Count == 1 && matches[known[0]] == AccountMatch.Other,
        };
        return ([.. ids.Select(id => !same || (id is null ? known.Count == 1 : matches[id] == AccountMatch.Same))], info);
    }
}
