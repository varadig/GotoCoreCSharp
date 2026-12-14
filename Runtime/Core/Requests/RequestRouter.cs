using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GotoCore.Logging;

namespace GotoCore.Requests
{
    /// <summary>
    /// Registers routes and runs requests. In-process callers use <see cref="Request{TRequest,TResponse}"/>;
    /// a server host passes each incoming envelope to <see cref="HandleAsync"/>.
    /// </summary>
    /// <remarks>
    /// Register all routes at startup, call <see cref="Freeze"/>, then serve. After Freeze the router is
    /// read-only and <see cref="HandleAsync"/> may run concurrently. Before Freeze it is not thread-safe.
    /// Handlers run on the thread that awaits them: on Unity the main thread, on a server the thread pool.
    /// </remarks>
    public sealed class RequestRouter : IRequester, IResponder
    {
        private readonly Dictionary<string, Registration> _routes = new Dictionary<string, Registration>();
        private readonly ILog _log;
        private readonly IMessageSerializer _serializer;
        private readonly IIdempotencyStore _idempotency;
        private readonly string _localCallerId;
        private volatile bool _frozen;

        /// <param name="log">Receives exceptions from handlers. Unexpected exceptions are never sent to the client.</param>
        /// <param name="serializer">Required for remote routes.</param>
        /// <param name="idempotency">Required for idempotent routes.</param>
        /// <param name="localCallerId">The caller id of in-process calls (e.g. the local player). Null when there is none.</param>
        public RequestRouter(ILog log, IMessageSerializer serializer = null, IIdempotencyStore idempotency = null, string localCallerId = null)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _serializer = serializer;
            _idempotency = idempotency;
            _localCallerId = localCallerId;
        }

        public bool IsFrozen => _frozen;

        /// <summary>Ends registration. Serving requires a frozen router.</summary>
        public void Freeze()
        {
            _frozen = true;
        }

        public IDisposable Respond<TRequest, TResponse>(Route<TRequest, TResponse> route, RequestHandler<TRequest, TResponse> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            return Register(route, (request, context, ct) => handler(request, ct));
        }

        public IDisposable Respond<TRequest, TResponse>(Route<TRequest, TResponse> route, ContextualRequestHandler<TRequest, TResponse> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            return Register(route, handler);
        }

        public async Task<TResponse> Request<TRequest, TResponse>(Route<TRequest, TResponse> route, TRequest request, CancellationToken cancellationToken = default, string requestId = null)
        {
            if (route == null) throw new ArgumentNullException(nameof(route));
            if (route.Idempotent && string.IsNullOrEmpty(requestId))
                throw new ArgumentException(route + " is idempotent: pass a requestId, and reuse it when retrying.", nameof(requestId));

            var registration = Find(route.Name) ?? throw new InvalidOperationException("No responder registered for " + route + ".");
            if (registration.Scope != route.Scope)
                throw new InvalidOperationException("Route " + route.Name + " is registered as " + registration.Scope + " but called as " + route.Scope + ".");
            cancellationToken.ThrowIfCancellationRequested();

            if (route.Scope == RouteScope.Local)
            {
                var context = new RequestContext(_localCallerId, requestId, null);
                return (TResponse)await registration.Local(request, context, cancellationToken);
            }

            // Remote routes take the wire path, so a serialization bug shows up offline too.
            var envelope = new RequestEnvelope
            {
                ProtocolVersion = RequestProtocol.Version,
                RouteName = route.Name,
                RequestId = requestId,
                Payload = _serializer.Serialize(request),
            };
            var response = await Execute(registration, envelope, new ServerCallInfo(_localCallerId, null), cancellationToken);
            return ReplyReader.Read<TResponse>(response, _serializer);
        }

        /// <summary>Serves one envelope from a remote caller. Only remote routes are reachable this way.</summary>
        public Task<ResponseEnvelope> HandleAsync(RequestEnvelope envelope, ServerCallInfo call, CancellationToken cancellationToken = default)
        {
            if (!_frozen) throw new InvalidOperationException("Call Freeze() after registering routes, before serving requests.");
            if (call == null) throw new ArgumentNullException(nameof(call));

            var registration = Find(envelope.RouteName);
            if (registration == null || registration.Scope != RouteScope.Remote)
                return Task.FromResult(Refused(WireCodes.NotFound, "Unknown route."));

            return Execute(registration, envelope, call, cancellationToken);
        }

