using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GotoCore.Commands;
using GotoCore.Logging;
using GotoCore.Messaging;
using NUnit.Framework;

namespace GotoCore.Tests
{
    public class AsyncCommandTests
    {
        private readonly struct Work
        {
            public Work(int value) => Value = value;
            public int Value { get; }
        }

        private sealed class DoubleCommand : IAsyncCommand<Work>
        {
            private readonly ConcurrentBag<int> _results;
            public DoubleCommand(ConcurrentBag<int> results) => _results = results;

            public async Task ExecuteAsync(Work message, CancellationToken cancellationToken)
            {
                await Task.Yield();
                _results.Add(message.Value * 2);
            }
        }

        [Test]
        public async Task MapAsync_RunsCommandForEachMessage()
        {
            var bus = new MessageBus();
            var results = new ConcurrentBag<int>();
            var map = new CommandMap(bus, _ => new DoubleCommand(results), Quiet).MapAsync<Work, DoubleCommand>();

            bus.Publish(new Work(1));
            bus.Publish(new Work(2));
            await Until(() => results.Count == 2);

            CollectionAssert.AreEquivalent(new[] { 2, 4 }, results);
            map.Dispose();
        }

        [Test]
        public void Publish_DoesNotWaitForAsyncCommand()
        {
            var bus = new MessageBus();
            var tcs = new TaskCompletionSource<bool>();
            var map = new CommandMap(bus, _ => null, Quiet).MapAsync<Work>(() => new Blocking(tcs.Task));

            bus.Publish(new Work(0));

            Assert.IsFalse(tcs.Task.IsCompleted);
            tcs.SetResult(true);
            map.Dispose();
        }

        [Test]
        public async Task Exception_IsLoggedThroughILog()
        {
            var bus = new MessageBus();
            var sink = new MemoryLogSink();
            var log = new Log(new ILogSink[] { sink });
            var map = new CommandMap(bus, _ => null, log).MapAsync<Work>(() => new Failing());

            bus.Publish(new Work(0));
            await Until(() => sink.Entries.Count > 0);

            Assert.AreEqual(LogLevel.Error, sink.Entries[0].Level);
            Assert.IsInstanceOf<InvalidOperationException>(sink.Entries[0].Exception);
            map.Dispose();
        }

        [Test]
        public async Task Dispose_CancelsRunningCommands()
        {
            var bus = new MessageBus();
            var observed = new TaskCompletionSource<bool>();
            var map = new CommandMap(bus, _ => null, Quiet).MapAsync<Work>(() => new WaitForCancel(observed));

            bus.Publish(new Work(0));
            map.Dispose();

            Assert.IsTrue(await observed.Task);
        }

        private static ILog Quiet => new Log(new ILogSink[0]);

        private static async Task Until(Func<bool> condition)
        {
            for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(5);
        }

        private sealed class Blocking : IAsyncCommand<Work>
        {
            private readonly Task _gate;
            public Blocking(Task gate) => _gate = gate;
            public async Task ExecuteAsync(Work message, CancellationToken cancellationToken) => await _gate;
        }

        private sealed class Failing : IAsyncCommand<Work>
        {
            public Task ExecuteAsync(Work message, CancellationToken cancellationToken)
                => Task.FromException(new InvalidOperationException("boom"));
        }

        private sealed class WaitForCancel : IAsyncCommand<Work>
        {
            private readonly TaskCompletionSource<bool> _observed;
            public WaitForCancel(TaskCompletionSource<bool> observed) => _observed = observed;

            public async Task ExecuteAsync(Work message, CancellationToken cancellationToken)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    _observed.SetResult(true);
                    throw;
                }
            }
        }
    }
}
