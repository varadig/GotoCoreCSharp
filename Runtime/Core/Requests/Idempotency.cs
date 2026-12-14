using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GotoCore.Requests
{
    public enum IdempotencyState
    {
        /// <summary>The key is new, or its earlier run was released or its lease expired. The handler runs now.</summary>
        Started,

        /// <summary>The key already completed; return the stored response.</summary>
        Completed,

        /// <summary>The key is running and its lease has not expired.</summary>
        InProgress,

        /// <summary>The same caller reused the request id for a different payload.</summary>
        Reused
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

    /// <summary>Fingerprint of a serialized payload, used to detect a reused request id with different content.</summary>
    public static class RequestHash
    {
        public static string Of(string payload)
        {
            using (var sha = SHA256.Create())
            {
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(payload ?? string.Empty)));
            }
        }
    }

    /// <summary>
    /// Makes a call run at most once per caller and request id, so a retry after a lost reply does not repeat it.
    /// <para>
    /// The key is (caller, route, request id). Implementations must make <see cref="TryBeginAsync"/> atomic.
    /// A run that is cancelled or fails unexpectedly is released with <see cref="ReleaseAsync"/>, so a retry can run.
    /// A run cut off by a crash never releases its key: stores must expire such keys after a lease, and the lease
    /// must be longer than the longest handler run.
    /// </para>
    /// <para>
    /// A released run may have partly executed. Idempotent handlers must therefore be safe to run again, or pass the
    /// request id downstream so that the systems they call can deduplicate.
    /// </para>
    /// </summary>
    public interface IIdempotencyStore
    {
        Task<IdempotencyBegin> TryBeginAsync(string requestId, string callerId, string route, string requestHash, CancellationToken cancellationToken);

        /// <summary>Records the response. Called for successes and for deliberate rejections, so a retry gets the same answer.</summary>
        Task CompleteAsync(string requestId, string callerId, string route, string storedResponse, CancellationToken cancellationToken);

        /// <summary>Frees the key after a cancelled or unexpectedly failed run, so a retry runs the handler again.</summary>
        Task ReleaseAsync(string requestId, string callerId, string route, CancellationToken cancellationToken);
    }

    /// <summary>Process-local store for tests and single-server setups. Completed entries are never removed.</summary>
    public sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private static readonly TimeSpan DefaultLease = TimeSpan.FromMinutes(5);

        private readonly object _lock = new object();
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private readonly TimeSpan _lease;
        private readonly Func<DateTime> _clock;

        /// <param name="lease">How long a running key stays reserved if its run never reports back. Must exceed the longest handler run.</param>
        /// <param name="clock">Time source for leases; defaults to UTC now. Replaceable in tests.</param>
        public InMemoryIdempotencyStore(TimeSpan? lease = null, Func<DateTime> clock = null)
        {
            _lease = lease ?? DefaultLease;
            if (_lease <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(lease), "The lease must be positive.");
            _clock = clock ?? (() => DateTime.UtcNow);
        }

        public Task<IdempotencyBegin> TryBeginAsync(string requestId, string callerId, string route, string requestHash, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                var key = Key(requestId, callerId, route);
                var now = _clock();
                if (!_entries.TryGetValue(key, out var entry))
                {
                    _entries.Add(key, new Entry { Hash = requestHash, Running = true, Since = now });
                    return Task.FromResult(new IdempotencyBegin(IdempotencyState.Started, null));
                }

                if (entry.Hash != requestHash)
                    return Task.FromResult(new IdempotencyBegin(IdempotencyState.Reused, null));

                if (!entry.Running)
                    return Task.FromResult(new IdempotencyBegin(IdempotencyState.Completed, entry.Stored));

                if (now - entry.Since < _lease)
                    return Task.FromResult(new IdempotencyBegin(IdempotencyState.InProgress, null));

                // The earlier run never reported back within the lease: take the key over.
                entry.Since = now;
                return Task.FromResult(new IdempotencyBegin(IdempotencyState.Started, null));
            }
        }

        public Task CompleteAsync(string requestId, string callerId, string route, string storedResponse, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                // Keep the entry's payload hash from TryBeginAsync, so a replay with a different payload is still refused.
                var key = Key(requestId, callerId, route);
                if (!_entries.TryGetValue(key, out var entry))
                {
                    entry = new Entry();
                    _entries.Add(key, entry);
                }
                entry.Running = false;
                entry.Stored = storedResponse;
            }
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(string requestId, string callerId, string route, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                var key = Key(requestId, callerId, route);
                if (_entries.TryGetValue(key, out var entry) && entry.Running)
                    _entries.Remove(key);
            }
            return Task.CompletedTask;
        }

        private static string Key(string requestId, string callerId, string route) => route + "\n" + (callerId ?? string.Empty) + "\n" + requestId;

        private sealed class Entry
        {
            public string Hash;
            public bool Running;
            public DateTime Since;
            public string Stored;
        }
    }
}
