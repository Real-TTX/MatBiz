namespace MatBiz.Kernel.Hosting;

/// <summary>
/// The actor a host was told to act as (<see cref="IBizHost.RunAs"/>): it follows the asynchronous flow of the caller and goes back to the
/// one before when the scope is disposed. A host keeps one and asks <see cref="Current"/> before it looks at its request.
/// </summary>
public sealed class ActorScope
{
    private readonly AsyncLocal<BizActor?> _current = new();

    /// <summary>The actor of the innermost open scope; null outside any.</summary>
    public BizActor? Current => _current.Value;

    /// <summary>Acts as <paramref name="actor"/> until the result is disposed.</summary>
    public IDisposable Push(BizActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var before = _current.Value;
        _current.Value = actor;
        return new Restore(this, before);
    }

    private sealed class Restore(ActorScope owner, BizActor? before) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done)
            {
                return;
            }

            _done = true;
            owner._current.Value = before;
        }
    }
}
