using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GotoCore.Logging;
using GotoCore.Messaging;

namespace GotoCore.Commands
{
    /// <summary>
    /// A unit of work triggered by a message. Commands are short-lived: a new instance is created
    /// for every message, so keep state in models or services, not in the command.
    /// </summary>
    public interface ICommand<in TMessage>
    {
        void Execute(TMessage message);
    }

    /// <summary>
    /// An asynchronous <see cref="ICommand{TMessage}"/>. Commands run without blocking the publisher;
    /// the token is cancelled when the <see cref="CommandMap"/> is disposed.
    /// </summary>
    public interface IAsyncCommand<in TMessage>
    {
        Task ExecuteAsync(TMessage message, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Maps message types to commands, the typed successor of GotoCore 1.x named services
    /// (<c>Sc.GetService("name").AddParam(...).Execute()</c>). Without a DI container, pass a factory
    /// that creates commands; with VContainer use <c>builder.RegisterCommand&lt;TMessage, TCommand&gt;()</c>.
    /// </summary>
    public sealed class CommandMap : IDisposable
    {
        private readonly ISubscriber _subscriber;
        private readonly Func<Type, object> _factory;
        private readonly ILog _log;
        private readonly DisposableBag _bindings = new DisposableBag();
        private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();

        /// <param name="subscriber">The bus the commands listen on.</param>
        /// <param name="factory">Creates a command instance from its type (e.g. <c>type =&gt; container.Resolve(type)</c>).</param>
        /// <param name="log">Receives exceptions thrown by <see cref="IAsyncCommand{TMessage}"/>s, which cannot be rethrown to the publisher. Required by <see cref="MapAsync{TMessage,TCommand}()"/>.</param>
        public CommandMap(ISubscriber subscriber, Func<Type, object> factory, ILog log = null)
        {
            _subscriber = subscriber ?? throw new ArgumentNullException(nameof(subscriber));
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _log = log;
        }

        /// <summary>Runs a new <typeparamref name="TCommand"/> for every <typeparamref name="TMessage"/>.</summary>
        public CommandMap Map<TMessage, TCommand>() where TCommand : ICommand<TMessage>
        {
            _bindings.Add(_subscriber.Subscribe<TMessage>(message => ((TCommand)_factory(typeof(TCommand))).Execute(message)));
            return this;
        }

        /// <summary>Runs the command created by <paramref name="create"/> for every <typeparamref name="TMessage"/>.</summary>
        public CommandMap Map<TMessage>(Func<ICommand<TMessage>> create)
        {
            if (create == null) throw new ArgumentNullException(nameof(create));
            _bindings.Add(_subscriber.Subscribe<TMessage>(message => create().Execute(message)));
            return this;
        }

        /// <summary>Runs a new <typeparamref name="TCommand"/> asynchronously for every <typeparamref name="TMessage"/>.</summary>
        public CommandMap MapAsync<TMessage, TCommand>() where TCommand : IAsyncCommand<TMessage>
        {
            RequireLog();
            _bindings.Add(_subscriber.Subscribe<TMessage>(message =>
                RunAsync(message, () => (IAsyncCommand<TMessage>)_factory(typeof(TCommand)))));
            return this;
        }

        /// <summary>Runs the command created by <paramref name="create"/> asynchronously for every <typeparamref name="TMessage"/>.</summary>
        public CommandMap MapAsync<TMessage>(Func<IAsyncCommand<TMessage>> create)
        {
            if (create == null) throw new ArgumentNullException(nameof(create));
            RequireLog();
            _bindings.Add(_subscriber.Subscribe<TMessage>(message => RunAsync(message, create)));
            return this;
        }

        public void Dispose()
        {
            _bindings.Dispose();
            _cancellation.Cancel();
        }

        private void RequireLog()
        {
            if (_log == null) throw new InvalidOperationException("Async commands need an ILog to report their errors.");
        }

        private void RunAsync<TMessage>(TMessage message, Func<IAsyncCommand<TMessage>> create)
        {
            _ = ExecuteAsync(message, create);
        }

        private async Task ExecuteAsync<TMessage>(TMessage message, Func<IAsyncCommand<TMessage>> create)
        {
            try
            {
                await create().ExecuteAsync(message, _cancellation.Token);
            }
            catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                _log.Error("Async command " + typeof(TMessage).Name + " failed.", e);
            }
        }
    }
}
