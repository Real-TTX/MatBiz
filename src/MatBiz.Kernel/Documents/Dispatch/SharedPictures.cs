using MatBiz.Rendering;
using Microsoft.Extensions.Caching.Memory;

namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>
/// The pictures of issued documents for the readers of their links (V-11). An issued document never changes, so its first pages are drawn once and kept for a while;
/// strangers never make MatBiz draw more than <see cref="AtOnce"/> documents at the same time. Whether a link shows anything is no question for this class: its caller
/// asks before every picture.
/// </summary>
/// <param name="maxBytes">How many bytes of pictures are kept; the ones nobody asks for go first.</param>
internal sealed class SharedPictures(long maxBytes = SharedPictures.MaxBytes) : IDisposable
{
    /// <summary>How many documents are drawn at the same time in the whole app.</summary>
    public const int AtOnce = 2;

    /// <summary>What is kept at most.</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    private static readonly TimeSpan Kept = TimeSpan.FromHours(1);

    private readonly MemoryCache _papers = new(new MemoryCacheOptions { SizeLimit = maxBytes, CompactionPercentage = 0.25 });
    private readonly SemaphoreSlim _draws = new(AtOnce);

    // one reader at a time asks for a paper that is not there yet; two papers that share a place only wait a little longer
    private readonly SemaphoreSlim[] _places = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1))];

    /// <summary>The pictures of the print model with <paramref name="hash"/>, drawn with <paramref name="draw"/> when they are not there.</summary>
    /// <param name="hash">The hash of the stored print model.</param>
    /// <param name="dpi">The size of the pictures.</param>
    /// <param name="draw">Draws them.</param>
    /// <param name="ct">The request: whoever leaves neither waits nor draws any longer, and the next one draws.</param>
    public async Task<PageImages> GetAsync(string hash, int dpi, Func<CancellationToken, Task<PageImages>> draw, CancellationToken ct)
    {
        var key = (hash, dpi);
        if (_papers.TryGetValue(key, out PageImages? known))
        {
            return known!;
        }

        var place = _places[(uint)key.GetHashCode() % (uint)_places.Length];
        await place.WaitAsync(ct);
        try
        {
            if (_papers.TryGetValue(key, out known))
            {
                return known!;
            }

            await _draws.WaitAsync(ct);
            try
            {
                var paper = await draw(ct);
                return _papers.Set(key, paper, new MemoryCacheEntryOptions { Size = paper.Png.Sum(p => p.LongLength), SlidingExpiration = Kept });
            }
            finally
            {
                _draws.Release();
            }
        }
        finally
        {
            place.Release();
        }
    }

    public void Dispose()
    {
        _papers.Dispose();
        _draws.Dispose();
        foreach (var place in _places)
        {
            place.Dispose();
        }
    }
}
