using System;
using System.Collections.Generic;

namespace GotoCore.Requests
{
    /// <summary>
    /// Facts about the caller, supplied by the server host from the authenticated connection.
    /// The client has no way to set them: the wire envelope carries no caller field.
    /// </summary>
    public sealed class ServerCallInfo
    {
        public static readonly ServerCallInfo Anonymous = new ServerCallInfo(null, null);

        /// <param name="callerId">The authenticated caller, or null when the call is not authenticated.</param>
        /// <param name="services">The per-request service scope, e.g. ASP.NET's <c>HttpContext.RequestServices</c>. Null in-process.</param>
        public ServerCallInfo(string callerId, IServiceProvider services)
        {
            CallerId = callerId;
            Services = services;
        }

        public string CallerId { get; }
        public IServiceProvider Services { get; }
    }

    /// <summary>What a handler sees about the call it is serving.</summary>
    public sealed class RequestContext
    {
        public RequestContext(string callerId, string requestId, IServiceProvider services)
        {
            CallerId = callerId;
            RequestId = requestId;
            Services = services;
            Items = new Dictionary<string, object>();
        }

        public string CallerId { get; }
        public string RequestId { get; }
        public IServiceProvider Services { get; }

        /// <summary>Extra per-call data for middleware-like code. Not sent anywhere.</summary>
        public IDictionary<string, object> Items { get; }
    }
}
