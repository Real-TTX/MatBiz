namespace MatBiz.Kernel.Hosting;

/// <summary>
/// How the host lays out MatBiz in its database. The standalone MatBiz takes the default; a host that shares its database with others
/// (MatCloud) gives every schema a prefix. Registered once as a singleton; the kernel registers the default.
/// </summary>
public sealed class BizDataOptions
{
    /// <summary>
    /// The prefix of every schema: none by default; <c>matbiz_</c> gives <c>matbiz_kernel</c>, <c>matbiz_sample</c>. It holds for the tables,
    /// the history of the migrations and the change log. Modules always name their schema without it.
    /// </summary>
    public string SchemaPrefix { get; init; } = string.Empty;
}
