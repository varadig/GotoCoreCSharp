using System;
using System.Threading;
using System.Threading.Tasks;

namespace GotoCore.Requests
{
    /// <summary>Client side of a remote connection: serializes the request, sends it, and reads the reply.</summary>
    public sealed class RemoteRequester : IRequester
    {
        private readonly IRemoteTransport _transport;
        private readonly IMessageSerializer _serializer;
        private readonly TimeSpan? _timeout;

        /// <param name="timeout">When set, a call without a reply in this time throws <see cref="RequestNoReplyException"/>.</param>
        public RemoteRequester(IRemoteTransport transport, IMessageSerializer serializer, TimeSpan? timeout = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
            _timeout = timeout;
        }

        public async Task<TResponse> Request<TRequest, TResponse>(Route<TRequest, TResponse> route, TRequest request, CancellationToken cancellationToken = default, string requestId = null)
        {
            if (route == null) throw new ArgumentNullException(nameof(route));
            if (route.Scope == RouteScope.Local) throw new ArgumentException(route + " is local-only and is never sent to the server.", nameof(route));
            if (route.Idempotent && string.IsNullOrEmpty(requestId))
                throw new ArgumentException(route + " is idempotent: pass a requestId, and reuse it when retrying.", nameof(requestId));

            var envelope = new RequestEnvelope
            {
                ProtocolVersion = RequestProtocol.Version,
                RouteName = route.Name,
                RequestId = requestId,
                Payload = _serializer.Serialize(request),
            };

            ResponseEnvelope response;
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                if (_timeout.HasValue) linked.CancelAfter(_timeout.Value);
                try
                {
                    response = await _transport.SendAsync(envelope, linked.Token);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception e)
                {
                    throw new RequestNoReplyException(e);
                }
            }

            return ReplyReader.Read<TResponse>(response, _serializer);
        }
    }

    internal static class ReplyReader
    {
        public static T Read<T>(ResponseEnvelope response, IMessageSerializer serializer)
        {
            // JsonUtility reads "Error": null as an empty WireError, so a missing code means success.
            if (response.Error != null && !string.IsNullOrEmpty(response.Error.Code))
                throw new RequestRejectedException(response.Error.Code, response.Error.Message);
            return serializer.Deserialize<T>(response.Payload);
        }
    }
}
