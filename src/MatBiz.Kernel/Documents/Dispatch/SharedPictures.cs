namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>The pictures of an issued document for the readers of its links.</summary>
/// <param name="Pictures">Its first pages (PNG).</param>
/// <param name="Pages">How many pages it has.</param>
internal sealed record SharedPaper(IReadOnlyList<byte[]> Pictures, int Pages);

/// <summary>Stub of the red run: what the code did until now.</summary>
internal sealed class SharedPictures(long maxBytes = SharedPictures.MaxBytes) : IDisposable
{
    public const int AtOnce = 2;

    public const long MaxBytes = 64L * 1024 * 1024;

    public Task<SharedPaper> GetAsync(string hash, int dpi, Func<CancellationToken, Task<SharedPaper>> draw, CancellationToken ct) => maxBytes < 0 ? throw new InvalidOperationException() : draw(ct);

    public void Dispose()
    {
    }
}
