using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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

        /// <summary>Stores values by key instead of encoding them, so the loopback test exercises routing only.</summary>
        private sealed class HandleSerializer : IMessageSerializer
        {
            private readonly Dictionary<string, object> _values = new Dictionary<string, object>();

            public string Serialize<T>(T value)
            {
                var key = Guid.NewGuid().ToString();
                _values[key] = value;
                return key;
            }

            public T Deserialize<T>(string payload) => (T)_values[payload];
        }

        private sealed class LoopbackTransport : IRemoteTransport
        {
            private readonly RequestRouter _server;
            public LoopbackTransport(RequestRouter server) => _server = server;

            public Task<string> SendAsync(string route, string payload, CancellationToken cancellationToken)
                => _server.HandleRemoteAsync(route, payload, cancellationToken);
        }

        [Test]
        public async Task Request_ReturnsResponseFromResponder()
        {
            var router = new RequestRouter();
            router.Respond<Add, Sum>(async (r, ct) => new Sum(r.A + r.B));

            var sum = await router.Request<Add, Sum>(new Add(2, 3));

            Assert.AreEqual(5, sum.Value);
        }

        [Test]
        public void Request_WithoutResponder_Faults()
        {
            var router = new RequestRouter();

            Assert.ThrowsAsync<InvalidOperationException>(() => router.Request<Add, Sum>(new Add(1, 1)));
        }

        [Test]
        public void Respond_TwiceForSamePair_Throws()
        {
            var router = new RequestRouter();
            router.Respond<Add, Sum>(async (r, ct) => new Sum(0));

            Assert.Throws<InvalidOperationException>(() => router.Respond<Add, Sum>(async (r, ct) => new Sum(1)));
        }

        [Test]
        public async Task DisposingResponder_Unregisters_AndAllowsReplacement()
        {
            var router = new RequestRouter();
            var first = router.Respond<Add, Sum>(async (r, ct) => new Sum(1));
            first.Dispose();
            router.Respond<Add, Sum>(async (r, ct) => new Sum(2));

            var sum = await router.Request<Add, Sum>(new Add(0, 0));

            Assert.AreEqual(2, sum.Value);
        }

        [Test]
        public async Task Request_ObservesCancellation()
        {
            var router = new RequestRouter();
            router.Respond<Add, Sum>(async (r, ct) => new Sum(0));
            var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(() => router.Request<Add, Sum>(new Add(0, 0), cts.Token));
            await Task.CompletedTask;
        }

        [Test]
        public async Task RemoteRequester_RoundTripsThroughRouter()
        {
            var serializer = new HandleSerializer();
            var server = new RequestRouter(serializer);
            server.Respond<Add, Sum>(async (r, ct) =>
            {
                await Task.Yield();
                return new Sum(r.A * r.B);
            });
            var client = new RemoteRequester(new LoopbackTransport(server), serializer);

            var product = await client.Request<Add, Sum>(new Add(4, 5));

            Assert.AreEqual(20, product.Value);
        }

        [Test]
        public void HandleRemote_WithoutSerializer_Faults()
        {
            var router = new RequestRouter();
            router.Respond<Add, Sum>(async (r, ct) => new Sum(0));

            Assert.ThrowsAsync<InvalidOperationException>(() =>
                router.HandleRemoteAsync(RequestRoute.Of<Add, Sum>(), "payload"));
        }
    }
}
