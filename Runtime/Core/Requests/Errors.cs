using System;

namespace GotoCore.Requests
{
    /// <summary>Codes the framework itself sends. Handlers may use any other code through <see cref="RequestRejectedException"/>.</summary>
    public static class WireCodes
    {
        public const string ProtocolVersionMismatch = "protocol_version_mismatch";
        public const string MissingRequestId = "missing_request_id";
        public const string InProgress = "in_progress";
        public const string NotFound = "not_found";
        public const string BadRequest = "bad_request";
        public const string RequestIdReused = "request_id_reused";
        public const string Internal = "internal";
    }

    /// <summary>
    /// The server answered and refused the request: a handler threw it, or the router refused it.
    /// Do not retry, except for <see cref="WireCodes.InProgress"/>, which may succeed later.
    /// Throw it from a handler to send a code and message to the client.
    /// </summary>
    public sealed class RequestRejectedException : Exception
    {
        public RequestRejectedException(string code, string message) : base(message)
        {
            Code = code ?? throw new ArgumentNullException(nameof(code));
        }

        public string Code { get; }
    }

    /// <summary>
    /// No answer arrived: transport failure, timeout, or the server went away. The request may or may not
    /// have run. Retry only with the same requestId on an idempotent route.
    /// </summary>
    public sealed class RequestNoReplyException : Exception
    {
        public RequestNoReplyException(Exception inner) : base("No reply received from the server.", inner)
        {
        }
    }
}
