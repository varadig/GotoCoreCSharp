using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GotoCore.Logging;
using GotoCore.Requests;
using NUnit.Framework;

namespace GotoCore.Tests
{
    public class IdempotencyFixTests
    {
        private readonly struct Add
        {
            public Add(int a, int b) { A = a; B = b; }
            public int A { get; }
            public int B { get; }
        }

        private readonly struct Sum
        {
            public Sum(int value) => Value = value;
            public int Value { get; }
        }

        private static readonly RemoteRoute<Add, Sum> GrantRoute = new RemoteRoute<Add, Sum>("test.grant", idempotent: true);

        private sealed class KeyStoreSerializer : IMessageSerializer
        {
            private readonly object _lock = new object();
            private readonly Dictionary<string, object> _values = new Dictionary<string, object>();

            public string Serialize<T>(T value)
            {
                lock (_lock)
                {
                    var key = Guid.NewGuid().ToString();
                    _values[key] = value;
                    return key;
                }
            }

            public T Deserialize<T>(string payload)
            {
                lock (_lock) return (T)_values[payload];
            }
        }

        private static RequestRouter NewRouter(KeyStoreSerializer serializer, ContextualRequestHandler<Add, Sum> handler)
        {
            var router = new RequestRouter(new Log(new ILogSink[0]), serializer, new InMemoryIdempotencyStore());
            router.Respond(GrantRoute, handler);
            router.Freeze();
            return router;
        }

        private static RequestEnvelope Envelope(KeyStoreSerializer serializer, string requestId, Add request)
        {
            return new RequestEnvelope
            {
                ProtocolVersion = RequestProtocol.Version,
                RouteName = GrantRoute.Name,
                RequestId = requestId,
                Payload = serializer.Serialize(request),
            };
        }

        [Test]
        public async Task SameRequestIdFromDifferentCallers_DoesNotShareResponses()
        {
            var serializer = new KeyStoreSerializer();
            var runs = 0;
            var router = NewRouter(serializer, (ctx, r, ct) => Task.FromResult(new Sum(++runs)));
            var alice = new ServerCallInfo("alice", null);
            var bob = new ServerCallInfo("bob", null);

            var aliceReply = await router.HandleAsync(Envelope(serializer, "same-id", new Add(1, 1)), alice);
            var bobReply = await router.HandleAsync(Envelope(serializer, "same-id", new Add(1, 1)), bob);

            Assert.IsNull(bobReply.Error);
            Assert.AreEqual(2, runs, "bob's call must run, not replay alice's response");
            Assert.AreNotEqual(serializer.Deserialize<Sum>(aliceReply.Payload).Value, serializer.Deserialize<Sum>(bobReply.Payload).Value);
        }

        [Test]
        public async Task ReusedRequestIdWithDifferentPayload_IsRejected()
        {
            var serializer = new KeyStoreSerializer();
            var runs = 0;
            var router = NewRouter(serializer, (ctx, r, ct) => Task.FromResult(new Sum(++runs)));
            var alice = new ServerCallInfo("alice", null);
            await router.HandleAsync(Envelope(serializer, "reused", new Add(1, 1)), alice);

            var reply = await router.HandleAsync(Envelope(serializer, "reused", new Add(9, 9)), alice);

            Assert.IsNotNull(reply.Error);
            Assert.AreEqual("request_id_reused", reply.Error.Code);
            Assert.AreEqual(1, runs);
        }

        [Test]
        public async Task UnexpectedException_ReleasesRequestId_SoRetryRunsHandler()
        {
            var serializer = new KeyStoreSerializer();
            var runs = 0;
            var router = NewRouter(serializer, (ctx, r, ct) =>
            {
                if (++runs == 1) throw new TimeoutException("upstream timed out");
                return Task.FromResult(new Sum(42));
            });
            var alice = new ServerCallInfo("alice", null);

            var first = await router.HandleAsync(Envelope(serializer, "retry-me", new Add(1, 1)), alice);
            var retry = await router.HandleAsync(Envelope(serializer, "retry-me", new Add(1, 1)), alice);

            Assert.AreEqual(WireCodes.Internal, first.Error.Code);
            Assert.IsNull(retry.Error, "a transient failure must not be cached");
            Assert.AreEqual(2, runs);
            Assert.AreEqual(42, serializer.Deserialize<Sum>(retry.Payload).Value);
        }

        [Test]
        public async Task CancelledRun_ReleasesRequestId_SoRetryRunsHandler()
        {
            var serializer = new KeyStoreSerializer();
            var runs = 0;
            var started = new TaskCompletionSource<bool>();
            var router = NewRouter(serializer, async (ctx, r, ct) =>
            {
                if (++runs == 1)
                {
                    started.TrySetResult(true);
                    await Task.Delay(Timeout.Infinite, ct);
                }
                return new Sum(7);
            });
            var alice = new ServerCallInfo("alice", null);
            var cts = new CancellationTokenSource();

            var first = router.HandleAsync(Envelope(serializer, "cut-off", new Add(1, 1)), alice, cts.Token);
            await started.Task;
            cts.Cancel();
            try { await first; } catch (OperationCanceledException) { }

            var retry = await router.HandleAsync(Envelope(serializer, "cut-off", new Add(1, 1)), alice);

            Assert.IsNull(retry.Error, "a cancelled call must not leave the id in_progress");
            Assert.AreEqual(2, runs);
        }
    }
}
