namespace MatBiz.Kernel.Hosting;

/// <summary>
/// The actor a host was told to act as (<see cref="IBizHost.RunAs"/>): it follows the asynchronous flow of the caller and goes back to the
/// one before when the scope is disposed. A host keeps one and asks <see cref="Current"/> before it looks at its request.
/// </summary>
public sealed class ActorScope
{
    private readonly AsyncLocal<BizActor?> _current = new();
    private readonly IActorScopeListener[] _listeners;

    /// <summary>A scope without listeners.</summary>
    public ActorScope()
        : this([])
    {
    }

    /// <summary>A scope that tells <paramref name="listeners"/> whenever an actor is pushed (K-06: the terms of the actor's company).</summary>
    public ActorScope(IEnumerable<IActorScopeListener> listeners)
    {
        ArgumentNullException.ThrowIfNull(listeners);
        _listeners = [.. listeners];
    }

    /// <summary>The actor of the innermost open scope; null outside any.</summary>
    public BizActor? Current => _current.Value;

    /// <summary>Acts as <paramref name="actor"/> until the result is disposed.</summary>
    public IDisposable Push(BizActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var before = _current.Value;
        _current.Value = actor;
        var entered = _listeners.Select(l => l.Enter(actor)).OfType<IDisposable>().ToArray();
        return new Restore(this, before, entered);
    }

    private sealed class Restore(ActorScope owner, BizActor? before, IDisposable[] entered) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done)
            {
                return;
            }

            _done = true;
            for (var i = entered.Length - 1; i >= 0; i--)
            {
                entered[i].Dispose();
            }

            owner._current.Value = before;
        }
    }
}

/// <summary>
/// Told by <see cref="ActorScope"/> when an actor is pushed: it may set up something of its own for the flow of that actor (K-06 lays the
/// terms of the actor's company over the text catalogue). Register it as a singleton.
/// </summary>
public interface IActorScopeListener
{
    /// <summary>The flow acts as <paramref name="actor"/> now; the result is disposed when the scope ends (null for nothing to undo).</summary>
    IDisposable? Enter(BizActor actor);
}
