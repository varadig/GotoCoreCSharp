using System;

namespace GotoCore.Requests
{
    /// <summary>Where a route's calls go. Shown in logs and in <see cref="Route{TRequest,TResponse}.ToString"/>.</summary>
    public enum RouteScope
    {
        /// <summary>Stays inside this process. Never sent to a server.</summary>
        Local,

        /// <summary>Served by a <see cref="RequestRouter"/> on the server and called through <see cref="RemoteRequester"/>.</summary>
        Remote
    }

    /// <summary>
    /// Names a request/response pair. Declare routes once, in code that client and server share.
    /// The name is the wire identity: renaming it is a protocol change.
    /// </summary>
    public abstract class Route<TRequest, TResponse>
    {
        protected Route(string name, RouteScope scope, bool idempotent)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("Route name is required.", nameof(name));
            Name = name;
            Scope = scope;
            Idempotent = idempotent;
        }

        public string Name { get; }
        public RouteScope Scope { get; }

        /// <summary>The caller supplies a request id, and the server runs the handler at most once per id.</summary>
        public bool Idempotent { get; }

        public override string ToString() => "[" + (Scope == RouteScope.Local ? "local" : "remote") + "] " + Name;
    }

    /// <summary>A route that only exists inside this process. Calls are never serialized and never reach a server.</summary>
    public sealed class LocalRoute<TRequest, TResponse> : Route<TRequest, TResponse>
    {
        public LocalRoute(string name) : base(name, RouteScope.Local, idempotent: false)
        {
        }
    }

    /// <summary>
    /// A route served over the wire. In-process calls to it take the same path as a remote call
    /// (serialized request and response), so serialization problems also show up offline.
    /// </summary>
    public sealed class RemoteRoute<TRequest, TResponse> : Route<TRequest, TResponse>
    {
        public RemoteRoute(string name, bool idempotent = false) : base(name, RouteScope.Remote, idempotent)
        {
        }
    }
}
