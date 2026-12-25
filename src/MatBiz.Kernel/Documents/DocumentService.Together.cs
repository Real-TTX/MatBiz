using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatBiz.Kernel.Documents;

/// <summary>One transaction for documents and what a module writes beside them (<see cref="IDocuments.TogetherAsync"/>, E-04).</summary>
internal sealed partial class DocumentService
{
    /// <summary>The transaction of <see cref="TogetherAsync"/> while it runs; null else.</summary>
    private Shared? _shared;

    public async Task<T> TogetherAsync<T>(Func<DocumentWorkContext, CancellationToken, Task<T>> work, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        RequireCompany();
        if (_shared is not null)
        {
            throw new InvalidOperationException("Documents are made together already.");
        }

        T result;
        List<Func<Task>> after;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            _shared = new Shared(transaction);
            result = await work(new DocumentWorkContext(db.Database.GetDbConnection(), transaction.GetDbTransaction()), ct);
            if (_shared.Refused)
            {
                // a step inside was refused and somebody went on: half of it must not stay
                throw new InvalidOperationException("A document was refused inside the work, nothing is saved.");
            }

            after = _shared.After;
            await transaction.CommitAsync(ct);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
        finally
        {
            _shared = null;
        }

        foreach (var step in after)
        {
            await step();
        }

        return result;
    }

    /// <summary>A transaction of its own, or the one of <see cref="TogetherAsync"/> (which commits it at its end).</summary>
    private async Task<Step> BeginAsync(CancellationToken ct) =>
        _shared is { } shared ? new Step(shared.Transaction, shared) : new Step(await db.Database.BeginTransactionAsync(ct), null);

    /// <summary>The transaction that several steps share.</summary>
    private sealed class Shared(IDbContextTransaction transaction)
    {
        public IDbContextTransaction Transaction => transaction;

        /// <summary>Whether a step ended without its commit.</summary>
        public bool Refused { get; set; }

        /// <summary>What follows the commit.</summary>
        public List<Func<Task>> After { get; } = [];
    }

    /// <summary>One step in a transaction: its commit is the real one only when the transaction is its own.</summary>
    private sealed class Step(IDbContextTransaction transaction, Shared? shared) : IAsyncDisposable
    {
        private bool _done;

        public DbTransaction GetDbTransaction() => transaction.GetDbTransaction();

        public async Task CommitAsync(CancellationToken ct)
        {
            if (shared is null)
            {
                await transaction.CommitAsync(ct);
            }

            _done = true;
        }

        /// <summary>Runs <paramref name="step"/> once what was saved is there for everybody: now, or after the commit of all steps.</summary>
        public Task AfterAsync(Func<Task> step)
        {
            if (shared is null)
            {
                return step();
            }

            shared.After.Add(step);
            return Task.CompletedTask;
        }

        public async ValueTask DisposeAsync()
        {
            if (shared is null)
            {
                await transaction.DisposeAsync();
            }
            else if (!_done)
            {
                shared.Refused = true;
            }
        }
    }
}
