namespace MatBiz.Contracts;

/// <summary>
/// A rule of MatBiz said no. The business layer throws it; a page shows <see cref="TextKey"/> (with <see cref="Args"/>) next to
/// <see cref="Field"/>, the API answers with <see cref="Code"/>. It never carries a finished sentence: the text comes from the catalogue in the
/// language of the one who reads it. <see cref="BizConflictException"/> is the one kind of it that carries more (the current revision).
/// </summary>
public class BizException : Exception
{
    /// <summary>A rule says no.</summary>
    /// <param name="code">The machine-readable reason, lower case with underscores (<c>no_company</c>), stable for clients.</param>
    /// <param name="textKey">The key of the text in the catalogue (<c>kernel.Error.NoCompany</c>).</param>
    /// <param name="args">The values of the placeholders <c>{0}</c>, <c>{1}</c> of the text.</param>
    public BizException(string code, string textKey, params object[] args)
        : base(code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(textKey);
        Code = code;
        TextKey = textKey;
        Args = args;
    }

    /// <summary>The machine-readable reason (<c>no_company</c>).</summary>
    public string Code { get; }

    /// <summary>The key of the text in the catalogue.</summary>
    public string TextKey { get; }

    /// <summary>The values of the placeholders of the text.</summary>
    public IReadOnlyList<object> Args { get; }

    /// <summary>The field of the input the reason belongs to (the name of the DTO's property); null for the whole input.</summary>
    public string? Field { get; init; }
}
