using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using GotoCore.Logging;
using GotoCore.Requests;
using NUnit.Framework;

namespace GotoCore.Tests
{
    public class RequestTests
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

        private static readonly RemoteRoute<Add, Sum> AddRoute = new RemoteRoute<Add, Sum>("test.add");
        private static readonly LocalRoute<Add, Sum> LocalAddRoute = new LocalRoute<Add, Sum>("test.local-add");
        private static readonly RemoteRoute<Add, Sum> GrantRoute = new RemoteRoute<Add, Sum>("test.grant", idempotent: true);

        /// <summary>Stores values by key instead of encoding them. Thread-safe, so concurrency tests exercise the router.</summary>
        private sealed class KeyStoreSerializer : IMessageSerializer
        {
            private readonly object _lock = new object();
            private readonly Dictionary<string, object> _values = new Dictionary<string, object>();
            public int Serialized;

            /// <summary>Deterministic key: equal values give equal payloads, as a real serializer does.</summary>
            private static string KeyOf<T>(T value)
            {
                var fields = typeof(T).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                return typeof(T).FullName + "|" + string.Join(",", Array.ConvertAll(fields, f => Convert.ToString(f.GetValue(value))));
            }

            public string Serialize<T>(T value)
            {
                lock (_lock)
                {
                    Serialized++;
                    var key = KeyOf(value);
                    _values[key] = value;
                    return key;
                }
            }

            public T Deserialize<T>(string payload)
            {
                lock (_lock) return (T)_values[payload];
            }
        }

        private sealed class DelegateTransport : IRemoteTransport
        {
            private readonly Func<RequestEnvelope, CancellationToken, Task<ResponseEnvelope>> _send;
            public DelegateTransport(Func<RequestEnvelope, CancellationToken, Task<ResponseEnvelope>> send) => _send = send;
            public Task<ResponseEnvelope> SendAsync(RequestEnvelope envelope, CancellationToken cancellationToken) => _send(envelope, cancellationToken);
        }

        private static ILog Quiet() => new Log(new ILogSink[0]);

        private static RequestRouter Router(ILog log = null, IMessageSerializer serializer = null, IIdempotencyStore store = null)
        {
            return new RequestRouter(log ?? Quiet(), serializer ?? new KeyStoreSerializer(), store ?? new InMemoryIdempotencyStore());
        }

        private static RemoteRequester ClientFor(RequestRouter server, IMessageSerializer serializer, ServerCallInfo call = null, TimeSpan? timeout = null)
        {
            var transport = new DelegateTransport((envelope, ct) => server.HandleAsync(envelope, call ?? ServerCallInfo.Anonymous, ct));
            return new RemoteRequester(transport, serializer, timeout);
        }

        /// <summary>Awaitable replacement for Assert.ThrowsAsync, which blocks and would deadlock Unity's main thread.</summary>
        private static async Task<T> ExpectAsync<T>(Func<Task> action) where T : Exception
        {
            try
            {
                await action();
            }
            catch (T e)
            {
                return e;
            }
            Assert.Fail("Expected " + typeof(T).Name + ".");
            return null;
        }

        [Test]
        public async Task LocalRoute_RequestReturnsResponse()
        {
            var router = Router();
            router.Respond(LocalAddRoute, async (r, ct) => new Sum(r.A + r.B));

            var sum = await router.Request(LocalAddRoute, new Add(2, 3));

            Assert.AreEqual(5, sum.Value);
        }

        [Test]
        public async Task RemoteRoute_InProcess_GoesThroughSerializer()
        {
            var serializer = new KeyStoreSerializer();
            var router = Router(serializer: serializer);
            router.Respond(AddRoute, async (r, ct) => new Sum(r.A + r.B));
            router.Freeze();

            var sum = await router.Request(AddRoute, new Add(2, 3));

            Assert.AreEqual(5, sum.Value);
            Assert.GreaterOrEqual(serializer.Serialized, 2);
        }

