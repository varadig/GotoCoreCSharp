using System;
using System.Threading;
using System.Threading.Tasks;

namespace GotoCore.Requests
{
    /// <summary>Produces the response for a request. The token is cancelled when the caller gives up.</summary>
    public delegate Task<TResponse> RequestHandler<in TRequest, TResponse>(TRequest request, CancellationToken cancellationToken);

    /// <summary>Sends a request and awaits its response. Inject this where something asks for data or work.</summary>
    public interface IRequester
    {
        Task<TResponse> Request<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default);
    }

    /// <summary>Registers the handler that answers requests of a given type pair. Dispose the result to unregister.</summary>
    public interface IResponder
    {
        IDisposable Respond<TRequest, TResponse>(RequestHandler<TRequest, TResponse> handler);
    }

    /// <summary>Serializes requests and responses for a remote transport.</summary>
    public interface IMessageSerializer
    {
        string Serialize<T>(T value);
        T Deserialize<T>(string payload);
    }

    /// <summary>Carries serialized requests to a remote <see cref="RequestRouter"/> (HTTP, WebSocket, TCP, ...).</summary>
    public interface IRemoteTransport
    {
        /// <summary>Sends <paramref name="payload"/> to <paramref name="route"/> and returns the serialized reply. Throws on failure.</summary>
        Task<string> SendAsync(string route, string payload, CancellationToken cancellationToken);
    }

    public static class RequestRoute
    {
        /// <summary>The name that identifies a request/response pair on the wire.</summary>
        public static string Of<TRequest, TResponse>() => typeof(TRequest).FullName + " -> " + typeof(TResponse).FullName;
    }
}
