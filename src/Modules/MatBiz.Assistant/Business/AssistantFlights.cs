using System.Collections.Concurrent;

namespace MatBiz.Assistant.Business;

/// <summary>The questions that wait for an answer now, per person (a singleton): they count for the daily limit before their proposal is stored.</summary>
internal sealed class AssistantFlights
{
    private readonly ConcurrentDictionary<(long Company, long Person), int> _flights = new();

    /// <summary>One more; it ends when the result is disposed.</summary>
    /// <param name="company">The company.</param>
    /// <param name="person">The person.</param>
    /// <param name="others">How many of the same person wait besides it.</param>
    public IDisposable Begin(long company, long person, out int others)
    {
        others = _flights.AddOrUpdate((company, person), 1, (_, n) => n + 1) - 1;
        return new Flight(this, (company, person));
    }

    private void End((long, long) key)
    {
        if (_flights.AddOrUpdate(key, 0, (_, n) => n - 1) <= 0)
        {
            _flights.TryRemove(new KeyValuePair<(long, long), int>(key, 0));
        }
    }

    private sealed class Flight(AssistantFlights flights, (long, long) key) : IDisposable
    {
        private bool _ended;

        public void Dispose()
        {
            if (!_ended)
            {
                _ended = true;
                flights.End(key);
            }
        }
    }
}
