using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GotoCore.Requests
{
    /// <summary>
    /// Async request/response within a process, and the server side of a remote connection.
    /// Local callers use <see cref="Request{TRequest,TResponse}"/>; a server hosting this router
    /// forwards incoming wire requests to <see cref="HandleRemoteAsync"/>.
    /// </summary>
    /// <remarks>
    /// One responder per request/response pair; registering a second one throws. Requests with no
    /// responder fault their task with <see cref="InvalidOperationException"/>. Not thread-safe:
    /// on Unity, call it from the main thread (or marshal remote calls there before calling it).
    /// </remarks>
    public sealed class RequestRouter : IRequester, IResponder
    {
        private readonly Dictionary<string, Registration> _handlers = new Dictionary<string, Registration>();
        private readonly IMessageSerializer _serializer;

        /// <param name="serializer">Needed only to serve remote requests; in-process use works without it.</param>
        public RequestRouter(IMessageSerializer serializer = null)
        {
            _serializer = serializer;
        }

        public IDisposable Respond<TRequest, TResponse>(RequestHandler<TRequest, TResponse> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            var route = RequestRoute.Of<TRequest, TResponse>();
            if (_handlers.ContainsKey(route))
                throw new InvalidOperationException("A responder for " + route + " is already registered.");

            var registration = new Registration
            {
                Local = async (request, ct) => (object)await handler((TRequest)request, ct),
            };
            if (_serializer != null)
            {
                var serializer = _serializer;
                registration.Remote = async (payload, ct) =>
                {
                    var request = serializer.Deserialize<TRequest>(payload);
                    var response = await handler(request, ct);
                    return serializer.Serialize(response);
                };
            }
            _handlers.Add(route, registration);

            return new ActionDisposable(() =>
            {
                if (_handlers.TryGetValue(route, out var current) && current == registration)
                    _handlers.Remove(route);
            });
        }

        public async Task<TResponse> Request<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
        {
            var route = RequestRoute.Of<TRequest, TResponse>();
            if (!_handlers.TryGetValue(route, out var registration))
                throw new InvalidOperationException("No responder registered for " + route + ".");

            cancellationToken.ThrowIfCancellationRequested();
            var response = await registration.Local(request, cancellationToken);
            return (TResponse)response;
        }

        /// <summary>Runs the responder for a wire request and returns the serialized response.</summary>
        public async Task<string> HandleRemoteAsync(string route, string payload, CancellationToken cancellationToken = default)
        {
            if (!_handlers.TryGetValue(route, out var registration))
                throw new InvalidOperationException("No responder registered for " + route + ".");
            if (registration.Remote == null)
                throw new InvalidOperationException("The responder for " + route + " cannot serve remote requests: the router has no serializer.");

            cancellationToken.ThrowIfCancellationRequested();
            return await registration.Remote(payload, cancellationToken);
        }

        private sealed class Registration
        {
            public Func<object, CancellationToken, Task<object>> Local;
            public Func<string, CancellationToken, Task<string>> Remote;
        }
    }

    /// <summary>Client side of a remote connection: serializes the request, sends it over an <see cref="IRemoteTransport"/> and deserializes the reply.</summary>
    public sealed class RemoteRequester : IRequester
    {
        private readonly IRemoteTransport _transport;
        private readonly IMessageSerializer _serializer;

        public RemoteRequester(IRemoteTransport transport, IMessageSerializer serializer)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        }

        public async Task<TResponse> Request<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
        {
            var route = RequestRoute.Of<TRequest, TResponse>();
            var payload = _serializer.Serialize(request);
            var reply = await _transport.SendAsync(route, payload, cancellationToken);
            return _serializer.Deserialize<TResponse>(reply);
        }
    }
}
