using System.Text.Json;
using GotoCore.Requests;

namespace GotoCore.Samples.ClientServer
{
    /// <summary>System.Text.Json with public fields enabled; matches the message rules in the README.</summary>
    public sealed class JsonMessageSerializer : IMessageSerializer
    {
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions { IncludeFields = true };

        public string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

        public T Deserialize<T>(string payload) => JsonSerializer.Deserialize<T>(payload, Options);
    }
}
