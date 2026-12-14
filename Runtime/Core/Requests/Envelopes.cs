using System;

namespace GotoCore.Requests
{
    /// <summary>Wire protocol version. Bump when the envelope or the rules in the README change.</summary>
    public static class RequestProtocol
    {
        public const int Version = 1;
    }

    // Wire types follow the message rules in the README: [Serializable], public non-readonly fields,
    // parameterless constructor. Get-only properties do not survive System.Text.Json.

    [Serializable]
    public struct RequestEnvelope
    {
        public int ProtocolVersion;
        public string RouteName;
        /// <summary>Null for routes that are not idempotent.</summary>
        public string RequestId;
        /// <summary>The serialized request message.</summary>
        public string Payload;
    }

    [Serializable]
    public struct ResponseEnvelope
    {
        /// <summary>The serialized response message. Null when <see cref="Error"/> is set.</summary>
        public string Payload;
        /// <summary>Null on success.</summary>
        public WireError Error;
    }

    [Serializable]
    public sealed class WireError
    {
        public string Code;
        public string Message;
    }
}
