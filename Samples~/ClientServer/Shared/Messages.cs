using System;
using GotoCore.Requests;

namespace GotoCore.Samples.ClientServer
{
    // Message rules: [Serializable], public non-readonly fields, parameterless constructor.

    [Serializable]
    public struct GrantItemRequest
    {
        public string ItemId;
        public int Amount;
    }

    [Serializable]
    public struct GrantItemResult
    {
        public string ItemId;
        public int Total;
    }

    /// <summary>Routes shared by the Unity client and the ASP.NET server. Renaming a route is a protocol change.</summary>
    public static class Routes
    {
        public static readonly RemoteRoute<GrantItemRequest, GrantItemResult> GrantItem =
            new RemoteRoute<GrantItemRequest, GrantItemResult>("sample.grant-item.v1", idempotent: true);
    }
}
