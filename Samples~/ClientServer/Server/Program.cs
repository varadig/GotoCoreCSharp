using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using GotoCore.Logging;
using GotoCore.Requests;
using GotoCore.Samples.ClientServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

// SAMPLE ONLY. Replace the ticket check with Steam's ISteamUserAuth/AuthenticateUserTicket,
// and the in-memory stores with a database that keeps the idempotency entries durably.

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<ILog>(new Log(new ILogSink[] { new ConsoleLogSink() }));
builder.Services.AddSingleton<IMessageSerializer>(new JsonMessageSerializer());
builder.Services.AddSingleton<IIdempotencyStore>(new InMemoryIdempotencyStore());
builder.Services.AddSingleton<Inventory>();
builder.Services.AddSingleton(sp =>
{
    var router = new RequestRouter(sp.GetRequiredService<ILog>(), sp.GetRequiredService<IMessageSerializer>(), sp.GetRequiredService<IIdempotencyStore>());
    router.Respond(Routes.GrantItem, (request, context, ct) =>
    {
        // Per-request services come from the scope ASP.NET created for this HTTP call.
        var inventory = context.Services.GetRequiredService<Inventory>();
        var total = inventory.Grant(context.CallerId, request.ItemId, request.Amount);
        return Task.FromResult(new GrantItemResult { ItemId = request.ItemId, Total = total });
    });
    router.Freeze();
    return router;
});

// Fail at startup, not on the first call, if a message type would lose data on the wire.
var serializerCheck = new JsonMessageSerializer();
SerializerConformance.VerifyRoundTrip(serializerCheck, new GrantItemRequest { ItemId = "check", Amount = 1 });
SerializerConformance.VerifyRoundTrip(serializerCheck, new GrantItemResult { ItemId = "check", Total = 1 });

var app = builder.Build();

app.MapPost("/rpc", HandleRpc);

app.Run();

static async Task<IResult> HandleRpc(HttpContext http, RequestRouter router)
{
    var callerId = SampleTickets.Validate(http.Request.Headers["Authorization"]);
    var envelope = await System.Text.Json.JsonSerializer.DeserializeAsync<RequestEnvelope>(http.Request.Body, JsonMessageSerializer.Options, http.RequestAborted);
    if (callerId == null)
    {
        var refused = new ResponseEnvelope { Error = new WireError { Code = "unauthenticated", Message = "Sign in first." } };
        return Results.Json(refused, JsonMessageSerializer.Options);
    }

    var reply = await router.HandleAsync(envelope, new ServerCallInfo(callerId, http.RequestServices), http.RequestAborted);
    return Results.Json(reply, JsonMessageSerializer.Options);
}

/// <summary>Sample inventory. Grants are kept in memory, so a restart forgets them.</summary>
public sealed class Inventory
{
    private readonly ConcurrentDictionary<string, int> _counts = new ConcurrentDictionary<string, int>();

    public int Grant(string callerId, string itemId, int amount)
    {
        return _counts.AddOrUpdate(callerId + "/" + itemId, amount, (_, current) => current + amount);
    }
}

/// <summary>Maps "Authorization: Bearer dev:&lt;name&gt;" to a caller id. SAMPLE ONLY.</summary>
public static class SampleTickets
{
    public static string Validate(string authorization)
    {
        const string prefix = "Bearer dev:";
        if (authorization == null || !authorization.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var name = authorization.Substring(prefix.Length);
        return name.Length > 0 ? name : null;
    }
}