        private IDisposable Register<TRequest, TResponse>(Route<TRequest, TResponse> route, ContextualRequestHandler<TRequest, TResponse> handler)
        {
            if (route == null) throw new ArgumentNullException(nameof(route));
            if (_frozen) throw new InvalidOperationException("Cannot register " + route + ": the router is frozen.");
            if (_routes.ContainsKey(route.Name)) throw new InvalidOperationException("A responder for " + route.Name + " is already registered.");
            if (route.Scope == RouteScope.Remote && _serializer == null)
                throw new InvalidOperationException(route + " needs a serializer on the router.");
            if (route.Idempotent && _idempotency == null)
                throw new InvalidOperationException(route + " is idempotent, so the router needs an IIdempotencyStore.");

            var serializer = _serializer;
            var log = _log;
            var registration = new Registration
            {
                Name = route.Name,
                Scope = route.Scope,
                Idempotent = route.Idempotent,
            };

            if (route.Scope == RouteScope.Local)
            {
                registration.Local = async (request, context, ct) => (object)await handler((TRequest)request, context, ct);
            }
            else
            {
                registration.Wire = async (payload, context, ct) =>
                {
                    TRequest request;
                    try
                    {
                        request = serializer.Deserialize<TRequest>(payload);
                    }
                    catch (Exception e)
                    {
                        log.Error("Could not read the request for " + route.Name + ".", e);
                        throw new RequestRejectedException(WireCodes.BadRequest, "The request payload is invalid.");
                    }
                    var response = await handler(request, context, ct);
                    return serializer.Serialize(response);
                };
            }

            _routes.Add(route.Name, registration);
            return new ActionDisposable(() =>
            {
                if (_routes.TryGetValue(route.Name, out var current) && current == registration)
                    _routes.Remove(route.Name);
            });
        }

        private Registration Find(string name)
        {
            return name != null && _routes.TryGetValue(name, out var registration) ? registration : null;
        }

        private async Task<ResponseEnvelope> Execute(Registration registration, RequestEnvelope envelope, ServerCallInfo call, CancellationToken cancellationToken)
        {
            if (envelope.ProtocolVersion != RequestProtocol.Version)
                return Refused(WireCodes.ProtocolVersionMismatch,
                    "Unsupported protocol version " + envelope.ProtocolVersion + "; the server speaks " + RequestProtocol.Version + ".");

            if (registration.Idempotent)
            {
                if (string.IsNullOrEmpty(envelope.RequestId))
                    return Refused(WireCodes.MissingRequestId, "This call needs a request id.");

                var begin = await _idempotency.TryBeginAsync(envelope.RequestId, call.CallerId, registration.Name, RequestHash.Of(envelope.Payload), cancellationToken);
                switch (begin.State)
                {
                    case IdempotencyState.Completed:
                        return _serializer.Deserialize<ResponseEnvelope>(begin.StoredResponse);
                    case IdempotencyState.InProgress:
                        return Refused(WireCodes.InProgress, "A call with this request id is still running.");
                    case IdempotencyState.Reused:
                        return Refused(WireCodes.RequestIdReused, "This request id was already used for a different request.");
                }
            }

            var context = new RequestContext(call.CallerId, envelope.RequestId, call.Services);
            ResponseEnvelope response;
            try
            {
                var payload = await registration.Wire(envelope.Payload, context, cancellationToken);
                response = new ResponseEnvelope { Payload = payload };
            }
            catch (RequestRejectedException e)
            {
                // A deliberate answer: it is stored below and replayed to retries.
                response = Refused(e.Code, e.Message);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await ReleaseIfIdempotent(registration, envelope, call);
                throw;
            }
            catch (Exception e)
            {
                // Not stored: a transient failure must not be replayed to retries.
                _log.Error("Request " + registration.Name + " failed.", e);
                await ReleaseIfIdempotent(registration, envelope, call);
                return Refused(WireCodes.Internal, "Internal server error.");
            }

            if (registration.Idempotent)
                await _idempotency.CompleteAsync(envelope.RequestId, call.CallerId, registration.Name, _serializer.Serialize(response), CancellationToken.None);
            return response;
        }

        private Task ReleaseIfIdempotent(Registration registration, RequestEnvelope envelope, ServerCallInfo call)
        {
            return registration.Idempotent
                ? _idempotency.ReleaseAsync(envelope.RequestId, call.CallerId, registration.Name, CancellationToken.None)
                : Task.CompletedTask;
        }

        private static ResponseEnvelope Refused(string code, string message)
        {
            return new ResponseEnvelope { Error = new WireError { Code = code, Message = message } };
        }

        private sealed class Registration
        {
            public string Name;
            public RouteScope Scope;
            public bool Idempotent;
            public Func<object, RequestContext, CancellationToken, Task<object>> Local;
            public Func<string, RequestContext, CancellationToken, Task<string>> Wire;
        }
    }
}