        [Test]
        public async Task Request_WithoutResponder_Faults()
        {
            var router = Router();

            await ExpectAsync<InvalidOperationException>(() => router.Request(AddRoute, new Add(1, 1)));
        }

        [Test]
        public void Respond_TwiceForSameRoute_Throws()
        {
            var router = Router();
            router.Respond(AddRoute, async (r, ct) => new Sum(0));

            Assert.Throws<InvalidOperationException>(() => router.Respond(AddRoute, async (r, ct) => new Sum(1)));
        }

        [Test]
        public async Task DisposingResponder_Unregisters_AndAllowsReplacement()
        {
            var router = Router();
            router.Respond(LocalAddRoute, async (r, ct) => new Sum(1)).Dispose();
            router.Respond(LocalAddRoute, async (r, ct) => new Sum(2));

            var sum = await router.Request(LocalAddRoute, new Add(0, 0));

            Assert.AreEqual(2, sum.Value);
        }

        [Test]
        public void Respond_AfterFreeze_Throws()
        {
            var router = Router();
            router.Freeze();

            Assert.Throws<InvalidOperationException>(() => router.Respond(AddRoute, async (r, ct) => new Sum(0)));
        }

        [Test]
        public void RemoteRoute_WithoutSerializer_CannotBeRegistered()
        {
            var router = new RequestRouter(Quiet());

            Assert.Throws<InvalidOperationException>(() => router.Respond(AddRoute, async (r, ct) => new Sum(0)));
        }

        [Test]
        public void IdempotentRoute_WithoutStore_CannotBeRegistered()
        {
            var router = new RequestRouter(Quiet(), new KeyStoreSerializer());

            Assert.Throws<InvalidOperationException>(() => router.Respond(GrantRoute, async (r, ct) => new Sum(0)));
        }

        [Test]
        public async Task RemoteRequester_RoundTripsThroughRouter()
        {
            var serializer = new KeyStoreSerializer();
            var server = Router(serializer: serializer);
            server.Respond(AddRoute, async (r, ct) =>
            {
                await Task.Yield();
                return new Sum(r.A * r.B);
            });
            server.Freeze();

            var product = await ClientFor(server, serializer).Request(AddRoute, new Add(4, 5));

            Assert.AreEqual(20, product.Value);
        }

        [Test]
        public async Task RemoteRequester_RejectsLocalRoute()
        {
            var client = new RemoteRequester(new DelegateTransport((e, ct) => Task.FromResult(new ResponseEnvelope())), new KeyStoreSerializer());

            await ExpectAsync<ArgumentException>(() => client.Request(LocalAddRoute, new Add(1, 1)));
        }

        [Test]
        public async Task ContextualHandler_SeesCallerSetByServer()
        {
            var serializer = new KeyStoreSerializer();
            var server = Router(serializer: serializer);
            server.Respond(AddRoute, async (r, ctx, ct) => new Sum(ctx.CallerId == "alice" ? 1 : 0));
            server.Freeze();

            var sum = await ClientFor(server, serializer, new ServerCallInfo("alice", null)).Request(AddRoute, new Add(0, 0));

            Assert.AreEqual(1, sum.Value);
        }

        [Test]
        public void Envelope_HasNoCallerField()
        {
            var fields = typeof(RequestEnvelope).GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name);

