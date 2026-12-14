using System;
using System.Threading;
using System.Threading.Tasks;

namespace GotoCore.Requests
{
    /// <summary>Answers a request. The token is cancelled when the caller gives up.</summary>
    public delegate Task<TResponse> RequestHandler<in TRequest, TResponse>(TRequest request, CancellationToken cancellationToken);

    /// <summary>Answers a request and also sees who is calling and the request id.</summary>
    public delegate Task<TResponse> ContextualRequestHandler<in TRequest, TResponse>(TRequest request, RequestContext context, CancellationToken cancellationToken);

    /// <summary>Sends a request and awaits its response.</summary>
    public interface IRequester
    {
        /// <param name="requestId">Required for idempotent routes. Reuse the same value when retrying the same call.</param>
        Task<TResponse> Request<TRequest, TResponse>(Route<TRequest, TResponse> route, TRequest request, CancellationToken cancellationToken = default, string requestId = null);
    }

    /// <summary>Registers the handler for a route. Dispose the result to unregister.</summary>
    public interface IResponder
    {
        IDisposable Respond<TRequest, TResponse>(Route<TRequest, TResponse> route, RequestHandler<TRequest, TResponse> handler);

        IDisposable Respond<TRequest, TResponse>(Route<TRequest, TResponse> route, ContextualRequestHandler<TRequest, TResponse> handler);
    }

    /// <summary>Turns messages into strings and back. Must round-trip the message rules in the README.</summary>
    public interface IMessageSerializer
    {
        string Serialize<T>(T value);
        T Deserialize<T>(string payload);
    }

    /// <summary>Carries envelopes to a server (HTTP, WebSocket, ...). The framework does not ship one.</summary>
    public interface IRemoteTransport
    {
        /// <summary>Returns the server's reply. Throws when no reply arrives; the requester turns that into <see cref="RequestNoReplyException"/>.</summary>
        Task<ResponseEnvelope> SendAsync(RequestEnvelope envelope, CancellationToken cancellationToken);
    }
}
