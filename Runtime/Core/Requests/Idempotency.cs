using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GotoCore.Requests
{
    public enum IdempotencyState
    {
        /// <summary>The id is new; the handler runs now.</summary>
        Started,

        /// <summary>The id already ran; return the stored response.</summary>
        Completed,

        /// <summary>The id is running, or its run was cut off and not yet released by the store.</summary>
        InProgress
    }

    public readonly struct IdempotencyBegin
    {
        public IdempotencyBegin(IdempotencyState state, string storedResponse)
        {
            State = state;
            StoredResponse = storedResponse;
        }

        public IdempotencyState State { get; }

        /// <summary>The serialized response of the earlier run. Set when <see cref="State"/> is Completed.</summary>
        public string StoredResponse { get; }
    }

    /// <summary>
    /// Makes a call run at most once per request id, so a retry after a lost reply does not repeat it.
    /// <para>
    /// Implementations must make <see cref="TryBeginAsync"/> atomic, and must release an entry that stays
    /// <c>InProgress</c> for too long (a lease), because a run cut off by a crash never calls <see cref="CompleteAsync"/>.
    /// Storing the results durably is the application's job; the router only hands the store a serialized response.
    /// </para>
    /// </summary>
    public interface IIdempotencyStore
    {
        Task<IdempotencyBegin> TryBeginAsync(string requestId, string route, CancellationToken cancellationToken);

        /// <summary>Records the response. Called for successes and for rejections, so a retry gets the same answer.</summary>
        Task CompleteAsync(string requestId, string route, string storedResponse, CancellationToken cancellationToken);
    }

    /// <summary>Process-local store for tests and single-server setups. Entries are never removed.</summary>
    public sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly object _lock = new object();
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();

        public Task<IdempotencyBegin> TryBeginAsync(string requestId, string route, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                var key = Key(requestId, route);
                if (!_entries.TryGetValue(key, out var entry))
                {
                    _entries.Add(key, new Entry());
                    return Task.FromResult(new IdempotencyBegin(IdempotencyState.Started, null));
                }

                return Task.FromResult(entry.Done
                    ? new IdempotencyBegin(IdempotencyState.Completed, entry.Stored)
                    : new IdempotencyBegin(IdempotencyState.InProgress, null));
            }
        }

        public Task CompleteAsync(string requestId, string route, string storedResponse, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                _entries[Key(requestId, route)] = new Entry { Done = true, Stored = storedResponse };
            }
            return Task.CompletedTask;
        }

        private static string Key(string requestId, string route) => route + "\n" + requestId;

        private sealed class Entry
        {
            public bool Done;
            public string Stored;
        }
    }
}