            CollectionAssert.DoesNotContain(fields, "CallerId");
        }

        [Test]
        public async Task HandlerRejection_ReachesClientWithCode()
        {
            var serializer = new KeyStoreSerializer();
            var server = Router(serializer: serializer);
            server.Respond(AddRoute, async (r, ct) => throw new RequestRejectedException("not_enough_coins", "Not enough coins."));
            server.Freeze();

            var ex = await ExpectAsync<RequestRejectedException>(() => ClientFor(server, serializer).Request(AddRoute, new Add(0, 0)));

            Assert.AreEqual("not_enough_coins", ex.Code);
            Assert.AreEqual("Not enough coins.", ex.Message);
        }

        [Test]
        public async Task UnexpectedException_ReturnsInternalCode_AndIsLogged()
        {
            var serializer = new KeyStoreSerializer();
            var sink = new MemoryLogSink();
            var server = Router(log: new Log(new ILogSink[] { sink }), serializer: serializer);
            server.Respond(AddRoute, async (r, ct) => throw new InvalidOperationException("secret database password"));
            server.Freeze();

            var ex = await ExpectAsync<RequestRejectedException>(() => ClientFor(server, serializer).Request(AddRoute, new Add(0, 0)));

            Assert.AreEqual(WireCodes.Internal, ex.Code);
            Assert.IsFalse(ex.Message.Contains("secret"));
            Assert.AreEqual(1, sink.Entries.Count);
            Assert.IsInstanceOf<InvalidOperationException>(sink.Entries[0].Exception);
        }

        [Test]
        public async Task TransportFailure_ThrowsNoReply()
        {
            var client = new RemoteRequester(new DelegateTransport((e, ct) => throw new System.Net.Sockets.SocketException()), new KeyStoreSerializer());

            var ex = await ExpectAsync<RequestNoReplyException>(() => client.Request(AddRoute, new Add(0, 0)));

            Assert.IsNotNull(ex.InnerException);
        }

        [Test]
        public async Task Timeout_ThrowsNoReply()
        {
            var client = new RemoteRequester(
                new DelegateTransport(async (e, ct) => { await Task.Delay(Timeout.Infinite, ct); return new ResponseEnvelope(); }),
                new KeyStoreSerializer(),
                TimeSpan.FromMilliseconds(50));

            await ExpectAsync<RequestNoReplyException>(() => client.Request(AddRoute, new Add(0, 0)));
        }

        [Test]
        public async Task ProtocolVersionMismatch_IsRefused()
        {
            var server = Router();
            server.Respond(AddRoute, async (r, ct) => new Sum(0));
            server.Freeze();
            var envelope = new RequestEnvelope { ProtocolVersion = RequestProtocol.Version + 1, RouteName = AddRoute.Name, Payload = "x" };

            var reply = await server.HandleAsync(envelope, ServerCallInfo.Anonymous);

            Assert.AreEqual(WireCodes.ProtocolVersionMismatch, reply.Error.Code);
        }

        [Test]
        public async Task LocalRouteName_OnWire_IsNotFound()
        {
            var server = Router();
            server.Respond(LocalAddRoute, async (r, ct) => new Sum(0));
            server.Freeze();
            var envelope = new RequestEnvelope { ProtocolVersion = RequestProtocol.Version, RouteName = LocalAddRoute.Name };

            var reply = await server.HandleAsync(envelope, ServerCallInfo.Anonymous);

            Assert.AreEqual(WireCodes.NotFound, reply.Error.Code);
        }

        [Test]
        public async Task IdempotentRoute_ClientWithoutRequestId_Throws()
        {
            var server = Router();
            server.Freeze();
            var client = ClientFor(server, new KeyStoreSerializer());

            await ExpectAsync<ArgumentException>(() => client.Request(GrantRoute, new Add(0, 0)));
        }

        [Test]
        public async Task IdempotentRoute_RunsHandlerOnceForSameRequestId()
        {
            var serializer = new KeyStoreSerializer();
            var server = Router(serializer: serializer);
            var runs = 0;
            server.Respond(GrantRoute, async (r, ct) => new Sum(++runs));
            server.Freeze();
            var client = ClientFor(server, serializer);

            var first = await client.Request(GrantRoute, new Add(0, 0), requestId: "r-1");
            var retry = await client.Request(GrantRoute, new Add(0, 0), requestId: "r-1");

            Assert.AreEqual(1, runs);
            Assert.AreEqual(first.Value, retry.Value);
        }

        [Test]
        public async Task IdempotentRoute_ReplaysRejectionWithoutRunningAgain()
        {
            var serializer = new KeyStoreSerializer();
            var server = Router(serializer: serializer);
            var runs = 0;
            server.Respond(GrantRoute, async (r, ct) =>
            {
                runs++;
                throw new RequestRejectedException("sold_out", "Sold out.");
            });
            server.Freeze();
            var client = ClientFor(server, serializer);

            var first = await ExpectAsync<RequestRejectedException>(() => client.Request(GrantRoute, new Add(0, 0), requestId: "r-2"));
            var retry = await ExpectAsync<RequestRejectedException>(() => client.Request(GrantRoute, new Add(0, 0), requestId: "r-2"));

            Assert.AreEqual(1, runs);
            Assert.AreEqual("sold_out", first.Code);
            Assert.AreEqual("sold_out", retry.Code);
        }

        [Test]
        public async Task IdempotentRoute_ConcurrentSameRequestId_RunsOnce()
        {
            var serializer = new KeyStoreSerializer();
            var server = Router(serializer: serializer);
            var runs = 0;
            var started = new TaskCompletionSource<bool>();
            var gate = new TaskCompletionSource<bool>();
            server.Respond(GrantRoute, async (r, ct) =>
            {
                Interlocked.Increment(ref runs);
                started.TrySetResult(true);
                await gate.Task;
                return new Sum(1);
            });
            server.Freeze();
            var envelope = new RequestEnvelope
            {
                ProtocolVersion = RequestProtocol.Version,
                RouteName = GrantRoute.Name,
                RequestId = "r-3",
                Payload = serializer.Serialize(new Add(0, 0)),
            };

            var first = server.HandleAsync(envelope, ServerCallInfo.Anonymous);
            Assert.AreEqual(started.Task, await Task.WhenAny(started.Task, Task.Delay(2000)), "handler did not start");
            var others = Enumerable.Range(0, 5).Select(_ => server.HandleAsync(envelope, ServerCallInfo.Anonymous)).ToArray();
            var otherReplies = await Task.WhenAll(others);
            gate.SetResult(true);
            var firstReply = await first;

            Assert.AreEqual(1, runs);
            Assert.IsNull(firstReply.Error);
            Assert.IsTrue(otherReplies.All(r => r.Error != null && r.Error.Code == WireCodes.InProgress));
        }

        [Test]
        public async Task IdempotentRoute_WithoutRequestId_IsRefusedOnWire()
        {
            var server = Router();
            server.Respond(GrantRoute, async (r, ct) => new Sum(0));
            server.Freeze();
            var envelope = new RequestEnvelope { ProtocolVersion = RequestProtocol.Version, RouteName = GrantRoute.Name };

            var reply = await server.HandleAsync(envelope, ServerCallInfo.Anonymous);

            Assert.AreEqual(WireCodes.MissingRequestId, reply.Error.Code);
        }

        [Test]
        public void HandleAsync_BeforeFreeze_Throws()
        {
            var server = Router();
            server.Respond(AddRoute, async (r, ct) => new Sum(0));

            Assert.Throws<InvalidOperationException>(() =>
                server.HandleAsync(new RequestEnvelope { ProtocolVersion = RequestProtocol.Version, RouteName = AddRoute.Name }, ServerCallInfo.Anonymous));
        }

        [Test]
        public async Task ConcurrentCalls_AfterFreeze_EachGetTheirOwnResponse()
        {
            var serializer = new KeyStoreSerializer();
            var server = Router(serializer: serializer);
            server.Respond(AddRoute, async (r, ct) =>
            {
                await Task.Yield();
                return new Sum(r.A + r.B);
            });
            server.Freeze();
            var client = ClientFor(server, serializer);

            var calls = Enumerable.Range(0, 100).Select(i => client.Request(AddRoute, new Add(i, 1))).ToArray();
            var results = await Task.WhenAll(calls);

            for (var i = 0; i < results.Length; i++) Assert.AreEqual(i + 1, results[i].Value);
        }
    }
}
